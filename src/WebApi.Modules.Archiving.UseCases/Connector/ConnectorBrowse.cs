using soft.square.net.WebApi.Modules.Archiving.Core.CentralAggregate;
using soft.square.net.WebApi.Modules.Archiving.Core.ConnectorAggregate;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Central;

namespace soft.square.net.WebApi.Modules.Archiving.UseCases.Connector;

/// <summary>The collections of the central archive this publication may see (<c>archiving.browse</c>): the folders of the Explorer's "Central archive" place.</summary>
public sealed record BrowseCollectionsQuery : IQuery<Result<IReadOnlyList<BrowseCollection>>>;

public sealed class BrowseCollectionsHandler(ICentralClient central, ConnectorGuard guard, ConnectorCaller caller) : IQueryHandler<BrowseCollectionsQuery, Result<IReadOnlyList<BrowseCollection>>>
{
    public async ValueTask<Result<IReadOnlyList<BrowseCollection>>> Handle(BrowseCollectionsQuery query, CancellationToken ct)
    {
        if (guard.Unusable() is { } unusable) return unusable.As<IReadOnlyList<BrowseCollection>>();
        if (!await caller.HoldsAsync(ArchivingPermissions.Browse, ct)) return Result<IReadOnlyList<BrowseCollection>>.Forbidden(ConnectorMessages.Denied);
        return await central.CollectionsAsync(ct);
    }
}

/// <summary>Search the central catalogue, as far as this publication may see it (<c>archiving.browse</c>); the centre trims the answer by the agreement and each file's visibility.</summary>
public sealed record BrowseCatalogQuery(string? Text, Guid? CollectionId, string? Licence, string? ContentType, string? Language, int Page = 1, int PageSize = 50)
    : IQuery<Result<AssetPage>>;

public sealed class BrowseCatalogHandler(ICentralClient central, ConnectorGuard guard, ConnectorCaller caller) : IQueryHandler<BrowseCatalogQuery, Result<AssetPage>>
{
    public async ValueTask<Result<AssetPage>> Handle(BrowseCatalogQuery query, CancellationToken ct)
    {
        if (guard.Unusable() is { } unusable) return unusable.As<AssetPage>();
        if (!await caller.HoldsAsync(ArchivingPermissions.Browse, ct)) return Result<AssetPage>.Forbidden(ConnectorMessages.Denied);
        return await central.SearchAsync(query.Text, query.CollectionId, query.Licence, query.ContentType, query.Language, query.Page, query.PageSize, ct);
    }
}

/// <summary>One central file with what the archive keeps about it, and whether this publication may download the original now (<c>archiving.browse</c>; downloading also needs <c>archiving.download</c> here).</summary>
public sealed record BrowseAssetQuery(Guid Id) : IQuery<Result<AssetDetail>>;

public sealed class BrowseAssetHandler(ICentralClient central, ConnectorGuard guard, ConnectorCaller caller) : IQueryHandler<BrowseAssetQuery, Result<AssetDetail>>
{
    public async ValueTask<Result<AssetDetail>> Handle(BrowseAssetQuery query, CancellationToken ct)
    {
        if (guard.Unusable() is { } unusable) return unusable.As<AssetDetail>();
        if (!await caller.HoldsAsync(ArchivingPermissions.Browse, ct)) return Result<AssetDetail>.Forbidden(ConnectorMessages.Denied);
        var asset = await central.AssetAsync(query.Id, ct);
        if (!asset.IsSuccess) return asset;
        // The user's own right to download also counts: without archiving.download here the button is off, whatever the agreement says.
        var mayDownload = asset.Value.CanDownload && await caller.HoldsAsync(ArchivingPermissions.Download, ct);
        return asset.Value with { CanDownload = mayDownload };
    }
}

/// <summary>
/// Download an original (<c>archiving.download</c>): a short-lived link straight to the bytes, made by the centre after it checks the
/// agreement, the file's visibility and that its originals are open to this publication. The centre's log names the user (and the
/// person acting, when impersonated: D17a, downloads while acting are allowed); so does this publication's own.
/// </summary>
public sealed record DownloadAssetCommand(Guid AssetId) : ICommand<Result<DownloadGrant>>;

public sealed class DownloadAssetHandler(ICentralClient central, ConnectorGuard guard, ConnectorCaller caller, IConnectorStore store, ConnectorLogger log)
    : ICommandHandler<DownloadAssetCommand, Result<DownloadGrant>>
{
    public async ValueTask<Result<DownloadGrant>> Handle(DownloadAssetCommand command, CancellationToken ct)
    {
        if (guard.Unusable() is { } unusable) return unusable.As<DownloadGrant>();
        if (!await caller.HoldsAsync(ArchivingPermissions.Download, ct)) return Result<DownloadGrant>.Forbidden(ConnectorMessages.Denied);
        var grant = await central.DownloadAsync(command.AssetId, ct);
        if (!grant.IsSuccess) return grant;
        log.Add(ConnectorKinds.Downloaded, command.AssetId, grant.Value.FileName);
        await store.SaveAsync(ct);
        return grant;
    }
}

/// <summary>
/// "Use in a post" (D13a): copies a central file into this publication's own Storage, in a folder the user picks, as a new
/// file. The centre makes an export ticket for this publication only, this tenant's Storage imports it (checked by size and
/// SHA-256), and the copy is recorded with its provenance. The post then points at its own file: nothing public is ever served
/// from the archive. Needs <c>archiving.download</c> and the right to add files to the folder.
/// </summary>
public sealed record UseInPostCommand(Guid AssetId, UseInPostRequest Request) : ICommand<Result<CopyDto>>;

public sealed class UseInPostHandler(ICentralClient central, IOwnStorage storage, IConnectorStore store, ConnectorGuard guard, ConnectorCaller caller, ConnectorLogger log)
    : ICommandHandler<UseInPostCommand, Result<CopyDto>>
{
    public async ValueTask<Result<CopyDto>> Handle(UseInPostCommand command, CancellationToken ct)
    {
        if (guard.Unusable() is { } unusable) return unusable.As<CopyDto>();
        if (!await caller.HoldsAsync(ArchivingPermissions.Download, ct)) return Result<CopyDto>.Forbidden(ConnectorMessages.Denied);
        if (command.Request.FolderId == Guid.Empty) return Result<CopyDto>.Invalid(new ValidationError("Choose the folder the file is copied into."));

        var folder = await storage.ItemAsync(command.Request.FolderId, CentralAuth.Caller, ct);
        if (!folder.IsSuccess) return folder.As<CopyDto>();
        if (!folder.Value.IsFolder) return Result<CopyDto>.Invalid(new ValidationError("Choose a folder."));

        var asset = await central.AssetAsync(command.AssetId, ct);
        if (!asset.IsSuccess) return asset.As<CopyDto>();
        if (!asset.Value.CanDownload) return Result<CopyDto>.Forbidden("This file's original is not open to this publication: ask for access first.");
        var ticket = await central.TicketAsync(command.AssetId, ct);
        if (!ticket.IsSuccess) return ticket.As<CopyDto>();

        var now = guard.Now;
        var copy = CentralCopy.Start(command.AssetId, asset.Value.Summary.CollectionId, ticket.Value.FileName, command.Request.FolderId, command.Request.PostId, caller.UserId ?? "unknown", now);
        var started = await storage.StartImportAsync(ticket.Value.Ticket, command.Request.FolderId, ticket.Value.FileName, CentralAuth.Caller, ct);
        if (!started.IsSuccess)
        {
            // The ticket is used up either way; nothing was copied, so nothing is recorded as a copy.
            return started.As<CopyDto>();
        }
        copy.ImportStarted(started.Value, now);
        store.Add(copy);
        log.Add(ConnectorKinds.Used, command.AssetId, $"{ticket.Value.FileName} → folder {command.Request.FolderId:D}");
        await store.SaveAsync(ct);
        return CopyDto.From(copy);
    }
}

/// <summary>The files taken from the central archive (<c>archiving.download</c>, <c>.browse</c> or <c>.collection.manage</c>), the flagged ones first.</summary>
public sealed record ListCopiesQuery(bool FlaggedOnly = false) : IQuery<Result<IReadOnlyList<CopyDto>>>;

public sealed class ListCopiesHandler(IConnectorStore store, ConnectorGuard guard, ConnectorCaller caller) : IQueryHandler<ListCopiesQuery, Result<IReadOnlyList<CopyDto>>>
{
    public async ValueTask<Result<IReadOnlyList<CopyDto>>> Handle(ListCopiesQuery query, CancellationToken ct)
    {
        if (guard.NotConnector() is { } notConnector) return notConnector.As<IReadOnlyList<CopyDto>>();
        if (!await caller.HoldsAnyAsync(ct, ArchivingPermissions.Download, ArchivingPermissions.Browse, ArchivingPermissions.CollectionManage))
            return Result<IReadOnlyList<CopyDto>>.Forbidden(ConnectorMessages.Denied);
        var copies = await store.CopiesAsync(query.FlaggedOnly, 200, ct);
        return Result<IReadOnlyList<CopyDto>>.Success([.. copies.OrderByDescending(c => c.Flagged).ThenByDescending(c => c.CreatedAt).Select(CopyDto.From)]);
    }
}

/// <summary>
/// Brings the copies up to date (<c>archiving.download</c> or <c>.collection.manage</c>): finishes imports that were running, and asks the centre about
/// each copy's source: a withdrawn file, or one this publication can no longer see, <em>flags</em> the copy for the owner (D13b). A copy is never
/// removed or changed by itself: the owner decides.
/// </summary>
public sealed record CheckCopiesCommand : ICommand<Result<IReadOnlyList<CopyDto>>>;

/// <summary>Finishes the copies whose import Storage was running (this publication's own Storage, so the module's service client can do it too). The caller saves.</summary>
public sealed class CopyImports(IConnectorStore store, IOwnStorage storage, ConnectorGuard guard)
{
    public async Task<bool> RefreshAsync(CentralCopy copy, CentralAuth auth, CancellationToken ct)
    {
        if (copy.State != CopyState.Importing || copy.ImportId is not { } importId || await storage.ImportAsync(importId, auth, ct) is not { } import) return false;
        var now = guard.Now;
        if (import.Phase == ImportPhase.Completed && import.ItemId is { } item) copy.Imported(item, now);
        else if (import.Phase == ImportPhase.Failed) copy.Failed(import.Error ?? "The import failed.", now);
        else return false;
        return true;
    }

    /// <summary>Every copy still importing; true when any changed (saved).</summary>
    public async Task<int> RefreshAllAsync(CentralAuth auth, CancellationToken ct)
    {
        var changed = 0;
        foreach (var copy in await store.CopiesAsync(flaggedOnly: false, 200, ct))
            if (await RefreshAsync(copy, auth, ct)) changed++;
        if (changed > 0) await store.SaveAsync(ct);
        return changed;
    }
}

public sealed class CheckCopiesHandler(IConnectorStore store, ICentralClient central, CopyImports copyImports, ConnectorGuard guard, ConnectorCaller caller, ConnectorLogger log)
    : ICommandHandler<CheckCopiesCommand, Result<IReadOnlyList<CopyDto>>>
{
    public async ValueTask<Result<IReadOnlyList<CopyDto>>> Handle(CheckCopiesCommand command, CancellationToken ct)
    {
        if (guard.Unusable() is { } unusable) return unusable.As<IReadOnlyList<CopyDto>>();
        if (!await caller.HoldsAnyAsync(ct, ArchivingPermissions.Download, ArchivingPermissions.CollectionManage))
            return Result<IReadOnlyList<CopyDto>>.Forbidden(ConnectorMessages.Denied);
        var now = guard.Now;
        var copies = await store.CopiesAsync(flaggedOnly: false, 200, ct);
        foreach (var copy in copies)
        {
            await copyImports.RefreshAsync(copy, CentralAuth.Caller, ct);
            if (copy.Flagged || copy.Reviewed) continue;
            var asset = await central.AssetAsync(copy.AssetId, ct);
            string? reason = null;
            if (asset.Status == ResultStatus.NotFound) reason = "The central archive no longer shows this file to this publication.";
            else if (asset.IsSuccess && asset.Value.Summary.State == AssetState.Purged) reason = "Purged by the central archive: its bytes are gone.";
            else if (asset.IsSuccess && asset.Value.Summary.State == AssetState.Withdrawn)
                reason = asset.Value.WithdrawnReason is { Length: > 0 } why ? "Withdrawn by the central archive: " + why : "Withdrawn by the central archive.";
            if (reason is not null && copy.Flag(reason, now)) log.AddSystem(ConnectorKinds.CopyFlagged, copy.AssetId, $"{copy.FileName}: {reason}");
        }
        await store.SaveAsync(ct);
        return Result<IReadOnlyList<CopyDto>>.Success([.. copies.OrderByDescending(c => c.Flagged).ThenByDescending(c => c.CreatedAt).Select(CopyDto.From)]);
    }
}

/// <summary>The owner looked at a flagged copy and keeps it (<c>archiving.collection.manage</c>).</summary>
public sealed record DismissCopyCommand(Guid Id) : ICommand<Result<CopyDto>>;

public sealed class DismissCopyHandler(IConnectorStore store, ConnectorGuard guard, ConnectorCaller caller) : ICommandHandler<DismissCopyCommand, Result<CopyDto>>
{
    public async ValueTask<Result<CopyDto>> Handle(DismissCopyCommand command, CancellationToken ct)
    {
        if (guard.NotConnector() is { } notConnector) return notConnector.As<CopyDto>();
        if (!await caller.HoldsAsync(ArchivingPermissions.CollectionManage, ct)) return Result<CopyDto>.Forbidden(ConnectorMessages.Denied);
        var copy = await store.CopyAsync(command.Id, ct);
        if (copy is null) return Result<CopyDto>.NotFound("There is no such copy.");
        copy.Dismiss(guard.Now);
        await store.SaveAsync(ct);
        return CopyDto.From(copy);
    }
}
