namespace soft.square.net.WebApi.Modules.Archiving.Core.ConnectorAggregate;

public enum SentState
{
    /// <summary>Queued by a rule or a person; not accepted by the central archive yet (it may be waiting for a sign-in, or was refused and will be tried again).</summary>
    Pending,
    /// <summary>The central archive accepted it and is importing the bytes.</summary>
    Sent,
    /// <summary>The central archive has the file version (its asset is Stored).</summary>
    Stored,
    /// <summary>Refused for good (no agreement, over the quota, not a file): needs a person.</summary>
    Refused
}

/// <summary>
/// One file version this publication gives (or tried to give) to the central archive: the publication's own record of its
/// deposits, which is also the queue for the ones that could not be sent yet, and what the Explorer's "archived centrally"
/// badge reads. One row per (file, version): a deposit of the same version again finds this row and sends nothing twice.
/// </summary>
public sealed class SentDeposit : AggregateRoot<Guid>, ITenantOwned
{
    public const int KeyLength = 100;
    public const int NameLength = 300;
    public const int ReasonLength = 1000;
    public const int PersonLength = 128;
    public const int HashLength = 64;

    private SentDeposit() { } // EF Core

    public string TenantId { get; set; } = "";
    public string SourceFileId { get; private set; } = "";
    public int SourceVersion { get; private set; }
    public string FileName { get; private set; } = "";
    /// <summary>The rule that queued it (<see cref="DepositRules"/>).</summary>
    public string Rule { get; private set; } = DepositRules.Manual;
    public int? PostId { get; private set; }
    public SentState State { get; private set; }
    /// <summary>The central archive's asset, once it answered.</summary>
    public Guid? AssetId { get; private set; }
    public Guid? CollectionId { get; private set; }
    public string? Sha256 { get; private set; }
    public long Size { get; private set; }
    public int Attempts { get; private set; }
    /// <summary>Why the last attempt did not finish (a person reads it on the Deposits page).</summary>
    public string? LastError { get; private set; }
    public string RequestedBy { get; private set; } = "";
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    public static SentDeposit Queue(string fileId, int version, string fileName, string rule, int? postId, string requestedBy, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(fileId)) throw new DomainException("A deposit needs a file.");
        if (version < 1) throw new DomainException("A deposit needs a version of the file (1 or more).");
        return new SentDeposit
        {
            Id = Guid.CreateVersion7(now),
            SourceFileId = Clip(fileId, KeyLength)!,
            SourceVersion = version,
            FileName = Clip(fileName, NameLength) ?? fileId,
            Rule = DepositRules.IsRule(rule) || rule == DepositRules.Backfill ? rule : DepositRules.Manual,
            PostId = postId,
            State = SentState.Pending,
            RequestedBy = Clip(requestedBy, PersonLength) ?? "system",
            CreatedAt = now,
            UpdatedAt = now
        };
    }

    /// <summary>A try was made and it did not finish: kept to be tried again, with the reason.</summary>
    public void Waiting(string reason, DateTimeOffset now)
    {
        Attempts++;
        State = SentState.Pending;
        LastError = Clip(reason, ReasonLength);
        UpdatedAt = now;
    }

    public void Refuse(string reason, DateTimeOffset now)
    {
        Attempts++;
        State = SentState.Refused;
        LastError = Clip(reason, ReasonLength);
        UpdatedAt = now;
    }

    public void Accepted(Guid assetId, Guid collectionId, bool stored, string sha256, long size, string fileName, DateTimeOffset now)
    {
        Attempts++;
        AssetId = assetId;
        CollectionId = collectionId;
        Sha256 = Clip(sha256, HashLength);
        Size = size;
        FileName = Clip(fileName, NameLength) ?? FileName;
        State = stored ? SentState.Stored : SentState.Sent;
        LastError = null;
        UpdatedAt = now;
    }

    /// <summary>The central archive's import finished (or the asset is known to be stored).</summary>
    public void MarkStored(DateTimeOffset now)
    {
        if (State == SentState.Stored) return;
        State = SentState.Stored;
        LastError = null;
        UpdatedAt = now;
    }

    /// <summary>A refused or waiting deposit is queued again (a person asked to try once more).</summary>
    public void Requeue(DateTimeOffset now)
    {
        if (State == SentState.Stored || State == SentState.Sent) return;
        State = SentState.Pending;
        UpdatedAt = now;
    }

    private static string? Clip(string? value, int length)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var text = value.Trim();
        return text.Length <= length ? text : text[..length];
    }
}
