namespace soft.square.net.WebApi.Modules.Archiving.Core.RetentionAggregate;

public static class NoticeKinds
{
    /// <summary>The publication withdrew (took down) a file it deposited.</summary>
    public const string Withdrawn = "withdrawn";
    /// <summary>The publication ended a withdrawal.</summary>
    public const string Reinstated = "reinstated";
    /// <summary>The rights of the file ended (an expired licence): the central copy is withdrawn.</summary>
    public const string RightsExpired = "rights-expired";

    public static bool IsKnown(string? kind) => kind is Withdrawn or Reinstated or RightsExpired;
}

public enum NoticeState { Pending, Sent, Failed }

/// <summary>
/// What a publication tells the central archive about a file it deposited: a withdrawal, its end, an expired licence. The publication's own
/// queue (one row per notice): sent when it happens, and again by the connector's sweep while the centre does not take it (no sign-in it
/// accepts, unreachable). A takedown must never be lost, so a notice stays <see cref="NoticeState.Pending"/> until the centre answers.
/// </summary>
public sealed class OwnerNotice : AggregateRoot<Guid>, ITenantOwned
{
    public const int KeyLength = 100;
    public const int ReasonLength = 500;

    private OwnerNotice() { } // EF Core

    /// <summary>The publication's tenant.</summary>
    public string TenantId { get; set; } = "";
    public string Kind { get; private set; } = "";
    public string SourceFileId { get; private set; } = "";
    /// <summary>The withdrawn version; null: every version of the file.</summary>
    public int? SourceVersion { get; private set; }
    public string Reason { get; private set; } = "";
    public NoticeState State { get; private set; }
    public int Attempts { get; private set; }
    public string? LastError { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? SentAt { get; private set; }
    /// <summary>How many central files the centre applied it to.</summary>
    public int Applied { get; private set; }

    public static OwnerNotice Queue(string kind, string sourceFileId, int? version, string reason, DateTimeOffset now)
    {
        if (!NoticeKinds.IsKnown(kind)) throw new DomainException("A notice is a withdrawal, its end, or an expired licence.");
        if (string.IsNullOrWhiteSpace(sourceFileId)) throw new DomainException("A notice names the file.");
        if (version is < 1) throw new DomainException("A version starts at 1.");
        return new OwnerNotice
        {
            Id = Guid.CreateVersion7(now),
            Kind = kind,
            SourceFileId = sourceFileId.Trim().Length <= KeyLength ? sourceFileId.Trim() : sourceFileId.Trim()[..KeyLength],
            SourceVersion = version,
            Reason = string.IsNullOrWhiteSpace(reason) ? kind : reason.Trim().Length <= ReasonLength ? reason.Trim() : reason.Trim()[..ReasonLength],
            State = NoticeState.Pending,
            CreatedAt = now
        };
    }

    public void Delivered(int applied, DateTimeOffset now)
    {
        State = NoticeState.Sent;
        Applied = applied;
        SentAt = now;
        LastError = null;
        Attempts++;
    }

    /// <summary>Not taken now (it stays pending: the sweep sends it again) or refused for good (failed).</summary>
    public void NotTaken(string reason, bool forGood)
    {
        Attempts++;
        LastError = reason.Length <= ReasonLength ? reason : reason[..ReasonLength];
        if (forGood) State = NoticeState.Failed;
    }

    /// <summary>A failed notice sent again by a person.</summary>
    public void Retry()
    {
        if (State == NoticeState.Failed) State = NoticeState.Pending;
    }
}
