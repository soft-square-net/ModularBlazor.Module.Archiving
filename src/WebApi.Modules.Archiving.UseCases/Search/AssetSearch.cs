using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Modules.Archiving.Core.CentralAggregate;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Central;

namespace soft.square.net.WebApi.Modules.Archiving.UseCases.Search;

/// <summary>
/// Finds the assets of a catalogue search: in the OpenSearch index when there is one (ranked, Arabic and English stemming),
/// else, or when the cluster does not answer, or for a page the index cannot give, in SQL. Either way <b>the database decides</b>: every
/// hit is read again and kept only if <see cref="AssetAccess.CanSee"/> allows it for the viewer, so a stale, rebuilt, wrong or
/// tampered index can lose a file from a page but never show one the caller may not see.
/// </summary>
public sealed class AssetSearcher(ICentralStore store, IAssetIndex index, IAssetReader reader, ILogger<AssetSearcher> log)
{
    public async Task<(IReadOnlyList<ArchiveAsset> Assets, int Total)> SearchAsync(AssetFilter filter, CancellationToken ct)
    {
        if (index.Enabled && filter.Skip + filter.Take <= AssetSearchQuery.MaxWindow)
        {
            try
            {
                var hits = await index.SearchAsync(AssetSearchQuery.Build(filter), ct);
                if (hits is not null)
                {
                    var found = await reader.AssetsAsync(hits.Ids, ct);
                    var assets = hits.Ids.Where(found.ContainsKey).Select(id => found[id]).Where(a => Allowed(a, filter)).ToList();
                    return (assets, (int)Math.Min(hits.Total, int.MaxValue));
                }
            }
            catch (AssetIndexUnavailableException e)
            {
                log.LogWarning(e, "Archiving: the search index did not answer; the catalogue is searched in SQL.");
            }
        }
        return await store.SearchAssetsAsync(filter, ct);
    }

    /// <summary>The visibility rule (for a publication) and the filters, applied to what the database holds now.</summary>
    private static bool Allowed(ArchiveAsset a, AssetFilter f) =>
        (f.ViewerTenant is not { } tenant || AssetAccess.CanSee(a, tenant, hasReadLink: true))
        && (f.CollectionId is not { } collection || a.CollectionId == collection)
        && (f.State is not { } state || a.State == state);
}

/// <summary>Brings the index in line with the database: after a save, and by a rebuild.</summary>
public sealed class AssetIndexer(IAssetIndex index, IAssetReader reader)
{
    /// <summary>Writes these assets' documents (names of keywords and terms looked up once for the batch).</summary>
    public async Task UpsertAsync(IReadOnlyList<ArchiveAsset> assets, CancellationToken ct)
    {
        if (assets.Count == 0) return;
        var keys = assets.SelectMany(a => a.KeywordList.Concat(a.TermList)).Distinct(StringComparer.Ordinal).ToList();
        var names = await reader.NamesAsync(keys, ct);
        await index.UpsertAsync([.. assets.Select(a => AssetDocument.From(a, names))], ct);
    }
}

/// <summary>The index is not configured, or not reachable.</summary>
public static class SearchMessages
{
    public const string NoIndex = "There is no search index: set Archiving:OpenSearchUrl to the archive's OpenSearch.";
    public const string IndexDown = "The search index did not answer; try again shortly.";
}

/// <summary>What one step of a rebuild did: how many files it wrote, and the cursor for the next step (null: done).</summary>
public sealed record ReindexResult(int Indexed, int? Next);

/// <summary>
/// Rebuilds the search index (<c>archiving.central.manage</c>), one step at a time: the first call (no cursor) drops and makes the index
/// again, then each call writes one batch of files and answers the cursor of the next, until it is null. The catalogue is searched in
/// SQL while the index is being rebuilt. Needed after losing the index, a change of its mappings (<c>IndexDefinition.MappingVersion</c>), or
/// a long outage of the cluster (writes during an outage are not queued).
/// </summary>
public sealed record ReindexAssetsCommand(int? After) : ICommand<Result<ReindexResult>>;

public sealed class ReindexAssetsHandler(ICentralStore store, CentralGuard guard, ArchiveCaller caller, IAssetIndex index, IAssetReader reader, AssetIndexer indexer,
    ActivityLog log, IOptions<ArchivingOptions> options) : ICommandHandler<ReindexAssetsCommand, Result<ReindexResult>>
{
    public async ValueTask<Result<ReindexResult>> Handle(ReindexAssetsCommand command, CancellationToken ct)
    {
        if (guard.NotCentral() is { } notCentral) return notCentral.As<ReindexResult>();
        if (!await caller.HoldsAsync(ArchivingPermissions.CentralManage, ct)) return Result<ReindexResult>.Forbidden(CentralMessages.Denied);
        if (!index.Enabled) return Result<ReindexResult>.Unavailable(SearchMessages.NoIndex);
        try
        {
            if (command.After is null) await index.ResetAsync(ct);
            var batch = Math.Clamp(options.Value.SearchReindexBatch, 1, 1000);
            var assets = await reader.PageAsync(command.After ?? 0, batch, ct);
            await indexer.UpsertAsync(assets, ct);
            int? next = assets.Count == batch ? (command.After ?? 0) + batch : null;
            if (command.After is null || next is null)
            {
                log.Add(ActivityKinds.CollectionChanged, null, null, next is null ? "search index rebuilt" : "search index rebuild started");
                await store.SaveAsync(ct);
            }
            return new ReindexResult(assets.Count, next);
        }
        catch (AssetIndexUnavailableException)
        {
            return Result<ReindexResult>.Unavailable(SearchMessages.IndexDown);
        }
    }
}
