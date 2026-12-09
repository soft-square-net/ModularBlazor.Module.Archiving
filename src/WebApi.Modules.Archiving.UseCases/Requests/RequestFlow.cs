using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Messaging;
using soft.square.net.WebApi.Contracts.Runs;
using soft.square.net.WebApi.Contracts.Security;
using soft.square.net.WebApi.Contracts.Workflows;
using soft.square.net.WebApi.Modules.Archiving.Core.CentralAggregate;
using soft.square.net.WebApi.Modules.Archiving.Core.RequestAggregate;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Central;

namespace soft.square.net.WebApi.Modules.Archiving.UseCases.Requests;

/// <summary>
/// The integration events of access requests: <see cref="AccessRequested"/> when a publication asks, <see cref="AccessDecided"/> when the
/// request is decided, cancelled or ended. Other modules (notices, reports) subscribe; the archive's own workflow uses the
/// workflow notices below instead.
/// </summary>
public static class RequestEvents
{
    public const string AccessRequested = "archiving.access-requested.v1";
    public const string AccessDecided = "archiving.access-decided.v1";

    public static string Subject(Guid requestId) => $"request:{requestId:D}";
}

/// <summary>The data of <see cref="RequestEvents.AccessRequested"/>: who asks for which file, and whose files they are.</summary>
public sealed record AccessRequested(Guid RequestId, Guid AssetId, Guid CollectionId, string FileName, string OwnerTenantId, string RequesterTenantId,
    string RequesterUserId, string Reason, int? RequestedDays, DateTimeOffset At);

/// <summary>The data of <see cref="RequestEvents.AccessDecided"/>: the request's state now (<c>Approved</c>, <c>Denied</c>, <c>Cancelled</c>, <c>Revoked</c>) and, for a grant, until when.</summary>
public sealed record AccessDecided(Guid RequestId, Guid AssetId, Guid CollectionId, string FileName, string OwnerTenantId, string RequesterTenantId,
    string RequesterUserId, string State, DateTimeOffset? ValidTo, string? DecidedBy, DateTimeOffset At);

/// <summary>The names the archive's workflow provider uses (domain <c>archive</c>, one kind of record: the access request).</summary>
public static class RequestWorkflowNames
{
    public const string Module = "archiving";
    public const string Domain = "archive";
    public const string RecordType = "request";
    /// <summary>The area of every request: the workflow acts for the central unit.</summary>
    public const string Area = "central";

    public const string ApproveAction = "approve";
    public const string DenyAction = "deny";

    /// <summary>Start: the owner said yes and the central unit's decision is due.</summary>
    public const string Awaiting = "awaiting";
    /// <summary>Signal: the request ended some other way (cancelled, or decided on the page), so the run stops waiting.</summary>
    public const string Closed = "closed";

    /// <summary>The workflow a request that awaits the central unit starts: the id in <c>Workflows/archiving-access-request.v1.json</c>.</summary>
    public const string Definition = "archiving-access-request";

    /// <summary>For the domain's workflow identity only: confirm the archive's events and send it workflow commands.</summary>
    public const string Command = "archiving.workflow.command";

    public static string Record(Guid requestId) => new RunRecordRef(Module, RecordType, requestId.ToString("D")).ToString();

    /// <summary>The scopes where a grant of the decision permission counts for a request, nearest first: its collection, then the whole central archive.</summary>
    public static IReadOnlyList<IReadOnlyList<string>> Levels(AccessRequest request) =>
        [[AccessScope.Of("collection", request.CollectionId.ToString("N"))], [AccessScope.Of("archive", "central")]];
}

/// <summary>
/// Everything that happens to a request, in one place for the pages and the workflow alike: the change, its line in the activity log,
/// the integration event and the notice a workflow waits for. Nothing here saves: the caller does, in one unit of work, so a change and
/// its events are saved together or not at all. Each method answers null when done, or why it was refused.
/// </summary>
public sealed class RequestFlow(IRequestStore requests, ICentralStore central, IIntegrationEvents events, IOptions<ArchivingOptions> options, TimeProvider clock)
{
    private ArchivingOptions Options => options.Value;

    public DateTimeOffset Now => clock.GetUtcNow();

    /// <summary>A new request for a file (the caller checked that the file may be asked for).</summary>
    public AccessRequest Open(ArchiveAsset asset, ActivityEntry.Who who, string reason, int? days)
    {
        var request = AccessRequest.Open(asset, who.UserTenantId ?? "", who.UserId ?? "", who.ActingUserId, reason, days, Options.RequireCentralApproval, Now);
        requests.Add(request);
        Log(RequestKinds.Requested, request, who, reason);
        events.Publish(RequestEvents.AccessRequested, new AccessRequested(request.Id, request.AssetId, request.CollectionId, request.FileName, request.OwnerTenantId,
            request.RequesterTenantId, request.RequesterUserId, request.Reason, request.RequestedDays, Now), RequestEvents.Subject(request.Id));
        return request;
    }

    public string? OwnerDecide(AccessRequest request, bool approve, ActivityEntry.Who who, string? note, int? days)
    {
        var error = request.OwnerDecide(approve, who.UserId ?? who.UserTenantId ?? "", note, days, Options.DefaultAccessDays, Options.MaxAccessDays, Now);
        if (error is not null) return error;
        Log(approve ? RequestKinds.OwnerApproved : RequestKinds.OwnerDenied, request, who, note);
        if (!approve) Decided(request, who);
        else if (request.State == RequestState.Approved) { Log(RequestKinds.Granted, request, who, $"until {request.ValidTo:O}"); Decided(request, who); }
        else Announce(request, RequestWorkflowNames.Awaiting);
        return null;
    }

    /// <summary>The central unit decides. <paramref name="byWorkflow"/>: the run that asked made the decision, so it needs no "closed" notice.</summary>
    public string? CentralDecide(AccessRequest request, bool approve, ActivityEntry.Who who, string? note, bool byWorkflow)
    {
        var error = request.CentralDecide(approve, who.UserId ?? "", note, Now);
        if (error is not null) return error;
        Log(approve ? RequestKinds.CentralApproved : RequestKinds.CentralDenied, request, who, note);
        if (approve) Log(RequestKinds.Granted, request, who, $"until {request.ValidTo:O}");
        Decided(request, who);
        if (!byWorkflow) Announce(request, RequestWorkflowNames.Closed);
        return null;
    }

    public string? Cancel(AccessRequest request, ActivityEntry.Who who)
    {
        var waited = request.AwaitsCentral;
        var error = request.Cancel(who.UserId ?? "", Now);
        if (error is not null) return error;
        Log(RequestKinds.Cancelled, request, who, null);
        Decided(request, who);
        if (waited) Announce(request, RequestWorkflowNames.Closed);
        return null;
    }

    public string? Revoke(AccessRequest request, ActivityEntry.Who who, string? reason)
    {
        var error = request.Revoke(who.UserId ?? who.UserTenantId ?? "", reason, Now);
        if (error is not null) return error;
        Log(RequestKinds.Revoked, request, who, reason);
        Decided(request, who);
        return null;
    }

    private void Decided(AccessRequest request, ActivityEntry.Who who)
    {
        if (request.State == RequestState.Denied) Log(RequestKinds.Denied, request, who, null);
        events.Publish(RequestEvents.AccessDecided, new AccessDecided(request.Id, request.AssetId, request.CollectionId, request.FileName, request.OwnerTenantId,
            request.RequesterTenantId, request.RequesterUserId, request.State.ToString(), request.ValidTo, who.UserId ?? who.UserTenantId, Now),
            RequestEvents.Subject(request.Id));
    }

    /// <summary>A notice a workflow of the domain <c>archive</c> may act on: only which happening, of which record. The engine asks the confirm route for the rest.</summary>
    private void Announce(AccessRequest request, string happening)
    {
        var occurrence = new RequestOccurrence { Id = Guid.NewGuid().ToString("n"), RequestId = request.Id, Event = happening };
        requests.Add(occurrence);
        var record = RequestWorkflowNames.Record(request.Id);
        events.Publish(WorkflowSignal.TypeOf(RequestWorkflowNames.Module),
            new WorkflowSignal(happening, 1, record, RequestWorkflowNames.Area, occurrence.Id), record);
    }

    private void Log(string kind, AccessRequest request, ActivityEntry.Who who, string? detail) =>
        central.Add(ActivityEntry.Record(kind, who, request.CollectionId, request.AssetId, detail is { Length: > 0 } ? $"{request.FileName}: {detail}" : request.FileName, Now));
}

/// <summary>Does a publication hold a running grant for an original? One question for every place that serves originals.</summary>
public sealed class AccessGrants(IRequestStore requests, TimeProvider clock)
{
    public async Task<bool> HasAsync(ArchiveAsset asset, string tenant, CancellationToken ct) =>
        !AssetAccess.Owns(asset, tenant) && await requests.ActiveGrantAsync(asset.Id, tenant, clock.GetUtcNow(), ct) is not null;
}
