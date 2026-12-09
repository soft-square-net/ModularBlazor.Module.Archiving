using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using soft.square.net.WebApi.Modules.Archiving.Core.CentralAggregate;
using soft.square.net.WebApi.Modules.Archiving.Infrastructure.Data;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Search;

namespace soft.square.net.WebApi.Modules.Archiving.Infrastructure.Search;

/// <summary><see cref="IAssetReader"/> on the request's <see cref="ArchivingDbContext"/>: reads, never tracked.</summary>
internal sealed class AssetReader(ArchivingDbContext db) : IAssetReader
{
    public async Task<IReadOnlyDictionary<Guid, ArchiveAsset>> AssetsAsync(IEnumerable<Guid> ids, CancellationToken ct)
    {
        var wanted = ids.Distinct().ToList();
        if (wanted.Count == 0) return new Dictionary<Guid, ArchiveAsset>();
        return (await db.Assets.AsNoTracking().Where(a => wanted.Contains(a.Id)).ToListAsync(ct)).ToDictionary(a => a.Id);
    }

    public async Task<IReadOnlyList<ArchiveAsset>> PageAsync(int skip, int take, CancellationToken ct) =>
        await db.Assets.AsNoTracking().OrderBy(a => a.Id).Skip(skip).Take(take).ToListAsync(ct);

    public async Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> NamesAsync(IEnumerable<string> keys, CancellationToken ct)
    {
        var wanted = keys.Distinct(StringComparer.Ordinal).ToList();
        if (wanted.Count == 0) return new Dictionary<string, IReadOnlyList<string>>();
        var mappings = await db.TermMappings.AsNoTracking().Where(m => wanted.Contains(m.ArchiveKey)).Select(m => new { m.ArchiveKey, m.Name }).ToListAsync(ct);
        return mappings.GroupBy(m => m.ArchiveKey).ToDictionary(g => g.Key, g => (IReadOnlyList<string>)[.. g.Select(m => m.Name)]);
    }
}

/// <summary>
/// Keeps the index in step with the database: <see cref="CentralStore"/> calls <see cref="Capture"/> before it saves and
/// <see cref="FlushAsync"/> after, so every path that changes an asset (a deposit, an import finishing, a curation, a narrowing, a
/// withdrawal, and the phases that come) reaches the index through one place. A failure never fails the request, and never leaks:
/// the database already holds the truth, search re-checks every hit against it, and a rebuild repairs the index.
/// </summary>
internal sealed class AssetIndexSync(ArchivingDbContext db, IAssetIndex index, AssetReader reader, ILogger<AssetIndexSync> log)
{
    private List<Guid> _changed = [];
    private List<Guid> _removed = [];

    public void Capture()
    {
        if (!index.Enabled) return;
        var entries = db.ChangeTracker.Entries<ArchiveAsset>().ToList();
        _changed = [.. entries.Where(e => e.State is EntityState.Added or EntityState.Modified).Select(e => e.Entity.Id)];
        _removed = [.. entries.Where(e => e.State is EntityState.Deleted).Select(e => e.Entity.Id)];
    }

    public async Task FlushAsync(CancellationToken ct)
    {
        var (changed, removed) = (_changed, _removed);
        (_changed, _removed) = ([], []);
        if (!index.Enabled || (changed.Count == 0 && removed.Count == 0)) return;
        try
        {
            if (removed.Count > 0) await index.RemoveAsync(removed, ct);
            if (changed.Count > 0)
            {
                var assets = (await reader.AssetsAsync(changed, ct)).Values.ToList();
                await new AssetIndexer(index, reader).UpsertAsync(assets, ct);
            }
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            log.LogWarning(e, "Archiving: the search index could not be updated for {Count} files; rebuild it (POST /central/search/reindex) when the cluster is back.",
                changed.Count + removed.Count);
        }
    }
}
