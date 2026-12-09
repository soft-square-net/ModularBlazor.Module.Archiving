using Microsoft.EntityFrameworkCore;
using soft.square.net.WebApi.Modules.Archiving.Core.RecordAggregate;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Records;

namespace soft.square.net.WebApi.Modules.Archiving.Infrastructure.Data;

/// <summary><see cref="IArchiveStore"/> on the request's (or the event's) <see cref="ArchivingDbContext"/>.</summary>
internal sealed class ArchiveStore(ArchivingDbContext db) : IArchiveStore
{
    public Task<ArchiveRecord?> RecordByPostAsync(int postId, CancellationToken ct) =>
        Local<ArchiveRecord>(r => r.PostId == postId) is { } staged ? Task.FromResult<ArchiveRecord?>(staged)
            : db.Records.FirstOrDefaultAsync(r => r.PostId == postId, ct);

    public Task<ArchiveRecord?> RecordAsync(Guid id, CancellationToken ct) => db.Records.FirstOrDefaultAsync(r => r.Id == id, ct);

    public async Task<IReadOnlyList<ArchiveRecord>> LiveRecordsAfterAsync(int afterPostId, int take, CancellationToken ct) =>
        await db.Records.AsNoTracking().Where(r => r.State == RecordState.Live && r.PostId > afterPostId).OrderBy(r => r.PostId).Take(take).ToListAsync(ct);

    public async Task<(IReadOnlyList<ArchiveRecord> Records, int Total)> SearchAsync(RecordFilter filter, CancellationToken ct)
    {
        var query = db.Records.AsNoTracking();
        if (filter.Text is { } text)
            foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(8))
                query = query.Where(r => r.SearchKey.Contains(word));
        if (filter.State is { } state) query = query.Where(r => r.State == state);
        if (filter.PublishedFrom is { } from) query = query.Where(r => r.LastPublishedAt >= from);
        if (filter.PublishedTo is { } to) query = query.Where(r => r.FirstPublishedAt <= to);
        if (filter.Category is { } category) query = query.Where(r => r.Categories.Contains(category));
        var total = await query.CountAsync(ct);
        var records = await query.OrderByDescending(r => r.ChangedAt).Skip(filter.Skip).Take(filter.Take).ToListAsync(ct);
        return (records, total);
    }

    public async Task<IReadOnlyList<ArchiveSnapshot>> SnapshotsAsync(Guid recordId, CancellationToken ct) =>
        await db.Snapshots.AsNoTracking().Where(s => s.RecordId == recordId).OrderByDescending(s => s.Number).ToListAsync(ct);

    public Task<ArchiveSnapshot?> SnapshotAsync(Guid recordId, int number, CancellationToken ct) =>
        db.Snapshots.FirstOrDefaultAsync(s => s.RecordId == recordId && s.Number == number, ct);

    public void Add<T>(T entity) where T : class => db.Add(entity);

    public Task SaveAsync(CancellationToken ct) => db.SaveChangesAsync(ct);

    /// <summary>An entity added in this unit of work and not saved yet (two events of one post in one delivery batch).</summary>
    private T? Local<T>(Func<T, bool> match) where T : class =>
        db.ChangeTracker.Entries<T>().Where(e => e.State == EntityState.Added).Select(e => e.Entity).FirstOrDefault(match);
}
