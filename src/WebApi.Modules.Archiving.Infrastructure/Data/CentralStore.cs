using Microsoft.EntityFrameworkCore;
using soft.square.net.WebApi.Modules.Archiving.Core.CentralAggregate;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Central;

namespace soft.square.net.WebApi.Modules.Archiving.Infrastructure.Data;

/// <summary><see cref="ICentralStore"/> on the request's <see cref="ArchivingDbContext"/> (the archive tenant's database).</summary>
/// <param name="indexSync">Keeps the search index in step with every save (null in a plain store, as in tests: no index).</param>
internal sealed class CentralStore(ArchivingDbContext db, Search.AssetIndexSync? indexSync = null) : ICentralStore
{
    public Task<Collection?> CollectionAsync(Guid id, CancellationToken ct) => db.Collections.FirstOrDefaultAsync(c => c.Id == id, ct);

    public async Task<Collection?> CollectionOfAsync(string sourceTenantId, CancellationToken ct) =>
        Staged<Collection>(c => string.Equals(c.SourceTenantId, sourceTenantId, StringComparison.OrdinalIgnoreCase))
        ?? await db.Collections.FirstOrDefaultAsync(c => c.SourceTenantId == sourceTenantId, ct);

    public async Task<IReadOnlyList<Collection>> CollectionsAsync(CancellationToken ct) => await db.Collections.OrderBy(c => c.Name).ToListAsync(ct);

    public Task<ArchiveAsset?> AssetAsync(Guid id, CancellationToken ct) => db.Assets.FirstOrDefaultAsync(a => a.Id == id, ct);

    public async Task<IReadOnlyList<ArchiveAsset>> AssetsOfStorageItemsAsync(IReadOnlyCollection<Guid> itemIds, CancellationToken ct) =>
        await db.Assets.AsNoTracking().Where(a => a.StorageItemId != null && itemIds.Contains(a.StorageItemId.Value)).ToListAsync(ct);

    public Task<ArchiveAsset?> AssetByKeyAsync(Guid collectionId, string sourceFileId, int sourceVersion, string sha256, CancellationToken ct) =>
        db.Assets.FirstOrDefaultAsync(a => a.CollectionId == collectionId && a.SourceFileId == sourceFileId && a.SourceVersion == sourceVersion
                                           && a.Sha256 == sha256, ct);

    public async Task<(IReadOnlyList<ArchiveAsset> Assets, int Total)> SearchAssetsAsync(AssetFilter filter, CancellationToken ct)
    {
        var query = db.Assets.AsNoTracking();
        if (filter.ViewerTenant is { } viewer)
        {
            // What a publication may see (AssetAccess.CanSee, in SQL): its own files in any state; the others' only when stored and open to it.
            var padded = " " + viewer + " ";
            query = query.Where(a => a.SourceTenantId == viewer
                || (a.State == AssetState.Stored
                    && (a.Visibility == ArchiveVisibility.Organization
                        || (a.Visibility == ArchiveVisibility.Publications && a.AllowedTenants != null && (" " + a.AllowedTenants + " ").Contains(padded)))));
        }
        if (filter.Text is { } text)
            foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(8))
                query = query.Where(a => a.SearchKey != null && a.SearchKey.Contains(word));
        if (filter.CollectionId is { } collection) query = query.Where(a => a.CollectionId == collection);
        if (filter.Licence is { } licence) query = query.Where(a => a.Licence == licence);
        if (filter.ContentTypePrefix is { } type) query = query.Where(a => a.ContentType.StartsWith(type));
        if (filter.Language is { } language) query = query.Where(a => a.Language == language);
        if (filter.State is { } state) query = query.Where(a => a.State == state);
        var total = await query.CountAsync(ct);
        var assets = await query.OrderByDescending(a => a.DepositedAt).Skip(filter.Skip).Take(filter.Take).ToListAsync(ct);
        return (assets, total);
    }

    public async Task<IReadOnlyList<(Collection Collection, int Visible)>> VisibleCollectionsAsync(string viewerTenant, CancellationToken ct)
    {
        var padded = " " + viewerTenant + " ";
        // The same rule as the catalogue search (AssetAccess.CanSee, in SQL), counted per collection.
        var counts = await db.Assets.AsNoTracking()
            .Where(a => a.SourceTenantId == viewerTenant
                || (a.State == AssetState.Stored
                    && (a.Visibility == ArchiveVisibility.Organization
                        || (a.Visibility == ArchiveVisibility.Publications && a.AllowedTenants != null && (" " + a.AllowedTenants + " ").Contains(padded)))))
            .GroupBy(a => a.CollectionId).Select(g => new { CollectionId = g.Key, Count = g.Count() }).ToListAsync(ct);
        if (counts.Count == 0) return [];
        var ids = counts.Select(c => c.CollectionId).ToList();
        var collections = await db.Collections.AsNoTracking().Where(c => ids.Contains(c.Id)).ToListAsync(ct);
        return [.. collections.Select(c => (c, counts.First(x => x.CollectionId == c.Id).Count))];
    }

    public async Task<IReadOnlyList<ArchiveAsset>> ImportingAsync(int take, CancellationToken ct) =>
        await db.Assets.Where(a => a.State == AssetState.Importing).OrderBy(a => a.DepositedAt).Take(take).ToListAsync(ct);

    public async Task<(IReadOnlyList<ActivityEntry> Entries, int Total)> ActivityAsync(ActivityFilter filter, CancellationToken ct)
    {
        var query = db.Activity.AsNoTracking();
        if (filter.Kind is { } kind) query = query.Where(e => e.Kind == kind);
        if (filter.CollectionId is { } collection) query = query.Where(e => e.CollectionId == collection);
        if (filter.AssetId is { } asset) query = query.Where(e => e.AssetId == asset);
        if (filter.UserTenantId is { } tenant) query = query.Where(e => e.UserTenantId == tenant);
        var total = await query.CountAsync(ct);
        var entries = await query.OrderByDescending(e => e.At).ThenByDescending(e => e.Id).Skip(filter.Skip).Take(filter.Take).ToListAsync(ct);
        return (entries, total);
    }

    public async Task<TermMapping?> FindMappingAsync(string kind, IReadOnlyList<string> sameAs, string nameKey, string language, CancellationToken ct)
    {
        var staged = Staged<TermMapping>(m => m.Kind == kind && (sameAs.Any(u => m.SameAsList.Contains(u, StringComparer.Ordinal))
                                                                  || (m.NameKey == nameKey && m.Language == language)));
        if (staged is not null) return staged;
        foreach (var url in sameAs)
        {
            // The URLs are stored space separated: " url " cannot match inside another.
            var padded = " " + url + " ";
            var bySameAs = await db.TermMappings.FirstOrDefaultAsync(m => m.Kind == kind && m.SameAs != null && (" " + m.SameAs + " ").Contains(padded), ct);
            if (bySameAs is not null) return bySameAs;
        }
        return await db.TermMappings.FirstOrDefaultAsync(m => m.Kind == kind && m.NameKey == nameKey && m.Language == language, ct);
    }

    public Task<TermMapping?> MappingAsync(Guid id, CancellationToken ct) => db.TermMappings.FirstOrDefaultAsync(m => m.Id == id, ct);

    public async Task<(IReadOnlyList<TermMapping> Mappings, int Total)> MappingsAsync(MappingFilter filter, CancellationToken ct)
    {
        var query = db.TermMappings.AsNoTracking();
        if (filter.Kind is { } kind) query = query.Where(m => m.Kind == kind);
        if (filter.NeedsCuration is { } flagged) query = query.Where(m => m.NeedsCuration == flagged);
        if (filter.Text is { } text) query = query.Where(m => m.NameKey.Contains(text));
        var total = await query.CountAsync(ct);
        var mappings = await query.OrderByDescending(m => m.NeedsCuration).ThenBy(m => m.NameKey).Skip(filter.Skip).Take(filter.Take).ToListAsync(ct);
        return (mappings, total);
    }

    public async Task<IReadOnlyDictionary<(Guid CollectionId, AssetState State), int>> AssetCountsAsync(CancellationToken ct) =>
        (await db.Assets.AsNoTracking().GroupBy(a => new { a.CollectionId, a.State }).Select(g => new { g.Key.CollectionId, g.Key.State, Count = g.Count() }).ToListAsync(ct))
        .ToDictionary(g => (g.CollectionId, g.State), g => g.Count);

    public void Add<T>(T entity) where T : class => db.Add(entity);

    public async Task SaveAsync(CancellationToken ct)
    {
        indexSync?.Capture();
        await db.SaveChangesAsync(ct);
        if (indexSync is not null) await indexSync.FlushAsync(ct);
    }

    public async Task<bool> TrySaveAsync(CancellationToken ct)
    {
        try
        {
            indexSync?.Capture();
            await db.SaveChangesAsync(ct);
            if (indexSync is not null) await indexSync.FlushAsync(ct);
            return true;
        }
        catch (DbUpdateException e) when (e is not DbUpdateConcurrencyException)
        {
            db.ChangeTracker.Clear();
            return false;
        }
    }

    /// <summary>An entity added in this unit of work and not saved yet (a collection or a keyword made earlier in the same request).</summary>
    private T? Staged<T>(Func<T, bool> match) where T : class =>
        db.ChangeTracker.Entries<T>().Where(e => e.State == EntityState.Added).Select(e => e.Entity).FirstOrDefault(match);
}
