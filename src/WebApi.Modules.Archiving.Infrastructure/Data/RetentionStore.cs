using Microsoft.EntityFrameworkCore;
using soft.square.net.WebApi.Modules.Archiving.Core.CentralAggregate;
using soft.square.net.WebApi.Modules.Archiving.Core.RetentionAggregate;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Retention;

namespace soft.square.net.WebApi.Modules.Archiving.Infrastructure.Data;

/// <summary><see cref="IRetentionStore"/> on the request's <see cref="ArchivingDbContext"/>: holds, policies, purge requests and withdrawals (archive tenant), notices (publication).</summary>
internal sealed class RetentionStore(ArchivingDbContext db) : IRetentionStore
{
    public async Task<IReadOnlyList<ArchiveAsset>> AssetsOfSourceFileAsync(Guid collectionId, string sourceFileId, int? version, CancellationToken ct) =>
        await db.Assets.Where(a => a.CollectionId == collectionId && a.SourceFileId == sourceFileId && (version == null || a.SourceVersion == version)).ToListAsync(ct);

    public async Task<IReadOnlyList<ArchiveAsset>> KeepableAssetsAsync(Guid collectionId, DateTimeOffset depositedBefore, int take, CancellationToken ct)
    {
        // DateTimeOffset cannot be compared in SQL on SQLite (the tests); the candidates are read and cut here.
        var candidates = await db.Assets.Where(a => a.CollectionId == collectionId && (a.State == AssetState.Stored || a.State == AssetState.Withdrawn)).ToListAsync(ct);
        return [.. candidates.Where(a => a.DepositedAt <= depositedBefore).OrderBy(a => a.DepositedAt).Take(take)];
    }

    public async Task<IReadOnlyList<AssetWithdrawal>> ActiveWithdrawalsAsync(IReadOnlyCollection<Guid> assetIds, CancellationToken ct) =>
        await db.Set<AssetWithdrawal>().Where(w => assetIds.Contains(w.AssetId) && w.EndedAt == null).ToListAsync(ct);

    public Task<LegalHold?> HoldAsync(Guid id, CancellationToken ct) => db.Set<LegalHold>().FirstOrDefaultAsync(h => h.Id == id, ct);

    public async Task<IReadOnlyList<LegalHold>> HoldsAsync(Guid? assetId, bool activeOnly, int take, CancellationToken ct)
    {
        var query = db.Set<LegalHold>().AsNoTracking().AsQueryable();
        if (assetId is { } asset) query = query.Where(h => h.AssetId == asset);
        if (activeOnly) query = query.Where(h => h.ReleasedAt == null);
        return (await query.ToListAsync(ct)).OrderByDescending(h => h.PlacedAt).Take(take).ToList();
    }

    public async Task<IReadOnlyList<LegalHold>> ActiveHoldsOfAsync(Guid assetId, CancellationToken ct) =>
        await db.Set<LegalHold>().Where(h => h.AssetId == assetId && h.ReleasedAt == null).ToListAsync(ct);

    public Task<RetentionPolicy?> PolicyOfAsync(Guid collectionId, CancellationToken ct) =>
        db.Set<RetentionPolicy>().FirstOrDefaultAsync(p => p.CollectionId == collectionId, ct);

    public async Task<IReadOnlyList<RetentionPolicy>> PoliciesAsync(CancellationToken ct) => await db.Set<RetentionPolicy>().ToListAsync(ct);

    public Task<PurgeRequest?> PurgeAsync(Guid id, CancellationToken ct) => db.Set<PurgeRequest>().FirstOrDefaultAsync(r => r.Id == id, ct);

    public async Task<PurgeRequest?> OpenPurgeOfAsync(Guid assetId, CancellationToken ct) =>
        db.ChangeTracker.Entries<PurgeRequest>().Select(e => e.Entity).FirstOrDefault(r => r.AssetId == assetId && r.IsOpen)
        ?? await db.Set<PurgeRequest>().FirstOrDefaultAsync(r => r.AssetId == assetId && (r.State == PurgeState.Requested || r.State == PurgeState.Approved), ct);

    public async Task<(IReadOnlyList<PurgeRequest> Requests, int Total)> PurgesAsync(PurgeFilter filter, CancellationToken ct)
    {
        var query = db.Set<PurgeRequest>().AsNoTracking().AsQueryable();
        if (filter.State is { } state) query = query.Where(r => r.State == state);
        if (filter.OwnerTenantId is { } owner) query = query.Where(r => r.OwnerTenantId == owner);
        if (filter.AssetId is { } asset) query = query.Where(r => r.AssetId == asset);
        var all = await query.ToListAsync(ct);
        var page = all.OrderByDescending(r => r.IsOpen).ThenByDescending(r => r.RequestedAt).Skip(filter.Skip).Take(filter.Take).ToList();
        return (page, all.Count);
    }

    public async Task<IReadOnlyList<PurgeRequest>> ApprovedPurgesAsync(int take, CancellationToken ct) =>
        (await db.Set<PurgeRequest>().Where(r => r.State == PurgeState.Approved).ToListAsync(ct)).OrderBy(r => r.RequestedAt).Take(take).ToList();

    public async Task<IReadOnlyList<OwnerNotice>> PendingNoticesAsync(int take, CancellationToken ct) =>
        (await db.Set<OwnerNotice>().Where(n => n.State == NoticeState.Pending).ToListAsync(ct)).OrderBy(n => n.CreatedAt).Take(take).ToList();

    public async Task<(IReadOnlyList<OwnerNotice> Notices, int Total)> NoticesAsync(int skip, int take, CancellationToken ct)
    {
        var all = await db.Set<OwnerNotice>().ToListAsync(ct);
        return (all.OrderByDescending(n => n.CreatedAt).Skip(skip).Take(take).ToList(), all.Count);
    }

    public Task<OwnerNotice?> NoticeAsync(Guid id, CancellationToken ct) => db.Set<OwnerNotice>().FirstOrDefaultAsync(n => n.Id == id, ct);

    public void Add<T>(T entity) where T : class => db.Add(entity);

    public Task SaveAsync(CancellationToken ct) => db.SaveChangesAsync(ct);
}
