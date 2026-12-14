using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Modules.Archiving.Core.CentralAggregate;
using soft.square.net.WebApi.Modules.Archiving.Core.RecordAggregate;

namespace soft.square.net.WebApi.Modules.Archiving.UseCases.Central;

/// <summary>
/// Who is looking at the catalogue: the central unit's staff (<c>archiving.central.curate</c> or <c>.manage</c>, who see every
/// collection), or a publication (a cross-tenant caller whose agreement allows <c>archive.read</c>, who sees only what
/// <see cref="AssetAccess"/> lets it).
/// </summary>
public sealed record Viewer(bool Staff, string? Tenant, Agreement? Agreement)
{
    public Guid? AgreementId => Agreement?.Id;

    public static async Task<Result<Viewer>> ResolveAsync(ArchiveCaller caller, AgreementResolver agreements, CancellationToken ct)
    {
        if (caller.IsCrossTenant)
        {
            var agreement = await agreements.ForAsync(caller.CallerTenant, Agreement.ArchiveRead, ct);
            return agreement.IsSuccess ? new Viewer(false, caller.CallerTenant, agreement.Value) : agreement.As<Viewer>();
        }
        return await caller.HoldsAnyAsync(ct, ArchivingPermissions.CentralCurate, ArchivingPermissions.CentralManage)
            ? new Viewer(true, null, null)
            : Result<Viewer>.Forbidden(CentralMessages.Denied);
    }
}

/// <summary>
/// Search the central catalogue: text in the file name, titles, credit, keywords and links (Arabic letters normalized),
/// collection, licence, kind of file, language, state. A publication gets only what it may see: its own files in any
/// state, and the others' stored files that are open to it (org-wide, or naming it); never withdrawn ones. Most recently
/// deposited first.
/// </summary>
public sealed record SearchCatalogQuery(string? Text, Guid? CollectionId, string? Licence, string? ContentType, string? Language, AssetState? State,
    int Page = 1, int PageSize = 20) : IQuery<Result<AssetPage>>;

public sealed class SearchCatalogHandler(ICentralStore store, CentralGuard guard, ArchiveCaller caller, AgreementResolver agreements, ActivityLog log,
    IOptions<ArchivingOptions> options, Search.AssetSearcher searcher, Requests.AccessGrants grants) : IQueryHandler<SearchCatalogQuery, Result<AssetPage>>
{
    public async ValueTask<Result<AssetPage>> Handle(SearchCatalogQuery query, CancellationToken ct)
    {
        if (guard.NotCentral() is { } notCentral) return notCentral.As<AssetPage>();
        var viewer = await Viewer.ResolveAsync(caller, agreements, ct);
        if (!viewer.IsSuccess) return viewer.As<AssetPage>();

        var page = Math.Max(1, query.Page);
        var size = Math.Clamp(query.PageSize, 1, Math.Max(1, options.Value.MaxPageSize));
        var text = SearchText.Normalize(query.Text);
        if (text.Length == 1) return Result<AssetPage>.Invalid(new ValidationError("Search for at least 2 characters."));
        var filter = new AssetFilter(text.Length == 0 ? null : text, query.CollectionId, Blank(query.Licence), Blank(query.ContentType), Blank(query.Language),
            query.State, viewer.Value.Tenant, (page - 1) * size, size);
        // The index when there is one (ranked), else SQL; either way the database decides what the viewer may see (see AssetSearcher).
        var (assets, total) = await searcher.SearchAsync(filter, ct);

        // The store trims in SQL; the rule is applied again here, so a mistake in one cannot show a file the other would hide.
        if (viewer.Value.Tenant is { } tenant)
            assets = [.. assets.Where(a => AssetAccess.CanSee(a, tenant, hasReadLink: true))];
        if (!viewer.Value.Staff)
        {
            log.Add(ActivityKinds.Browsed, query.CollectionId, null, string.IsNullOrWhiteSpace(query.Text) ? null : query.Text.Trim(), viewer.Value.AgreementId);
            await store.SaveAsync(ct);
        }
        var summaries = new List<AssetSummary>(assets.Count);
        foreach (var asset in assets)
        {
            // A grant is looked up only for a file that is closed to the publication otherwise.
            var may = viewer.Value.Tenant is { } asking && (AssetAccess.CanDownload(asset, asking, hasReadLink: true)
                || AssetAccess.CanDownload(asset, asking, hasReadLink: true, await grants.HasAsync(asset, asking, ct)));
            summaries.Add(AssetSummary.From(asset) with { CanDownload = may });
        }
        return new AssetPage(summaries, total, page, size);
    }

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

/// <summary>One file with what the archive keeps about it; an unfinished import is brought up to date first. A publication reads a preview-level view of what it may see (anything else is "no such file", never "forbidden": it does not learn what exists).</summary>
public sealed record GetAssetQuery(Guid Id) : IQuery<Result<AssetDetail>>;

public sealed class GetAssetHandler(ICentralStore store, CentralGuard guard, ArchiveCaller caller, AgreementResolver agreements, ImportSync imports,
    ActivityLog log, Requests.AccessGrants grants) : IQueryHandler<GetAssetQuery, Result<AssetDetail>>
{
    public async ValueTask<Result<AssetDetail>> Handle(GetAssetQuery query, CancellationToken ct)
    {
        if (guard.NotCentral() is { } notCentral) return notCentral.As<AssetDetail>();
        var viewer = await Viewer.ResolveAsync(caller, agreements, ct);
        if (!viewer.IsSuccess) return viewer.As<AssetDetail>();

        var asset = await store.AssetAsync(query.Id, ct);
        if (asset is null || (viewer.Value.Tenant is { } t && !AssetAccess.CanSee(asset, t, hasReadLink: true)))
            return Result<AssetDetail>.NotFound(CentralMessages.NoSuchAsset);

        var changed = await imports.RefreshAsync(asset, ct);
        if (!viewer.Value.Staff) log.Add(ActivityKinds.Previewed, asset.CollectionId, asset.Id, asset.FileName, viewer.Value.AgreementId);
        if (changed || !viewer.Value.Staff) await store.SaveAsync(ct);
        var canDownload = viewer.Value.Tenant is { } tenant ? AssetAccess.CanDownload(asset, tenant, hasReadLink: true, await grants.HasAsync(asset, tenant, ct)) : asset.State == AssetState.Stored;
        return AssetDetail.From(asset, canDownload);
    }
}

/// <summary>The activity log, newest first (<c>archiving.central.curate</c> or <c>.manage</c>): by kind, collection, asset or the publication the user came from.</summary>
public sealed record ListActivityQuery(string? Kind, Guid? CollectionId, Guid? AssetId, string? UserTenantId, int Page = 1, int PageSize = 50) : IQuery<Result<ActivityPage>>;

public sealed class ListActivityHandler(ICentralStore store, CentralGuard guard, ArchiveCaller caller, IOptions<ArchivingOptions> options)
    : IQueryHandler<ListActivityQuery, Result<ActivityPage>>
{
    public async ValueTask<Result<ActivityPage>> Handle(ListActivityQuery query, CancellationToken ct)
    {
        if (guard.NotCentral() is { } notCentral) return notCentral.As<ActivityPage>();
        if (!await caller.HoldsAnyAsync(ct, ArchivingPermissions.CentralCurate, ArchivingPermissions.CentralManage))
            return Result<ActivityPage>.Forbidden(CentralMessages.Denied);
        var page = Math.Max(1, query.Page);
        var size = Math.Clamp(query.PageSize, 1, Math.Max(1, options.Value.MaxPageSize));
        var (entries, total) = await store.ActivityAsync(new ActivityFilter(Blank(query.Kind), query.CollectionId, query.AssetId, Blank(query.UserTenantId),
            (page - 1) * size, size), ct);
        return new ActivityPage([.. entries.Select(ActivityDto.From)], total, page, size);
    }

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

/// <summary>What the archive says about itself (any archiving permission): its mode, what it holds, and whether Organization can be read.</summary>
public sealed record GetStatusQuery : IQuery<Result<CentralStatus>>;

public sealed class GetStatusHandler(ICentralStore store, CentralGuard guard, ArchiveCaller caller, AgreementResolver agreements)
    : IQueryHandler<GetStatusQuery, Result<CentralStatus>>
{
    public async ValueTask<Result<CentralStatus>> Handle(GetStatusQuery query, CancellationToken ct)
    {
        if (!guard.IsCentral) return new CentralStatus(ArchivingModes.Connector, false, caller.ArchiveTenant, 0, 0, 0, false);
        var collections = await store.CollectionsAsync(ct);
        var counts = await store.AssetCountsAsync(ct);
        var readable = await agreements.AllAsync(ct) is not null;
        return new CentralStatus(ArchivingModes.Central, true, caller.ArchiveTenant, collections.Count, counts.Values.Sum(),
            counts.Where(c => c.Key.State == AssetState.Importing).Sum(c => c.Value), readable);
    }
}
