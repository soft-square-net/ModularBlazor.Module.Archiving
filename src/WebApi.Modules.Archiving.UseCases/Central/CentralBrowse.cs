using soft.square.net.WebApi.Modules.Archiving.Core.CentralAggregate;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Connector;

namespace soft.square.net.WebApi.Modules.Archiving.UseCases.Central;

/// <summary>
/// The collections a publication may browse (<c>GET /central/browse/collections</c>, cross-tenant, <c>archive.read</c>): those with at least
/// one file open to it (its own collection too), each with how many. The folders of the Explorer's "Central archive" place.
/// </summary>
public sealed record BrowseCollectionsCentralQuery : IQuery<Result<IReadOnlyList<BrowseCollection>>>;

public sealed class BrowseCollectionsCentralHandler(ICentralStore store, CentralGuard guard, ArchiveCaller caller, AgreementResolver agreements)
    : IQueryHandler<BrowseCollectionsCentralQuery, Result<IReadOnlyList<BrowseCollection>>>
{
    public async ValueTask<Result<IReadOnlyList<BrowseCollection>>> Handle(BrowseCollectionsCentralQuery query, CancellationToken ct)
    {
        if (guard.NotCentral() is { } notCentral) return notCentral.As<IReadOnlyList<BrowseCollection>>();
        var viewer = await Viewer.ResolveAsync(caller, agreements, ct);
        if (!viewer.IsSuccess) return viewer.As<IReadOnlyList<BrowseCollection>>();
        if (viewer.Value.Tenant is not { } tenant) return Result<IReadOnlyList<BrowseCollection>>.Success([]); // staff use the Explorer in this tenant
        var visible = await store.VisibleCollectionsAsync(tenant, ct);
        return Result<IReadOnlyList<BrowseCollection>>.Success([.. visible.OrderBy(v => v.Collection.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(v => new BrowseCollection(v.Collection.Id, v.Collection.Name, v.Collection.SourceTenantId, v.Visible))]);
    }
}

/// <summary>
/// A download link for an original (<c>POST /central/assets/{id}/download</c>, cross-tenant, <c>archive.read</c>): only for a file the caller's
/// publication may download now (<see cref="AssetAccess.CanDownload"/>). Anything else is "no such file", never "forbidden". The log names
/// the user, their publication and, when impersonated, the person acting (D17a: allowed while acting, audited with the actor).
/// </summary>
public sealed record DownloadAssetCentralCommand(Guid Id) : ICommand<Result<DownloadGrant>>;

public sealed class DownloadAssetCentralHandler(ICentralStore store, CentralGuard guard, ArchiveCaller caller, AgreementResolver agreements, IArchiveStorage storage,
    ActivityLog log, Requests.AccessGrants grants) : ICommandHandler<DownloadAssetCentralCommand, Result<DownloadGrant>>
{
    public async ValueTask<Result<DownloadGrant>> Handle(DownloadAssetCentralCommand command, CancellationToken ct)
    {
        if (guard.NotCentral() is { } notCentral) return notCentral.As<DownloadGrant>();
        var viewer = await Viewer.ResolveAsync(caller, agreements, ct);
        if (!viewer.IsSuccess) return viewer.As<DownloadGrant>();
        if (viewer.Value.Tenant is not { } tenant) return Result<DownloadGrant>.Forbidden("Staff open files in the archive's own Explorer.");

        var asset = await store.AssetAsync(command.Id, ct);
        if (asset is null || !AssetAccess.CanDownload(asset, tenant, hasReadLink: true, await grants.HasAsync(asset, tenant, ct)) || asset.StorageItemId is not { } item)
            return Result<DownloadGrant>.NotFound(CentralMessages.NoSuchAsset);

        var link = await storage.DownloadLinkAsync(item, asset.FileName, ct);
        if (!link.IsSuccess) return link;
        log.Add(ActivityKinds.Downloaded, asset.CollectionId, asset.Id, asset.FileName, viewer.Value.AgreementId);
        await store.SaveAsync(ct);
        return link;
    }
}

/// <summary>
/// A ticket for "Use in a post" (<c>POST /central/assets/{id}/export-ticket</c>, cross-tenant, <c>archive.read</c>): the file's bytes can be
/// imported by the asking publication's Storage and by no other tenant. Same rule as a download: the original must be open to it.
/// </summary>
public sealed record CopyTicketCentralCommand(Guid Id) : ICommand<Result<CopyTicket>>;

public sealed class CopyTicketCentralHandler(ICentralStore store, CentralGuard guard, ArchiveCaller caller, AgreementResolver agreements, IArchiveStorage storage,
    ActivityLog log, Requests.AccessGrants grants) : ICommandHandler<CopyTicketCentralCommand, Result<CopyTicket>>
{
    public async ValueTask<Result<CopyTicket>> Handle(CopyTicketCentralCommand command, CancellationToken ct)
    {
        if (guard.NotCentral() is { } notCentral) return notCentral.As<CopyTicket>();
        var viewer = await Viewer.ResolveAsync(caller, agreements, ct);
        if (!viewer.IsSuccess) return viewer.As<CopyTicket>();
        if (viewer.Value.Tenant is not { } tenant) return Result<CopyTicket>.Forbidden("Staff open files in the archive's own Explorer.");

        var asset = await store.AssetAsync(command.Id, ct);
        if (asset is null || !AssetAccess.CanDownload(asset, tenant, hasReadLink: true, await grants.HasAsync(asset, tenant, ct)) || asset.StorageItemId is not { } item)
            return Result<CopyTicket>.NotFound(CentralMessages.NoSuchAsset);

        var ticket = await storage.ExportTicketAsync(item, tenant, ct);
        if (!ticket.IsSuccess) return ticket;
        log.Add(ActivityKinds.CopiedToPublication, asset.CollectionId, asset.Id, $"{asset.FileName} → {tenant}", viewer.Value.AgreementId);
        await store.SaveAsync(ct);
        return ticket;
    }
}
