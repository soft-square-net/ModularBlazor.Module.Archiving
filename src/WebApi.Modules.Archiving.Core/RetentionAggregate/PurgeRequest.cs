namespace soft.square.net.WebApi.Modules.Archiving.Core.RetentionAggregate;

public enum PurgeState
{
    /// <summary>Asked for; waiting for the approvals it needs.</summary>
    Requested,
    /// <summary>Every approval is in; the bytes are to be deleted for good (or the deletion failed and will be tried again).</summary>
    Approved,
    /// <summary>The file was purged: its bytes are gone, its provenance and log stay.</summary>
    Executed,
    Rejected,
    Cancelled
}

/// <summary>
/// The two-step purge of a central file (D11a): a request (by the central unit, or raised by a retention policy), then approvals. It needs the
/// owner's approval (the depositing publication's collection manager) <em>and</em> the central unit's (<c>archiving.purge</c> together with
/// <c>archiving.central.manage</c>), and, where the deployment asks for one, the approval of a workflow (Elsa). Rejected by anyone of them it
/// ends. A legal hold, or a hold in Storage, keeps the file whatever was approved: the purge waits (<see cref="Failure"/>).
/// </summary>
public sealed class PurgeRequest : AggregateRoot<Guid>, ITenantOwned
{
    public const int ReasonLength = 500;
    public const int PersonLength = 128;
    public const string ByRetention = "retention";
    public const string ByPerson = "manual";

    private PurgeRequest() { } // EF Core

    public string TenantId { get; set; } = "";
    public Guid AssetId { get; private set; }
    public Guid CollectionId { get; private set; }
    /// <summary>The depositing publication: the owner whose approval is needed.</summary>
    public string OwnerTenantId { get; private set; } = "";
    public string FileName { get; private set; } = "";
    public long Size { get; private set; }
    public string Source { get; private set; } = ByPerson;
    public string Reason { get; private set; } = "";
    public PurgeState State { get; private set; }
    public bool NeedsWorkflow { get; private set; }
    public string RequestedBy { get; private set; } = "";
    public DateTimeOffset RequestedAt { get; private set; }
    public string? OwnerApprovedBy { get; private set; }
    public DateTimeOffset? OwnerApprovedAt { get; private set; }
    public string? CentralApprovedBy { get; private set; }
    public DateTimeOffset? CentralApprovedAt { get; private set; }
    public DateTimeOffset? WorkflowApprovedAt { get; private set; }
    public string? RejectedBy { get; private set; }
    public string? RejectedReason { get; private set; }
    public DateTimeOffset? DecidedAt { get; private set; }
    public DateTimeOffset? ExecutedAt { get; private set; }
    /// <summary>Why the last try to purge did not finish (a hold, Storage not answering); the purge is tried again.</summary>
    public string? Failure { get; private set; }
    public int Attempts { get; private set; }

    public static PurgeRequest Request(Guid assetId, Guid collectionId, string ownerTenantId, string fileName, long size, string source, string reason,
        bool needsWorkflow, string requestedBy, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(reason)) throw new DomainException("A purge request says why.");
        if (string.IsNullOrWhiteSpace(ownerTenantId)) throw new DomainException("A purge request names the owner.");
        return new PurgeRequest
        {
            Id = Guid.CreateVersion7(now),
            AssetId = assetId,
            CollectionId = collectionId,
            OwnerTenantId = Clip(ownerTenantId, PersonLength)!,
            FileName = Clip(fileName, 300) ?? "file",
            Size = Math.Max(0, size),
            Source = source == ByRetention ? ByRetention : ByPerson,
            Reason = Clip(reason, ReasonLength)!,
            State = PurgeState.Requested,
            NeedsWorkflow = needsWorkflow,
            RequestedBy = Clip(string.IsNullOrWhiteSpace(requestedBy) ? "system" : requestedBy, PersonLength)!,
            RequestedAt = now
        };
    }

    public bool IsOpen => State is PurgeState.Requested or PurgeState.Approved;

    public bool OwnerApproved => OwnerApprovedAt is not null;
    public bool CentralApproved => CentralApprovedAt is not null;
    public bool WorkflowApproved => !NeedsWorkflow || WorkflowApprovedAt is not null;

    /// <summary>Every approval the request needs is in.</summary>
    public bool FullyApproved => OwnerApproved && CentralApproved && WorkflowApproved;

    public void ApproveByOwner(string by, DateTimeOffset now)
    {
        RequireRequested();
        OwnerApprovedBy = Clip(by, PersonLength) ?? "unknown";
        OwnerApprovedAt ??= now;
        Settle(now);
    }

    public void ApproveByCentral(string by, DateTimeOffset now)
    {
        RequireRequested();
        if (Source == ByPerson && string.Equals(Clip(by, PersonLength), RequestedBy, StringComparison.Ordinal))
            throw new DomainException("The person who asked for a purge cannot also give the central approval: another person with the right must.");
        CentralApprovedBy = Clip(by, PersonLength) ?? "unknown";
        CentralApprovedAt ??= now;
        Settle(now);
    }

    public void ApproveByWorkflow(DateTimeOffset now)
    {
        RequireRequested();
        WorkflowApprovedAt ??= now;
        Settle(now);
    }

    public void Reject(string by, string reason, DateTimeOffset now)
    {
        if (!IsOpen || State == PurgeState.Approved) throw new DomainException("Only a request still waiting for approvals can be rejected.");
        State = PurgeState.Rejected;
        RejectedBy = Clip(by, PersonLength) ?? "unknown";
        RejectedReason = Clip(string.IsNullOrWhiteSpace(reason) ? "rejected" : reason, ReasonLength);
        DecidedAt = now;
    }

    /// <summary>The requester (or the system, when a hold or a policy change makes it pointless) withdraws the request.</summary>
    public void Cancel(string by, string reason, DateTimeOffset now)
    {
        if (State is PurgeState.Executed or PurgeState.Rejected or PurgeState.Cancelled) return;
        State = PurgeState.Cancelled;
        RejectedBy = Clip(by, PersonLength);
        RejectedReason = Clip(reason, ReasonLength);
        DecidedAt = now;
    }

    public void TryFailed(string reason, DateTimeOffset now)
    {
        Attempts++;
        Failure = Clip(reason, ReasonLength);
        DecidedAt ??= now;
    }

    public void Executed(DateTimeOffset now)
    {
        State = PurgeState.Executed;
        ExecutedAt = now;
        Failure = null;
    }

    private void Settle(DateTimeOffset now)
    {
        if (FullyApproved && State == PurgeState.Requested)
        {
            State = PurgeState.Approved;
            DecidedAt = now;
        }
    }

    private void RequireRequested()
    {
        if (State is not (PurgeState.Requested or PurgeState.Approved)) throw new DomainException("This purge request is closed.");
    }

    private static string? Clip(string? value, int length)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var text = value.Trim();
        return text.Length <= length ? text : text[..length];
    }
}
