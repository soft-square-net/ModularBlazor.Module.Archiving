using Microsoft.EntityFrameworkCore;
using soft.square.net.WebApi.Modules.Archiving.Core.ConnectorAggregate;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Connector;

namespace soft.square.net.WebApi.Modules.Archiving.Infrastructure.Data;

/// <summary><see cref="IConnectorStore"/> on the request's <see cref="ArchivingDbContext"/> (the publication's tenant database).</summary>
internal sealed class ConnectorStore(ArchivingDbContext db) : IConnectorStore
{
    public async Task<IReadOnlyList<DepositRule>> RulesAsync(CancellationToken ct) =>
        await db.DepositRules.OrderBy(r => r.Kind).ThenBy(r => r.UpdatedAt).ToListAsync(ct);

    public Task<DepositRule?> RuleAsync(Guid id, CancellationToken ct) => db.DepositRules.FirstOrDefaultAsync(r => r.Id == id, ct);

    public async Task<SentDeposit?> SentAsync(string fileId, int version, CancellationToken ct) =>
        db.ChangeTracker.Entries<SentDeposit>().Select(e => e.Entity).FirstOrDefault(d => d.SourceFileId == fileId && d.SourceVersion == version)
        ?? await db.SentDeposits.FirstOrDefaultAsync(d => d.SourceFileId == fileId && d.SourceVersion == version, ct);

    public Task<SentDeposit?> SentAsync(Guid id, CancellationToken ct) => db.SentDeposits.FirstOrDefaultAsync(d => d.Id == id, ct);

    public async Task<IReadOnlyList<SentDeposit>> SentOfFilesAsync(IReadOnlyCollection<string> fileIds, CancellationToken ct) =>
        await db.SentDeposits.AsNoTracking().Where(d => fileIds.Contains(d.SourceFileId)).OrderByDescending(d => d.SourceVersion).ToListAsync(ct);

    public async Task<(IReadOnlyList<SentDeposit> Deposits, int Total)> SentAsync(DepositFilter filter, CancellationToken ct)
    {
        var query = filter.State is { } state ? db.SentDeposits.Where(d => d.State == state) : db.SentDeposits;
        var total = await query.CountAsync(ct);
        var deposits = await query.OrderByDescending(d => d.CreatedAt).ThenByDescending(d => d.Id).Skip(filter.Skip).Take(filter.Take).ToListAsync(ct);
        return (deposits, total);
    }

    public async Task<IReadOnlyList<SentDeposit>> PendingAsync(int take, CancellationToken ct) =>
        await db.SentDeposits.Where(d => d.State == SentState.Pending).OrderBy(d => d.CreatedAt).Take(take).ToListAsync(ct);

    public async Task<IReadOnlyDictionary<SentState, int>> SentCountsAsync(CancellationToken ct) =>
        (await db.SentDeposits.AsNoTracking().GroupBy(d => d.State).Select(g => new { State = g.Key, Count = g.Count() }).ToListAsync(ct)).ToDictionary(g => g.State, g => g.Count);

    public async Task<IReadOnlyList<CentralCopy>> CopiesAsync(bool flaggedOnly, int take, CancellationToken ct) =>
        await (flaggedOnly ? db.Copies.Where(c => c.Flagged) : db.Copies).OrderByDescending(c => c.CreatedAt).Take(take).ToListAsync(ct);

    public Task<CentralCopy?> CopyAsync(Guid id, CancellationToken ct) => db.Copies.FirstOrDefaultAsync(c => c.Id == id, ct);

    public async Task<(IReadOnlyList<ConnectorLog> Entries, int Total)> LogAsync(int skip, int take, CancellationToken ct)
    {
        var total = await db.ConnectorLogs.CountAsync(ct);
        var entries = await db.ConnectorLogs.AsNoTracking().OrderByDescending(e => e.At).ThenByDescending(e => e.Id).Skip(skip).Take(take).ToListAsync(ct);
        return (entries, total);
    }

    public Task<BackfillJob?> BackfillAsync(Guid id, CancellationToken ct) => db.BackfillJobs.FirstOrDefaultAsync(j => j.Id == id, ct);

    public Task<BackfillJob?> ActiveBackfillAsync(CancellationToken ct) =>
        db.BackfillJobs.Where(j => j.State == BackfillState.Running || j.State == BackfillState.Paused).OrderByDescending(j => j.StartedAt).FirstOrDefaultAsync(ct);

    public async Task<IReadOnlyList<BackfillJob>> BackfillsAsync(int take, CancellationToken ct) =>
        await db.BackfillJobs.AsNoTracking().OrderByDescending(j => j.StartedAt).ThenByDescending(j => j.Id).Take(take).ToListAsync(ct);

    public void Add<T>(T entity) where T : class => db.Add(entity);

    public void Remove<T>(T entity) where T : class => db.Remove(entity);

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
            db.ChangeTracker.Clear();
            return false;
        }
    }
}
