using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Modules.Archiving.Core.CentralAggregate;

namespace soft.square.net.WebApi.Modules.Archiving.UseCases.Central;

/// <summary>The agreements of the archive (<c>archiving.central.manage</c>): every link that names this tenant, from Organization's replica, with the collection each opened.</summary>
public sealed record ListAgreementsQuery : IQuery<Result<IReadOnlyList<AgreementDto>>>;

public sealed class ListAgreementsHandler(ICentralStore store, CentralGuard guard, ArchiveCaller caller, AgreementResolver agreements)
    : IQueryHandler<ListAgreementsQuery, Result<IReadOnlyList<AgreementDto>>>
{
    public async ValueTask<Result<IReadOnlyList<AgreementDto>>> Handle(ListAgreementsQuery query, CancellationToken ct)
    {
        if (guard.NotCentral() is { } notCentral) return notCentral.As<IReadOnlyList<AgreementDto>>();
        if (!await caller.HoldsAnyAsync(ct, ArchivingPermissions.CentralManage, ArchivingPermissions.CentralCurate))
            return Result<IReadOnlyList<AgreementDto>>.Forbidden(CentralMessages.Denied);
        var all = await agreements.AllAsync(ct);
        if (all is null) return Result<IReadOnlyList<AgreementDto>>.Unavailable(CentralMessages.AgreementsUnreadable);
        var collections = (await store.CollectionsAsync(ct)).ToDictionary(c => c.SourceTenantId, StringComparer.OrdinalIgnoreCase);
        return Result<IReadOnlyList<AgreementDto>>.Success([.. all.OrderBy(a => a.FromTenant, StringComparer.OrdinalIgnoreCase)
            .ThenByDescending(a => a.RequestedAt).Select(a => AgreementDto.From(a, collections.GetValueOrDefault(a.FromTenant)))]);
    }
}

/// <summary>The collections with their quota, use and files by state (<c>archiving.central.curate</c> or <c>.manage</c>).</summary>
public sealed record ListCollectionsQuery : IQuery<Result<IReadOnlyList<CollectionDto>>>;

public sealed class ListCollectionsHandler(ICentralStore store, CentralGuard guard, ArchiveCaller caller)
    : IQueryHandler<ListCollectionsQuery, Result<IReadOnlyList<CollectionDto>>>
{
    public async ValueTask<Result<IReadOnlyList<CollectionDto>>> Handle(ListCollectionsQuery query, CancellationToken ct)
    {
        if (guard.NotCentral() is { } notCentral) return notCentral.As<IReadOnlyList<CollectionDto>>();
        if (!await caller.HoldsAnyAsync(ct, ArchivingPermissions.CentralCurate, ArchivingPermissions.CentralManage))
            return Result<IReadOnlyList<CollectionDto>>.Forbidden(CentralMessages.Denied);
        var counts = await store.AssetCountsAsync(ct);
        return Result<IReadOnlyList<CollectionDto>>.Success([.. (await store.CollectionsAsync(ct)).OrderBy(c => c.Name).Select(c => CollectionDto.From(c, counts))]);
    }
}

/// <summary>Renames a collection (<c>archiving.central.manage</c>); its owner, quota and folder are not the centre's to change here.</summary>
public sealed record RenameCollectionCommand(Guid Id, string Name) : ICommand<Result<CollectionDto>>;

public sealed class RenameCollectionHandler(ICentralStore store, CentralGuard guard, ArchiveCaller caller, ActivityLog log)
    : ICommandHandler<RenameCollectionCommand, Result<CollectionDto>>
{
    public async ValueTask<Result<CollectionDto>> Handle(RenameCollectionCommand command, CancellationToken ct)
    {
        if (guard.NotCentral() is { } notCentral) return notCentral.As<CollectionDto>();
        if (!await caller.HoldsAsync(ArchivingPermissions.CentralManage, ct)) return Result<CollectionDto>.Forbidden(CentralMessages.Denied);
        var collection = await store.CollectionAsync(command.Id, ct);
        if (collection is null) return Result<CollectionDto>.NotFound(CentralMessages.NoSuchCollection);
        try { collection.Rename(command.Name, guard.Now); }
        catch (DomainException e) { return Result<CollectionDto>.Invalid(new ValidationError(e.Message)); }
        log.Add(ActivityKinds.CollectionChanged, collection.Id, null, "renamed: " + collection.Name);
        await store.SaveAsync(ct);
        return CollectionDto.From(collection, await store.AssetCountsAsync(ct));
    }
}

/// <summary>
/// Brings the collections in line with the agreements, and finishes the imports Storage ran (<c>archiving.central.manage</c>):
/// a collection whose publication no longer has an Active link that allows deposits or reads is frozen at once (nothing new, nobody
/// else reads; the files stay and the owner decides later); one whose agreement is Active takes its default visibility and
/// quota; every unfinished import is asked about.
/// </summary>
public sealed record SyncCommand : ICommand<Result<SyncResult>>;

public sealed class SyncHandler(ICentralStore store, CentralGuard guard, ArchiveCaller caller, CentralSync sync)
    : ICommandHandler<SyncCommand, Result<SyncResult>>
{
    public async ValueTask<Result<SyncResult>> Handle(SyncCommand command, CancellationToken ct)
    {
        if (guard.NotCentral() is { } notCentral) return notCentral.As<SyncResult>();
        if (!await caller.HoldsAsync(ArchivingPermissions.CentralManage, ct)) return Result<SyncResult>.Forbidden(CentralMessages.Denied);
        var result = await sync.RunAsync(ct);
        await store.SaveAsync(ct);
        return result;
    }
}

/// <summary>
/// The work of a sync, without the caller: <see cref="SyncHandler"/> (the staff's button) and the background worker both run it. Brings the
/// collections in line with the agreements (a link's quota change reaches the collection at once), finishes the imports Storage ran,
/// and makes Storage's quota tree the owner of the quota (D18a): the collection's limit is pushed to its node there and its use is read back
/// (what Storage holds plus the deposits still importing). The caller saves.
/// </summary>
public sealed class CentralSync(ICentralStore store, CentralGuard guard, AgreementResolver agreements, ImportSync imports, IArchiveStorage storage, ActivityLog log)
{
    public async Task<SyncResult> RunAsync(CancellationToken ct)
    {
        var now = guard.Now;
        int changed = 0, frozen = 0;
        var all = await agreements.AllAsync(ct);
        var collections = await store.CollectionsAsync(ct);
        if (all is not null)
            foreach (var collection in collections.Where(c => !c.SourceTenantId.StartsWith(LegacyCollections.Prefix, StringComparison.Ordinal)))
            {
                var links = all.Where(a => string.Equals(a.FromTenant, collection.SourceTenantId, StringComparison.OrdinalIgnoreCase)).ToList();
                var current = links.Where(a => a.Allows(Agreement.ArchiveDeposit) || a.Allows(Agreement.ArchiveRead))
                    .OrderByDescending(a => a.DecidedAt ?? a.RequestedAt).FirstOrDefault();
                if (current is null)
                {
                    if (collection.State == CollectionState.Frozen) continue;
                    collection.Freeze(now);
                    log.Add(ActivityKinds.CollectionFrozen, collection.Id, null, "no active agreement", links.FirstOrDefault()?.Id);
                    frozen++;
                    changed++;
                    continue;
                }
                var visibility = VisibilityNames.TryParse(current.DefaultVisibility, out var v) ? v : ArchiveVisibility.Organization;
                if (collection.State == CollectionState.Active && collection.DefaultVisibility == visibility && collection.QuotaBytes == current.CollectionQuotaBytes)
                    continue;
                collection.Agree(visibility, current.CollectionQuotaBytes, now);
                log.Add(ActivityKinds.CollectionChanged, collection.Id, null, "agreement", current.Id);
                changed++;
            }

        int stored = 0, failed = 0, waiting = 0;
        var stillImporting = new List<ArchiveAsset>();
        foreach (var asset in await store.ImportingAsync(200, ct))
        {
            await imports.RefreshAsync(asset, ct);
            switch (asset.State)
            {
                case AssetState.Stored: stored++; break;
                case AssetState.Failed: failed++; break;
                default: waiting++; stillImporting.Add(asset); break;
            }
        }

        await MirrorQuotasAsync(collections, stillImporting, now, ct);
        return new SyncResult(changed, frozen, stored, failed, waiting);
    }

    /// <summary>
    /// For each collection with a folder: the limit goes to its node in Storage's quota tree when that differs, and the collection's use
    /// becomes what Storage counts plus the bytes of its deposits still importing. Storage not answering leaves the collection as it is.
    /// More than 200 importing assets: the ones not looked at yet are added by the next run (the use is aligned only when all are known).
    /// </summary>
    private async Task MirrorQuotasAsync(IReadOnlyList<Collection> collections, List<ArchiveAsset> stillImporting, DateTimeOffset now, CancellationToken ct)
    {
        var importingBytes = stillImporting.GroupBy(a => a.CollectionId).ToDictionary(g => g.Key, g => g.Sum(a => a.Size));
        foreach (var collection in collections.Where(c => c.FolderId is not null && !c.SourceTenantId.StartsWith(LegacyCollections.Prefix, StringComparison.Ordinal)))
        {
            var folder = collection.FolderId!.Value;
            var usage = await storage.CollectionUsageAsync(folder, ct);
            if (usage is null) continue;
            if (usage.Limit != collection.QuotaBytes && (await storage.SetCollectionQuotaAsync(folder, collection.QuotaBytes, ct)).IsSuccess)
                log.AddSystem(ActivityKinds.CollectionChanged, collection.Id, null, "quota in Storage's quota tree");
            collection.AlignUsed(usage.Used + usage.Pending + importingBytes.GetValueOrDefault(collection.Id), now);
        }
    }
}

/// <summary>
/// Narrows who may see a file (<c>archiving.central.manage</c>): the centre may only narrow, for legal or curation reasons, and
/// the reason is logged. Widening is the owner's decision, never the centre's.
/// </summary>
public sealed record NarrowAssetCommand(Guid Id, string Visibility, IReadOnlyList<string>? AllowedTenants, string Reason) : ICommand<Result<AssetDetail>>;

public sealed class NarrowAssetHandler(ICentralStore store, CentralGuard guard, ArchiveCaller caller, ActivityLog log) : ICommandHandler<NarrowAssetCommand, Result<AssetDetail>>
{
    public async ValueTask<Result<AssetDetail>> Handle(NarrowAssetCommand command, CancellationToken ct)
    {
        if (guard.NotCentral() is { } notCentral) return notCentral.As<AssetDetail>();
        if (!await caller.HoldsAsync(ArchivingPermissions.CentralManage, ct)) return Result<AssetDetail>.Forbidden(CentralMessages.Denied);
        if (!VisibilityNames.TryParse(command.Visibility, out var to)) return Result<AssetDetail>.Invalid(new ValidationError("Visibility is owner, publications or organization."));
        if (string.IsNullOrWhiteSpace(command.Reason)) return Result<AssetDetail>.Invalid(new ValidationError("Say why: narrowing is logged with its reason."));
        var asset = await store.AssetAsync(command.Id, ct);
        if (asset is null) return Result<AssetDetail>.NotFound(CentralMessages.NoSuchAsset);
        var before = VisibilityNames.Of(asset.Visibility);
        try { asset.Narrow(to, command.AllowedTenants, guard.Now); }
        catch (DomainException e) { return Result<AssetDetail>.Conflict(e.Message); }
        log.Add(ActivityKinds.VisibilityChanged, asset.CollectionId, asset.Id, $"{before} -> {VisibilityNames.Of(asset.Visibility)}: {command.Reason.Trim()}");
        await store.SaveAsync(ct);
        return AssetDetail.From(asset, asset.State == AssetState.Stored);
    }
}

/// <summary>Takes a file out of service (<c>archiving.central.manage</c>): kept, never served to anyone but its owner again; a withdrawal is never a silent delete.</summary>
public sealed record WithdrawAssetCommand(Guid Id, string Reason) : ICommand<Result<AssetDetail>>;

public sealed class WithdrawAssetHandler(ICentralStore store, CentralGuard guard, ArchiveCaller caller, ActivityLog log) : ICommandHandler<WithdrawAssetCommand, Result<AssetDetail>>
{
    public async ValueTask<Result<AssetDetail>> Handle(WithdrawAssetCommand command, CancellationToken ct)
    {
        if (guard.NotCentral() is { } notCentral) return notCentral.As<AssetDetail>();
        if (!await caller.HoldsAsync(ArchivingPermissions.CentralManage, ct)) return Result<AssetDetail>.Forbidden(CentralMessages.Denied);
        if (string.IsNullOrWhiteSpace(command.Reason)) return Result<AssetDetail>.Invalid(new ValidationError("Say why: a withdrawal is logged with its reason."));
        var asset = await store.AssetAsync(command.Id, ct);
        if (asset is null) return Result<AssetDetail>.NotFound(CentralMessages.NoSuchAsset);
        if (asset.State != AssetState.Withdrawn)
        {
            asset.Withdraw(command.Reason, guard.Now);
            log.Add(ActivityKinds.Withdrawn, asset.CollectionId, asset.Id, command.Reason.Trim());
            await store.SaveAsync(ct);
        }
        return AssetDetail.From(asset, false);
    }
}

/// <summary>One language's texts and the keywords and terms (by archive key) a curator sets on a file: the descriptive part only.</summary>
public sealed record CurateAssetCommand(Guid Id, IReadOnlyList<DepositText> Texts, string? Credit, IReadOnlyList<string> Keywords, IReadOnlyList<string> Terms)
    : ICommand<Result<AssetDetail>>;

public sealed class CurateAssetHandler(ICentralStore store, CentralGuard guard, ArchiveCaller caller, ActivityLog log) : ICommandHandler<CurateAssetCommand, Result<AssetDetail>>
{
    public async ValueTask<Result<AssetDetail>> Handle(CurateAssetCommand command, CancellationToken ct)
    {
        if (guard.NotCentral() is { } notCentral) return notCentral.As<AssetDetail>();
        if (!await caller.HoldsAnyAsync(ct, ArchivingPermissions.CentralCurate, ArchivingPermissions.CentralManage)) return Result<AssetDetail>.Forbidden(CentralMessages.Denied);
        var asset = await store.AssetAsync(command.Id, ct);
        if (asset is null) return Result<AssetDetail>.NotFound(CentralMessages.NoSuchAsset);
        asset.Curate([.. command.Texts.Select(t => new ArchiveAsset.Text(t.Language, t.Title, t.Description))], command.Credit, command.Keywords, command.Terms, guard.Now);
        log.Add(ActivityKinds.Curated, asset.CollectionId, asset.Id);
        await store.SaveAsync(ct);
        return AssetDetail.From(asset, asset.State == AssetState.Stored);
    }
}

/// <summary>The keywords and terms the archive mapped, by kind, flagged ones first (<c>archiving.central.curate</c>): what the archivists confirm or merge.</summary>
public sealed record ListMappingsQuery(string? Kind, bool? NeedsCuration, string? Text, int Page = 1, int PageSize = 50) : IQuery<Result<MappingPage>>;

public sealed class ListMappingsHandler(ICentralStore store, CentralGuard guard, ArchiveCaller caller, IOptions<ArchivingOptions> options)
    : IQueryHandler<ListMappingsQuery, Result<MappingPage>>
{
    public async ValueTask<Result<MappingPage>> Handle(ListMappingsQuery query, CancellationToken ct)
    {
        if (guard.NotCentral() is { } notCentral) return notCentral.As<MappingPage>();
        if (!await caller.HoldsAnyAsync(ct, ArchivingPermissions.CentralCurate, ArchivingPermissions.CentralManage)) return Result<MappingPage>.Forbidden(CentralMessages.Denied);
        var page = Math.Max(1, query.Page);
        var size = Math.Clamp(query.PageSize, 1, Math.Max(1, options.Value.MaxPageSize));
        var (mappings, total) = await store.MappingsAsync(new MappingFilter(string.IsNullOrWhiteSpace(query.Kind) ? null : query.Kind.Trim().ToLowerInvariant(),
            query.NeedsCuration, string.IsNullOrWhiteSpace(query.Text) ? null : Core.RecordAggregate.SearchText.Normalize(query.Text), (page - 1) * size, size), ct);
        return new MappingPage([.. mappings.Select(MappingDto.From)], total, page, size);
    }
}

/// <summary>Confirms a mapped keyword or term: the archivists checked it (<c>archiving.central.curate</c>).</summary>
public sealed record ConfirmMappingCommand(Guid Id) : ICommand<Result<MappingDto>>;

public sealed class ConfirmMappingHandler(ICentralStore store, CentralGuard guard, ArchiveCaller caller) : ICommandHandler<ConfirmMappingCommand, Result<MappingDto>>
{
    public async ValueTask<Result<MappingDto>> Handle(ConfirmMappingCommand command, CancellationToken ct)
    {
        if (guard.NotCentral() is { } notCentral) return notCentral.As<MappingDto>();
        if (!await caller.HoldsAnyAsync(ct, ArchivingPermissions.CentralCurate, ArchivingPermissions.CentralManage)) return Result<MappingDto>.Forbidden(CentralMessages.Denied);
        var mapping = await store.MappingAsync(command.Id, ct);
        if (mapping is null) return Result<MappingDto>.NotFound("The archive has no such keyword or term.");
        mapping.Confirm();
        await store.SaveAsync(ct);
        return MappingDto.From(mapping);
    }
}
