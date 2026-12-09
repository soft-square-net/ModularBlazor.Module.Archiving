using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Modules.Archiving.Core.ConnectorAggregate;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Records;

namespace soft.square.net.WebApi.Modules.Archiving.UseCases.Connector;

/// <summary>A backfill as the Deposits page shows it.</summary>
public sealed record BackfillDto(Guid Id, string State, int CursorPostId, bool IncludeFolders, bool FoldersDone, int Posts, int Files, int Queued, int Sent, int Waiting,
    int Refused, int Skipped, string? LastError, string StartedBy, DateTimeOffset StartedAt, DateTimeOffset UpdatedAt, DateTimeOffset? FinishedAt)
{
    public static BackfillDto From(BackfillJob j) => new(j.Id, j.State.ToString(), j.CursorPostId, j.IncludeFolders, j.FoldersDone, j.Posts, j.Files, j.Queued, j.Sent, j.Waiting,
        j.Refused, j.Skipped, j.LastError, j.StartedBy, j.StartedAt, j.UpdatedAt, j.FinishedAt);

    /// <summary>The code of <see cref="LastError"/> when the module knows it (<see cref="MessageCodes"/>): the screens translate it.</summary>
    public string? LastErrorCode => MessageCodes.Of(LastError)?.Code;

    /// <summary>What goes into the translated text.</summary>
    public IReadOnlyList<string>? LastErrorArgs => MessageCodes.Of(LastError)?.Args;

    /// <summary>The answer when this publication never started a backfill.</summary>
    public static BackfillDto None { get; } = new(Guid.Empty, "None", 0, false, true, 0, 0, 0, 0, 0, 0, 0, null, "", default, default, null);
}

/// <summary>Starts a backfill (a few settings only: the work is the publication's own archive).</summary>
public sealed record StartBackfillRequest(bool IncludeFolders = false);

/// <summary>
/// One step of the move of a publication's existing archive to the central archive. A step looks at the next
/// <c>Archiving:BackfillPostsPerStep</c> live posts after the job's cursor (at most <c>BackfillFilesPerStep</c> files), queues each file
/// version the post pins under the publication's own on-publish filters, and sends it. Nothing is deposited twice: a version already
/// queued is found in the deposit queue (one row per file version), and the centre treats a repeat as the asset it has. The cursor and the
/// queue are saved together at the end of a step, so a crash repeats at most one step, harmlessly. After the posts, the enabled folder rules
/// are walked once when the job asked for it.
/// </summary>
public sealed class BackfillRunner(IConnectorStore store, IArchiveStore archive, IOwnStorage storage, DepositService deposits, RuleDeposits rules, ConnectorGuard guard,
    IOptions<ArchivingOptions> options, ILogger<BackfillRunner> log)
{
    /// <summary>Runs one step of <paramref name="job"/> (a running job). Saves.</summary>
    public async Task StepAsync(BackfillJob job, CentralAuth auth, CancellationToken ct)
    {
        var now = guard.Now;
        var settings = options.Value;
        var postsPerStep = Math.Clamp(settings.BackfillPostsPerStep, 1, 500);
        var filesPerStep = Math.Clamp(settings.BackfillFilesPerStep, 1, 1000);
        var tally = new Tally();

        var records = await archive.LiveRecordsAfterAsync(job.CursorPostId, postsPerStep, ct);
        if (records.Count == 0)
        {
            if (!job.FoldersDone)
            {
                await WalkFoldersAsync(tally, auth, filesPerStep, ct);
                job.FoldersWalked(tally.Files, tally.Queued, tally.Sent, tally.Waiting, tally.Refused, tally.Skipped, now);
            }
            else
            {
                job.Complete(now);
                store.Add(ConnectorLog.Record(ConnectorKinds.BackfillFinished, null, null, null,
                    $"{job.Posts} post(s), {job.Files} file version(s): {job.Sent + job.Skipped} with the centre, {job.Waiting} waiting, {job.Refused} refused.", now));
            }
            await store.SaveAsync(ct);
            return;
        }

        var rule = (await ListRulesHandler.EffectiveAsync(store, ct)).FirstOrDefault(r => r.Kind == DepositRules.OnPublish) ?? RuleDto.Default;
        var cursor = job.CursorPostId;
        var posts = 0;
        foreach (var record in records)
        {
            if (tally.Files >= filesPerStep) break; // the rest is the next step's
            if (!rule.Enabled || (rule.PostKinds.Count > 0 && !rule.PostKinds.Contains(record.PostKind, StringComparer.OrdinalIgnoreCase)))
            {
                cursor = record.PostId; posts++;
                continue;
            }
            var pinned = await storage.PinnedByPostAsync(record.PostId, ct);
            if (pinned is null)
            {
                // Storage cannot say now: stop here without moving past this post, the next step tries it again.
                job.Fail("Storage did not say which files post " + record.PostId + " pins; the backfill waits at that post.", now);
                log.LogWarning("Archiving backfill: Storage could not be read for post {PostId}.", record.PostId);
                break;
            }
            foreach (var file in pinned.GroupBy(p => (p.FileId, p.Version)).Select(g => g.Key))
                await DepositAsync(file.FileId, file.Version, rule, DepositRules.Backfill, record.PostId, tally, auth, ct);
            cursor = record.PostId; posts++;
        }
        if (posts > 0 || tally.Files > 0) job.Advance(cursor, posts, tally.Files, tally.Queued, tally.Sent, tally.Waiting, tally.Refused, tally.Skipped, now);
        await store.SaveAsync(ct);
    }

    private async Task WalkFoldersAsync(Tally tally, CentralAuth auth, int limit, CancellationToken ct)
    {
        var folderRules = (await store.RulesAsync(ct)).Where(r => r.Kind == DepositRules.Folder && r.Enabled && r.FolderId is not null).ToList();
        foreach (var rule in folderRules)
        {
            var inside = await storage.FilesInAsync(rule.FolderId!.Value, Math.Max(limit, options.Value.MaxFolderFiles), auth, ct);
            if (!inside.IsSuccess) continue;
            foreach (var file in inside.Value.Where(f => !f.IsFolder))
                await DepositAsync(file.Id, file.CurrentVersion, RuleDto.From(rule), DepositRules.Backfill, null, tally, auth, ct, file);
        }
    }

    /// <summary>Queues one file version (when the rule's filters let it through) and sends it; counts what happened.</summary>
    private async Task DepositAsync(Guid fileId, int? version, RuleDto rule, string kind, int? postId, Tally tally, CentralAuth auth, CancellationToken ct, OwnFile? known = null)
    {
        OwnFile item;
        if (known is not null) item = known;
        else
        {
            var read = await storage.ItemAsync(fileId, auth, ct);
            if (!read.IsSuccess || read.Value.IsFolder) { tally.Skipped++; return; }
            item = read.Value;
        }
        var v = version ?? item.CurrentVersion;
        tally.Files++;
        if (!await rules.AllowedAsync(rule, item, ct)) { tally.Skipped++; return; }

        var (deposit, isNew) = await deposits.QueueAsync(fileId, v, item.Name, kind, postId, "backfill", ct);
        if (deposit.State is SentState.Sent or SentState.Stored) { tally.Skipped++; return; } // the centre has it already
        if (deposit.State == SentState.Refused) { tally.Skipped++; return; }               // a person decides about those
        if (isNew) tally.Queued++;

        if (tally.CentreBusy) { tally.Waiting++; return; }
        if (auth == CentralAuth.Service && !guard.ServiceClientConfigured) { tally.Waiting++; return; }
        await deposits.SendAsync(deposit, auth, DepositOverrides.None, ct);
        switch (deposit.State)
        {
            case SentState.Sent or SentState.Stored: tally.Sent++; break;
            case SentState.Refused: tally.Refused++; break;
            default: tally.Waiting++; tally.CentreBusy = true; break; // do not ask the centre again for each file
        }
    }

    private sealed class Tally
    {
        public int Files, Queued, Sent, Waiting, Refused, Skipped;
        public bool CentreBusy;
    }

    /// <summary>Runs steps of the running job until it ends, the step budget is used, or the job is stopped (the background sweep and the page's "Run").</summary>
    public async Task<BackfillJob?> RunAsync(CentralAuth auth, int maxSteps, CancellationToken ct)
    {
        var job = await store.ActiveBackfillAsync(ct);
        for (var i = 0; i < maxSteps && job is { State: BackfillState.Running }; i++)
        {
            var cursor = job.CursorPostId;
            await StepAsync(job, auth, ct);
            if (job.State != BackfillState.Running || (job.CursorPostId == cursor && job.LastError is not null)) break; // blocked: do not spin
        }
        return job;
    }
}

/// <summary>The current backfill (running or paused), else the latest finished one; state <c>None</c> when there never was one (<c>archiving.collection.manage</c> or <c>.deposit</c>).</summary>
public sealed record GetBackfillQuery : IQuery<Result<BackfillDto>>;

public sealed class GetBackfillHandler(IConnectorStore store, ConnectorGuard guard, ConnectorCaller caller) : IQueryHandler<GetBackfillQuery, Result<BackfillDto>>
{
    public async ValueTask<Result<BackfillDto>> Handle(GetBackfillQuery query, CancellationToken ct)
    {
        if (guard.NotConnector() is { } notConnector) return notConnector.As<BackfillDto>();
        if (!await caller.HoldsAnyAsync(ct, ArchivingPermissions.CollectionManage, ArchivingPermissions.Deposit)) return Result<BackfillDto>.Forbidden(ConnectorMessages.Denied);
        var job = await store.ActiveBackfillAsync(ct) ?? (await store.BackfillsAsync(1, ct)).FirstOrDefault();
        return job is null ? BackfillDto.None : BackfillDto.From(job);
    }
}

/// <summary>Starts moving the publication's existing archive to the central archive (<c>archiving.collection.manage</c>); one backfill at a time.</summary>
public sealed record StartBackfillCommand(StartBackfillRequest Request) : ICommand<Result<BackfillDto>>;

public sealed class StartBackfillHandler(IConnectorStore store, ConnectorGuard guard, ConnectorCaller caller) : ICommandHandler<StartBackfillCommand, Result<BackfillDto>>
{
    public async ValueTask<Result<BackfillDto>> Handle(StartBackfillCommand command, CancellationToken ct)
    {
        if (guard.Unusable() is { } unusable) return unusable.As<BackfillDto>();
        if (!await caller.HoldsAsync(ArchivingPermissions.CollectionManage, ct)) return Result<BackfillDto>.Forbidden(ConnectorMessages.Denied);
        if (await store.ActiveBackfillAsync(ct) is not null) return Result<BackfillDto>.Conflict("A backfill is running or paused already; finish or cancel it first.");
        var job = BackfillJob.Start(command.Request.IncludeFolders, caller.UserId ?? "unknown", guard.Now);
        store.Add(job);
        store.Add(ConnectorLog.Record(ConnectorKinds.BackfillStarted, caller.UserId, caller.ActingUserId, null, command.Request.IncludeFolders ? "with the folder rules" : null, guard.Now));
        await store.SaveAsync(ct);
        return BackfillDto.From(job);
    }
}

/// <summary>Does steps of the running backfill now, with the caller's own sign-in (the page's "Run" repeats this until the job ends); at most <see cref="Steps"/> (default 1).</summary>
public sealed record RunBackfillCommand(int Steps = 1) : ICommand<Result<BackfillDto>>;

public sealed class RunBackfillHandler(IConnectorStore store, BackfillRunner runner, ConnectorGuard guard, ConnectorCaller caller) : ICommandHandler<RunBackfillCommand, Result<BackfillDto>>
{
    public async ValueTask<Result<BackfillDto>> Handle(RunBackfillCommand command, CancellationToken ct)
    {
        if (guard.Unusable() is { } unusable) return unusable.As<BackfillDto>();
        if (!await caller.HoldsAsync(ArchivingPermissions.CollectionManage, ct)) return Result<BackfillDto>.Forbidden(ConnectorMessages.Denied);
        var job = await store.ActiveBackfillAsync(ct);
        if (job is null) return Result<BackfillDto>.NotFound("There is no backfill to run: start one first.");
        if (job.State != BackfillState.Running) return Result<BackfillDto>.Conflict("The backfill is paused: resume it first.");
        job = await runner.RunAsync(CentralAuth.Caller, Math.Clamp(command.Steps, 1, 20), ct) ?? job;
        return BackfillDto.From(job);
    }
}

public enum BackfillControl { Pause, Resume, Cancel }

/// <summary>Pauses, resumes or cancels the active backfill (<c>archiving.collection.manage</c>).</summary>
public sealed record ControlBackfillCommand(BackfillControl Action) : ICommand<Result<BackfillDto>>;

public sealed class ControlBackfillHandler(IConnectorStore store, ConnectorGuard guard, ConnectorCaller caller) : ICommandHandler<ControlBackfillCommand, Result<BackfillDto>>
{
    public async ValueTask<Result<BackfillDto>> Handle(ControlBackfillCommand command, CancellationToken ct)
    {
        if (guard.NotConnector() is { } notConnector) return notConnector.As<BackfillDto>();
        if (!await caller.HoldsAsync(ArchivingPermissions.CollectionManage, ct)) return Result<BackfillDto>.Forbidden(ConnectorMessages.Denied);
        var job = await store.ActiveBackfillAsync(ct);
        if (job is null) return Result<BackfillDto>.NotFound("There is no backfill running or paused.");
        try
        {
            switch (command.Action)
            {
                case BackfillControl.Pause: job.Pause(guard.Now); break;
                case BackfillControl.Resume: job.Resume(guard.Now); break;
                default: job.Cancel(guard.Now); break;
            }
        }
        catch (DomainException e) { return Result<BackfillDto>.Conflict(e.Message); }
        await store.SaveAsync(ct);
        return BackfillDto.From(job);
    }
}
