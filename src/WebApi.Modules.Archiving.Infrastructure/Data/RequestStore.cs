using Microsoft.EntityFrameworkCore;
using soft.square.net.WebApi.Modules.Archiving.Core.RequestAggregate;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Requests;

namespace soft.square.net.WebApi.Modules.Archiving.Infrastructure.Data;

/// <summary><see cref="IRequestStore"/> on the request's <see cref="ArchivingDbContext"/> (the archive tenant's database).</summary>
internal sealed class RequestStore(ArchivingDbContext db) : IRequestStore
{
    public Task<AccessRequest?> RequestAsync(Guid id, CancellationToken ct) => db.AccessRequests.FirstOrDefaultAsync(r => r.Id == id, ct);

    public Task<AccessRequest?> PendingAsync(Guid assetId, string requesterTenant, CancellationToken ct) =>
        db.AccessRequests.FirstOrDefaultAsync(r => r.AssetId == assetId && r.RequesterTenantId == requesterTenant && r.State == RequestState.Pending, ct);

    public async Task<AccessRequest?> ActiveGrantAsync(Guid assetId, string requesterTenant, DateTimeOffset now, CancellationToken ct)
    {
        // The few approved requests of one publication for one file, newest first; the time test is the aggregate's (no date arithmetic in SQL).
        var approved = await db.AccessRequests.AsNoTracking()
            .Where(r => r.AssetId == assetId && r.RequesterTenantId == requesterTenant && r.State == RequestState.Approved)
            .OrderByDescending(r => r.CreatedAt).Take(20).ToListAsync(ct);
        return approved.FirstOrDefault(r => r.IsActive(now));
    }

    public async Task<(IReadOnlyList<AccessRequest> Requests, int Total)> ListAsync(RequestFilter filter, CancellationToken ct)
    {
        var query = db.AccessRequests.AsNoTracking();
        if (filter.State is { } state) query = query.Where(r => r.State == state);
        if (filter.AssetId is { } asset) query = query.Where(r => r.AssetId == asset);
        if (filter.RequesterTenant is { } requester) query = query.Where(r => r.RequesterTenantId == requester);
        if (filter.OwnerTenant is { } owner) query = query.Where(r => r.OwnerTenantId == owner);
        if (filter.AwaitingCentral)
            query = query.Where(r => r.State == RequestState.Pending && r.OwnerStep == StepState.Approved && r.CentralStep == StepState.Pending);
        var total = await query.CountAsync(ct);
        var found = await query.OrderByDescending(r => r.CreatedAt).ThenByDescending(r => r.Id).Skip(filter.Skip).Take(filter.Take).ToListAsync(ct);
        return (found, total);
    }

    public Task<RequestOccurrence?> OccurrenceAsync(string id, CancellationToken ct) => db.RequestOccurrences.FirstOrDefaultAsync(o => o.Id == id, ct);

    public Task<RequestCommand?> AppliedAsync(string commandId, CancellationToken ct) => db.RequestCommands.AsNoTracking().FirstOrDefaultAsync(c => c.CommandId == commandId, ct);

    public void Add<T>(T entity) where T : class => db.Add(entity);

    public Task SaveAsync(CancellationToken ct) => db.SaveChangesAsync(ct);

    public async Task<bool> TrySaveAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateException)
        {
            // A unique key taken, or a row changed (the request's version, an occurrence's run): the changes are dropped and the caller looks again.
            db.ChangeTracker.Clear();
            return false;
        }
    }
}

/// <summary><see cref="IRequestNotices"/> on the publication's own database.</summary>
internal sealed class RequestNoticeStore(ArchivingDbContext db) : IRequestNotices
{
    public async Task<IReadOnlyList<RequestNotice>> ForAsync(IReadOnlyCollection<Guid> requestIds, CancellationToken ct) =>
        await db.RequestNotices.Where(n => requestIds.Contains(n.Id)).ToListAsync(ct);

    public void Add(RequestNotice notice) => db.RequestNotices.Add(notice);

    public Task SaveAsync(CancellationToken ct) => db.SaveChangesAsync(ct);
}
