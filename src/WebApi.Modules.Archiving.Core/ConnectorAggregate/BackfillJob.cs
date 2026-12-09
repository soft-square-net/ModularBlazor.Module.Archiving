namespace soft.square.net.WebApi.Modules.Archiving.Core.ConnectorAggregate;

public enum BackfillState
{
    /// <summary>Walking the publication's archive records; each step moves the cursor on.</summary>
    Running,
    /// <summary>Stopped by a person; resumes from the cursor.</summary>
    Paused,
    /// <summary>Every record up to the end has been looked at.</summary>
    Completed,
    /// <summary>Stopped for good by a person.</summary>
    Cancelled
}

/// <summary>
/// The move of a publication's existing archive into the central archive (phase A11): the job walks the archive records
/// of live posts in post-id order, queues the file versions each post pins (the deposit rule "backfill") and sends them.
/// The job holds only a <see cref="CursorPostId"/> and counters, so it is resumable after a crash or a pause, and idempotent:
/// the work itself is the publication's deposit queue, one row per file version, which the centre also treats as a repeat.
/// One job is active at a time per publication.
/// </summary>
public sealed class BackfillJob : AggregateRoot<Guid>, ITenantOwned
{
    public const int PersonLength = 128;
    public const int ReasonLength = 1000;

    private BackfillJob() { } // EF Core

    public string TenantId { get; set; } = "";
    public BackfillState State { get; private set; }
    /// <summary>The highest post id looked at; the next step starts after it.</summary>
    public int CursorPostId { get; private set; }
    /// <summary>Also deposit the files under the publication's enabled folder rules.</summary>
    public bool IncludeFolders { get; private set; }
    /// <summary>Folder rules are walked once, after the posts: true when that was done.</summary>
    public bool FoldersDone { get; private set; }
    public int Posts { get; private set; }
    public int Files { get; private set; }
    public int Queued { get; private set; }
    public int Sent { get; private set; }
    public int Waiting { get; private set; }
    public int Refused { get; private set; }
    public int Skipped { get; private set; }
    public string? LastError { get; private set; }
    public string StartedBy { get; private set; } = "";
    public DateTimeOffset StartedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public DateTimeOffset? FinishedAt { get; private set; }

    public static BackfillJob Start(bool includeFolders, string startedBy, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(now),
        State = BackfillState.Running,
        IncludeFolders = includeFolders,
        FoldersDone = !includeFolders,
        StartedBy = Clip(startedBy, PersonLength) ?? "system",
        StartedAt = now,
        UpdatedAt = now
    };

    public bool IsActive => State is BackfillState.Running or BackfillState.Paused;

    /// <summary>A step's result: the cursor moved, and what was done with the files seen.</summary>
    public void Advance(int cursorPostId, int posts, int files, int queued, int sent, int waiting, int refused, int skipped, DateTimeOffset now)
    {
        if (State != BackfillState.Running) throw new DomainException("The backfill is not running.");
        CursorPostId = Math.Max(CursorPostId, cursorPostId);
        Posts += posts; Files += files; Queued += queued; Sent += sent; Waiting += waiting; Refused += refused; Skipped += skipped;
        UpdatedAt = now;
    }

    public void FoldersWalked(int files, int queued, int sent, int waiting, int refused, int skipped, DateTimeOffset now)
    {
        Files += files; Queued += queued; Sent += sent; Waiting += waiting; Refused += refused; Skipped += skipped;
        FoldersDone = true;
        UpdatedAt = now;
    }

    public void Complete(DateTimeOffset now)
    {
        State = BackfillState.Completed;
        FinishedAt = now; UpdatedAt = now; LastError = null;
    }

    public void Fail(string reason, DateTimeOffset now)
    {
        LastError = Clip(reason, ReasonLength);
        UpdatedAt = now;
    }

    public void Pause(DateTimeOffset now)
    {
        if (State != BackfillState.Running) throw new DomainException("Only a running backfill can be paused.");
        State = BackfillState.Paused; UpdatedAt = now;
    }

    public void Resume(DateTimeOffset now)
    {
        if (State != BackfillState.Paused) throw new DomainException("Only a paused backfill can be resumed.");
        State = BackfillState.Running; UpdatedAt = now;
    }

    public void Cancel(DateTimeOffset now)
    {
        if (!IsActive) throw new DomainException("The backfill is finished already.");
        State = BackfillState.Cancelled; FinishedAt = now; UpdatedAt = now;
    }

    private static string? Clip(string? value, int length) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim() is { } t && t.Length > length ? t[..length] : value.Trim();
}
