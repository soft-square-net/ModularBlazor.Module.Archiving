using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Archiving.Core.CentralAggregate;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Central;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Retention;

namespace soft.square.net.WebApi.Modules.Archiving.Web.Retention;

public sealed record PlaceHoldRequest(string Case, string Reason);

public sealed record RetentionPolicyRequest(int? KeepYears, bool Enabled = true);

public sealed record PurgeReasonRequest(string Reason);

public sealed record OwnerDecisionRequest(string? Reason);

// ---- the central archive's staff -----------------------------------------------------------------------------------

/// <summary>GET /central/holds: the legal holds.</summary>
public sealed class ListHolds : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder central) =>
        central.MapGet("/holds", HandleAsync)
            .RequirePermission(ArchivingPermissions.LegalHold, ArchivingPermissions.CentralCurate, ArchivingPermissions.CentralManage)
            .WithName("Archiving_ListLegalHolds")
            .WithSummary("The legal holds on deposited files: the ones in force by default, of one file or all.");

    private static async Task<Results<Ok<IReadOnlyList<LegalHoldDto>>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct, Guid? asset = null, bool activeOnly = true) =>
        (await sender.Send(new ListLegalHoldsQuery(asset, activeOnly), ct)).ToOkResult();
}

/// <summary>POST /central/assets/{id}/holds: place a legal hold.</summary>
public sealed class PlaceHold : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder central) =>
        central.MapPost("/assets/{id:guid}/holds", HandleAsync)
            .RequirePermission(ArchivingPermissions.LegalHold)
            .WithName("Archiving_PlaceLegalHold")
            .WithSummary("Place a legal hold on a file, for a case and a reason: the archive records it and Storage keeps the bytes. A held file cannot be purged. The same case again answers the hold that exists.");

    private static async Task<Results<Ok<LegalHoldDto>, ProblemHttpResult>> HandleAsync(Guid id, PlaceHoldRequest request, ISender sender, CancellationToken ct) =>
        (await sender.Send(new PlaceLegalHoldCommand(id, request.Case, request.Reason), ct)).ToOkResult();
}

/// <summary>DELETE /central/holds/{id}: release a legal hold.</summary>
public sealed class ReleaseHold : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder central) =>
        central.MapDelete("/holds/{id:guid}", HandleAsync)
            .RequirePermission(ArchivingPermissions.LegalHold)
            .WithName("Archiving_ReleaseLegalHold")
            .WithSummary("Release a legal hold (in Storage first, then here). Not available while acting as another user.");

    private static async Task<Results<Ok<LegalHoldDto>, ProblemHttpResult>> HandleAsync(Guid id, ISender sender, CancellationToken ct) =>
        (await sender.Send(new ReleaseLegalHoldCommand(id), ct)).ToOkResult();
}

/// <summary>GET /central/retention: the retention policy of every collection.</summary>
public sealed class ListPolicies : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder central) =>
        central.MapGet("/retention", HandleAsync)
            .RequirePermission(ArchivingPermissions.CentralCurate, ArchivingPermissions.CentralManage)
            .WithName("Archiving_ListRetentionPolicies")
            .WithSummary("The retention policy of every collection: keep N years after the last publication, or forever (the default).");

    private static async Task<Results<Ok<IReadOnlyList<RetentionPolicyDto>>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct) =>
        (await sender.Send(new ListRetentionPoliciesQuery(), ct)).ToOkResult();
}

/// <summary>PUT /central/collections/{id}/retention: set a collection's policy.</summary>
public sealed class SetPolicy : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder central) =>
        central.MapPut("/collections/{id:guid}/retention", HandleAsync)
            .RequirePermission(ArchivingPermissions.CentralManage)
            .WithName("Archiving_SetRetentionPolicy")
            .WithSummary("Set a collection's retention: keep N years after the last publication (1 to 100), or forever (no years). A policy only raises purge requests; the owner and the central unit still approve each purge.");

    private static async Task<Results<Ok<RetentionPolicyDto>, ProblemHttpResult>> HandleAsync(Guid id, RetentionPolicyRequest request, ISender sender, CancellationToken ct) =>
        (await sender.Send(new SetRetentionPolicyCommand(id, request.KeepYears, request.Enabled), ct)).ToOkResult();
}

/// <summary>POST /central/retention/sweep: run the retention sweep now.</summary>
public sealed class RunSweep : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder central) =>
        central.MapPost("/retention/sweep", HandleAsync)
            .RequirePermission(ArchivingPermissions.CentralManage)
            .WithName("Archiving_RunRetentionSweep")
            .WithSummary("Raise the purge requests that retention policies are due for, and finish the approved purges that did not finish.");

    private static async Task<Results<Ok<SweepSummary>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct) =>
        (await sender.Send(new RunRetentionSweepCommand(), ct)).ToOkResult();
}

/// <summary>GET /central/purges: the purge requests.</summary>
public sealed class ListPurgeRequests : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder central) =>
        central.MapGet("/purges", HandleAsync)
            .RequirePermission(ArchivingPermissions.CentralCurate, ArchivingPermissions.CentralManage)
            .WithName("Archiving_ListPurgeRequests")
            .WithSummary("The purge requests, open ones first, with the approvals each still needs (the owner's, the central unit's and, where asked for, a workflow's).");

    private static async Task<Results<Ok<PurgePage>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct, string? state = null, Guid? asset = null, int page = 1, int pageSize = 50) =>
        (await sender.Send(new ListPurgesQuery(state, asset, page, pageSize), ct)).ToOkResult();
}

/// <summary>POST /central/assets/{id}/purge-requests: ask to purge a file.</summary>
public sealed class RequestPurge : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder central) =>
        central.MapPost("/assets/{id:guid}/purge-requests", HandleAsync)
            .RequirePermission(ArchivingPermissions.Purge)
            .WithName("Archiving_RequestPurge")
            .WithSummary("Step one of a purge: ask for it, with a reason. Nothing is deleted until the owner and another person with the right approve. Refused for a held file.");

    private static async Task<Results<Ok<PurgeRequestDto>, ProblemHttpResult>> HandleAsync(Guid id, PurgeReasonRequest request, ISender sender, CancellationToken ct) =>
        (await sender.Send(new RequestPurgeCommand(id, request.Reason), ct)).ToOkResult();
}

/// <summary>POST /central/purges/{id}/approve: the central unit's approval.</summary>
public sealed class ApprovePurge : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder central) =>
        central.MapPost("/purges/{id:guid}/approve", HandleAsync)
            .RequirePermission(ArchivingPermissions.Purge)
            .WithName("Archiving_ApprovePurge")
            .WithSummary("The central unit's approval of a purge (archiving.purge with archiving.central.manage; not the person who asked for it). With the owner's approval in too, the file is purged at once.");

    private static async Task<Results<Ok<PurgeRequestDto>, ProblemHttpResult>> HandleAsync(Guid id, ISender sender, CancellationToken ct) =>
        (await sender.Send(new ApprovePurgeCommand(id), ct)).ToOkResult();
}

/// <summary>POST /central/purges/{id}/workflow-approval: a workflow's approval.</summary>
public sealed class ApprovePurgeByWorkflow : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder central) =>
        central.MapPost("/purges/{id:guid}/workflow-approval", HandleAsync)
            .RequirePermission(ArchivingPermissions.Purge)
            .WithName("Archiving_ApprovePurgeByWorkflow")
            .WithSummary("Record a workflow's (Elsa) approval where the deployment asks for one (Archiving:PurgeNeedsWorkflow).");

    private static async Task<Results<Ok<PurgeRequestDto>, ProblemHttpResult>> HandleAsync(Guid id, ISender sender, CancellationToken ct) =>
        (await sender.Send(new ApprovePurgeByWorkflowCommand(id), ct)).ToOkResult();
}

/// <summary>POST /central/purges/{id}/reject: reject or cancel a purge request.</summary>
public sealed class RejectPurge : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder central) =>
        central.MapPost("/purges/{id:guid}/reject", HandleAsync)
            .RequirePermission(ArchivingPermissions.Purge)
            .WithName("Archiving_RejectPurge")
            .WithSummary("Reject a purge request still waiting for approvals (the person who asked for it cancels it instead).");

    private static async Task<Results<Ok<PurgeRequestDto>, ProblemHttpResult>> HandleAsync(Guid id, PurgeReasonRequest request, ISender sender, CancellationToken ct) =>
        (await sender.Send(new RejectPurgeCommand(id, request.Reason), ct)).ToOkResult();
}

/// <summary>POST /central/assets/{id}/reinstate: end a withdrawal the central unit made.</summary>
public sealed class ReinstateAsset : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder central) =>
        central.MapPost("/assets/{id:guid}/reinstate", HandleAsync)
            .RequirePermission(ArchivingPermissions.CentralManage)
            .WithName("Archiving_ReinstateAsset")
            .WithSummary("Serve a withdrawn file again. Only a withdrawal the central unit made: an owner's takedown (or an expired licence) is the owner's to end.");

    private static async Task<Results<Ok<AssetDetail>, ProblemHttpResult>> HandleAsync(Guid id, ISender sender, CancellationToken ct) =>
        (await sender.Send(new ReinstateAssetCommand(id), ct)).ToOkResult();
}

// ---- the owners (cross-tenant: the caller is another tenant's user) ---------------------------------------------------

/// <summary>POST /central/notices: a publication tells the centre about a takedown.</summary>
public sealed class ReceiveNotice : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder central) =>
        central.MapPost("/notices", HandleAsync)
            .RequireAuthorization()
            .CrossTenant(Agreement.ArchiveDeposit)
            .WithName("Archiving_ReceiveNotice")
            .WithSummary("A publication tells the centre that a file it deposited was withdrawn, reinstated, or lost its rights: the central copies of that file (one version, or all) are withdrawn or put back. Never a delete. The caller's tenant needs an Active agreement with archive.deposit.");

    private static async Task<Results<Ok<NoticeResult>, ProblemHttpResult>> HandleAsync(NoticeRequest request, ISender sender, CancellationToken ct) =>
        (await sender.Send(new ReceiveNoticeCommand(request), ct)).ToOkResult();
}

/// <summary>GET /central/owner/purges: the purge requests about the caller's own files.</summary>
public sealed class ListOwnerPurges : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder central) =>
        central.MapGet("/owner/purges", HandleAsync)
            .RequireAuthorization()
            .CrossTenant(Agreement.ArchiveDeposit)
            .WithName("Archiving_ListOwnerPurges")
            .WithSummary("The purge requests that name the caller's publication's files, open ones first.");

    private static async Task<Results<Ok<IReadOnlyList<PurgeRequestDto>>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct) =>
        (await sender.Send(new ListOwnerPurgesQuery(), ct)).ToOkResult();
}

/// <summary>POST /central/owner/purges/{id}/approve: the owner's approval.</summary>
public sealed class OwnerApprovePurge : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder central) =>
        central.MapPost("/owner/purges/{id:guid}/approve", HandleAsync)
            .RequireAuthorization()
            .CrossTenant(Agreement.ArchiveDeposit)
            .WithName("Archiving_OwnerApprovePurge")
            .WithSummary("The owner approves the purge of its file (the publication's connector checks archiving.collection.manage). With the central unit's approval in too, the file is purged at once.");

    private static async Task<Results<Ok<PurgeRequestDto>, ProblemHttpResult>> HandleAsync(Guid id, ISender sender, CancellationToken ct) =>
        (await sender.Send(new OwnerDecidePurgeCommand(id, true, null), ct)).ToOkResult();
}

/// <summary>POST /central/owner/purges/{id}/reject: the owner's refusal.</summary>
public sealed class OwnerRejectPurge : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder central) =>
        central.MapPost("/owner/purges/{id:guid}/reject", HandleAsync)
            .RequireAuthorization()
            .CrossTenant(Agreement.ArchiveDeposit)
            .WithName("Archiving_OwnerRejectPurge")
            .WithSummary("The owner refuses the purge of its file: the request ends.");

    private static async Task<Results<Ok<PurgeRequestDto>, ProblemHttpResult>> HandleAsync(Guid id, OwnerDecisionRequest request, ISender sender, CancellationToken ct) =>
        (await sender.Send(new OwnerDecidePurgeCommand(id, false, request.Reason), ct)).ToOkResult();
}

// ---- the publication's connector -------------------------------------------------------------------------------------

/// <summary>GET /connector/notices: what this publication told the centre.</summary>
public sealed class ListNotices : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder connector) =>
        connector.MapGet("/notices", HandleAsync)
            .RequirePermission(ArchivingPermissions.CollectionManage)
            .WithName("Archiving_ListNotices")
            .WithSummary("The takedown notices this publication sent (or still has to send) to the central archive, newest first.");

    private static async Task<Results<Ok<NoticePage>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct, int page = 1, int pageSize = 50) =>
        (await sender.Send(new ListNoticesQuery(page, pageSize), ct)).ToOkResult();
}

/// <summary>POST /connector/notices/send: send the notices that wait.</summary>
public sealed class SendNotices : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder connector) =>
        connector.MapPost("/notices/send", HandleAsync)
            .RequirePermission(ArchivingPermissions.CollectionManage)
            .WithName("Archiving_SendNotices")
            .WithSummary("Send the takedown notices the central archive did not take yet (and try the failed ones again), with the signed-in person's own token.");

    private static async Task<Results<Ok<NoticePage>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct) =>
        (await sender.Send(new SendNoticesCommand(), ct)).ToOkResult();
}

/// <summary>GET /connector/purges: the purge requests about this publication's files.</summary>
public sealed class ListOwnPurges : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder connector) =>
        connector.MapGet("/purges", HandleAsync)
            .RequirePermission(ArchivingPermissions.CollectionManage)
            .WithName("Archiving_ListOwnPurges")
            .WithSummary("The purge requests in the central archive that name this publication's files: the owner's half of the two-step purge.");

    private static async Task<Results<Ok<IReadOnlyList<PurgeRequestDto>>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct) =>
        (await sender.Send(new ListOwnPurgesQuery(), ct)).ToOkResult();
}

/// <summary>POST /connector/purges/{id}/approve: the owner approves.</summary>
public sealed class ApproveOwnPurge : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder connector) =>
        connector.MapPost("/purges/{id:guid}/approve", HandleAsync)
            .RequirePermission(ArchivingPermissions.CollectionManage)
            .WithName("Archiving_ApproveOwnPurge")
            .WithSummary("Approve the purge of one of this publication's files in the central archive.");

    private static async Task<Results<Ok<PurgeRequestDto>, ProblemHttpResult>> HandleAsync(Guid id, ISender sender, CancellationToken ct) =>
        (await sender.Send(new DecideOwnPurgeCommand(id, true, null), ct)).ToOkResult();
}

/// <summary>POST /connector/purges/{id}/reject: the owner refuses.</summary>
public sealed class RejectOwnPurge : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder connector) =>
        connector.MapPost("/purges/{id:guid}/reject", HandleAsync)
            .RequirePermission(ArchivingPermissions.CollectionManage)
            .WithName("Archiving_RejectOwnPurge")
            .WithSummary("Refuse the purge of one of this publication's files in the central archive.");

    private static async Task<Results<Ok<PurgeRequestDto>, ProblemHttpResult>> HandleAsync(Guid id, OwnerDecisionRequest request, ISender sender, CancellationToken ct) =>
        (await sender.Send(new DecideOwnPurgeCommand(id, false, request.Reason), ct)).ToOkResult();
}
