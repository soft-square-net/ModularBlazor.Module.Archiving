using soft.square.net.WebApi.Modules.Archiving.Core.CentralAggregate;

namespace soft.square.net.WebApi.Modules.Archiving.Core.RequestAggregate;

/// <summary>Where a request stands as a whole.</summary>
public enum RequestState
{
    /// <summary>Waiting for the owner's decision, or for the central unit's.</summary>
    Pending,
    /// <summary>Both decisions were yes: the requesting publication may download the original until <see cref="AccessRequest.ValidTo"/>.</summary>
    Approved,
    /// <summary>The owner or the central unit said no.</summary>
    Denied,
    /// <summary>The requester took it back before it was decided.</summary>
    Cancelled,
    /// <summary>An approved request that the owner or the central unit ended early.</summary>
    Revoked
}

/// <summary>One of the two decisions a request needs.</summary>
public enum StepState
{
    Pending,
    Approved,
    Denied,
    /// <summary>This archive does not ask for the step (<c>Archiving:Requests:RequireCentralApproval</c> is off).</summary>
    NotNeeded
}

/// <summary>The words of the request log lines (<see cref="ActivityEntry.Kind"/>).</summary>
public static class RequestKinds
{
    public const string Requested = "access-requested";
    public const string OwnerApproved = "access-owner-approved";
    public const string OwnerDenied = "access-owner-denied";
    public const string CentralApproved = "access-central-approved";
    public const string CentralDenied = "access-central-denied";
    public const string Granted = "access-granted";
    public const string Denied = "access-denied";
    public const string Cancelled = "access-cancelled";
    public const string Revoked = "access-revoked";
}

/// <summary>
/// A publication's request for the original of a file it may see but not download (an agency or purchased file, D5a).
/// It lives in the archive tenant. Two decisions, in this order: the <b>owner</b> (the publication that deposited the file:
/// it knows the licence) and then the <b>central unit</b> (the custodian), unless the archive is set to ask the owner only.
/// A no from either ends it. When the last yes comes the request becomes a <b>timed grant</b>: the requesting publication
/// downloads the original from <see cref="ValidFrom"/> until <see cref="ValidTo"/>. A grant never widens who <em>sees</em>
/// the file, and a withdrawn file serves nobody. Every change raises <see cref="Version"/>, which a workflow's decision
/// is bound to.
/// </summary>
public sealed class AccessRequest : AggregateRoot<Guid>, ITenantOwned
{
    public const int NameLength = 300;
    public const int TenantLength = 100;
    public const int PersonLength = 128;
    public const int ReasonLength = 1000;
    public const int NoteLength = 1000;
    public const int RunIdLength = 128;

    private AccessRequest() { } // EF Core

    /// <summary>The archive tenant (the tenant of this database).</summary>
    public string TenantId { get; set; } = "";
    public Guid AssetId { get; private set; }
    public Guid CollectionId { get; private set; }
    /// <summary>The file's name when it was asked for (the request outlives a rename).</summary>
    public string FileName { get; private set; } = "";
    /// <summary>The publication that deposited the file: the first to decide.</summary>
    public string OwnerTenantId { get; private set; } = "";
    /// <summary>The publication asking: the one that gets the grant.</summary>
    public string RequesterTenantId { get; private set; } = "";
    public string RequesterUserId { get; private set; } = "";
    /// <summary>The person really acting when the requester was impersonated.</summary>
    public string? ActingUserId { get; private set; }
    public string Reason { get; private set; } = "";
    /// <summary>How many days of access the requester asked for; null: the archive's default.</summary>
    public int? RequestedDays { get; private set; }

    public RequestState State { get; private set; }
    public StepState OwnerStep { get; private set; }
    public StepState CentralStep { get; private set; }
    public string? OwnerBy { get; private set; }
    public DateTimeOffset? OwnerAt { get; private set; }
    public string? OwnerNote { get; private set; }
    public string? CentralBy { get; private set; }
    public DateTimeOffset? CentralAt { get; private set; }
    public string? CentralNote { get; private set; }

    /// <summary>Days of access given: the owner's choice, within the archive's limit.</summary>
    public int? GrantedDays { get; private set; }
    public DateTimeOffset? ValidFrom { get; private set; }
    /// <summary>The first instant the grant no longer holds.</summary>
    public DateTimeOffset? ValidTo { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }
    /// <summary>When the last decision (or the cancel) was made.</summary>
    public DateTimeOffset? DecidedAt { get; private set; }
    public string? EndedBy { get; private set; }
    public string? EndReason { get; private set; }

    /// <summary>Grows with every change: what a workflow's decision is bound to.</summary>
    public long Version { get; private set; } = 1;
    /// <summary>The workflow run that carries the central step, once the engine confirmed its start.</summary>
    public string? RunId { get; set; }

    public static AccessRequest Open(ArchiveAsset asset, string requesterTenant, string requesterUser, string? actingUser, string reason, int? days,
        bool requireCentral, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(now),
        AssetId = asset.Id,
        CollectionId = asset.CollectionId,
        FileName = Clip(asset.FileName, NameLength) ?? "",
        OwnerTenantId = asset.SourceTenantId,
        RequesterTenantId = requesterTenant,
        RequesterUserId = Clip(requesterUser, PersonLength) ?? "",
        ActingUserId = Clip(actingUser, PersonLength),
        Reason = Clip(reason, ReasonLength) ?? "",
        RequestedDays = days,
        State = RequestState.Pending,
        OwnerStep = StepState.Pending,
        CentralStep = requireCentral ? StepState.Pending : StepState.NotNeeded,
        CreatedAt = now
    };

    /// <summary>The owner's turn is over and the central unit's is not: the point where a workflow takes the request.</summary>
    public bool AwaitsCentral => State == RequestState.Pending && OwnerStep == StepState.Approved && CentralStep == StepState.Pending;

    public bool AwaitsOwner => State == RequestState.Pending && OwnerStep == StepState.Pending;

    /// <summary>Approved, and now is inside the grant's time.</summary>
    public bool IsActive(DateTimeOffset now) => State == RequestState.Approved && ValidFrom <= now && now < ValidTo;

    public bool IsExpired(DateTimeOffset now) => State == RequestState.Approved && ValidTo <= now;

    /// <summary>
    /// The owner decides. Null when taken; otherwise why not. A yes with the central step on leaves the request pending for the
    /// central unit; a yes without it grants. <paramref name="days"/> is the owner's choice (else the requested days, else the
    /// archive's default), kept within <paramref name="maxDays"/>.
    /// </summary>
    public string? OwnerDecide(bool approve, string by, string? note, int? days, int defaultDays, int maxDays, DateTimeOffset now)
    {
        if (State != RequestState.Pending) return $"The request is {State.ToString().ToLowerInvariant()}.";
        if (OwnerStep != StepState.Pending) return "The owner has already decided.";
        OwnerBy = Clip(by, PersonLength);
        OwnerAt = now;
        OwnerNote = Clip(note, NoteLength);
        Touch();
        if (!approve)
        {
            OwnerStep = StepState.Denied;
            Close(RequestState.Denied, now);
            return null;
        }
        OwnerStep = StepState.Approved;
        GrantedDays = Math.Clamp(days ?? RequestedDays ?? defaultDays, 1, Math.Max(1, maxDays));
        if (CentralStep == StepState.NotNeeded) Grant(now);
        return null;
    }

    /// <summary>The central unit decides, after the owner said yes. Null when taken; otherwise why not.</summary>
    public string? CentralDecide(bool approve, string by, string? note, DateTimeOffset now)
    {
        if (State != RequestState.Pending) return $"The request is {State.ToString().ToLowerInvariant()}.";
        if (OwnerStep != StepState.Approved) return "The owner has not approved yet.";
        if (CentralStep != StepState.Pending) return "The central unit has already decided.";
        CentralBy = Clip(by, PersonLength);
        CentralAt = now;
        CentralNote = Clip(note, NoteLength);
        Touch();
        if (!approve)
        {
            CentralStep = StepState.Denied;
            Close(RequestState.Denied, now);
            return null;
        }
        CentralStep = StepState.Approved;
        Grant(now);
        return null;
    }

    /// <summary>The requester takes the request back. Null when done; otherwise why not.</summary>
    public string? Cancel(string by, DateTimeOffset now)
    {
        if (State != RequestState.Pending) return $"The request is {State.ToString().ToLowerInvariant()}.";
        EndedBy = Clip(by, PersonLength);
        Touch();
        Close(RequestState.Cancelled, now);
        return null;
    }

    /// <summary>The owner or the central unit ends an approved request that still runs. Null when done; otherwise why not.</summary>
    public string? Revoke(string by, string? reason, DateTimeOffset now)
    {
        if (!IsActive(now)) return "Only access that is still running can be ended.";
        EndedBy = Clip(by, PersonLength);
        EndReason = Clip(reason, NoteLength);
        Touch();
        Close(RequestState.Revoked, now);
        ValidTo = now;
        return null;
    }

    private void Grant(DateTimeOffset now)
    {
        State = RequestState.Approved;
        ValidFrom = now;
        ValidTo = now.AddDays(GrantedDays ?? 1);
        DecidedAt = now;
    }

    private void Close(RequestState state, DateTimeOffset now)
    {
        State = state;
        DecidedAt = now;
    }

    private void Touch() => Version++;

    private static string? Clip(string? value, int length)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var text = value.Trim();
        return text.Length <= length ? text : text[..length];
    }
}

/// <summary>
/// One thing a workflow cares about, raised for a request (the notice's occurrence): <c>awaiting</c> (start: the central step is
/// due) or <c>closed</c> (signal: the request ended some other way). The engine confirms each by asking the module, which
/// answers from this row. <see cref="RunId"/> is the run a start was given, the same ever after.
/// </summary>
public sealed class RequestOccurrence : ITenantOwned
{
    public string Id { get; set; } = "";
    public string TenantId { get; set; } = "";
    public Guid RequestId { get; set; }
    public string Event { get; set; } = "";
    public string? RunId { get; set; }
}

/// <summary>A workflow command carried out, kept with its change, so sending it again gets the same answer.</summary>
public sealed class RequestCommand : ITenantOwned
{
    public Guid Id { get; set; }
    public string TenantId { get; set; } = "";
    public string CommandId { get; set; } = "";
    public string RequestHash { get; set; } = "";
    public string Response { get; set; } = "";
    public DateTimeOffset AppliedAt { get; set; }
}
