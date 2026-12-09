using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Archiving.Core.CentralAggregate;
using soft.square.net.WebApi.Modules.Archiving.Core.RequestAggregate;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Central;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Requests;

namespace soft.square.net.WebApi.Modules.Archiving.Web.Requests;

/// <summary>POST /central/assets/{id}/requests: a publication asks for a file's original.</summary>
public sealed class CreateAccessRequest : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder central) =>
        central.MapPost("/assets/{id:guid}/requests", HandleAsync)
            .RequireAuthorization()
            .CrossTenant(Agreement.ArchiveRead)
            .WithName("Archiving_CreateAccessRequest")
            .WithSummary("Ask for the original of a file the calling publication may see but not download. A second ask while one waits returns the one that waits.");

    private static async Task<Results<Ok<AccessRequestDto>, ProblemHttpResult>> HandleAsync(Guid id, RequestAccessBody body, ISender sender, CancellationToken ct) =>
        (await sender.Send(new CreateAccessRequestCommand(id, body.Reason, body.Days), ct)).ToOkResult();
}

/// <summary>GET /central/requests: the requests, by view.</summary>
public sealed class ListAccessRequests : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder central) =>
        central.MapGet("/requests", HandleAsync)
            .RequireAuthorization()
            .CrossTenant(Agreement.ArchiveRead)
            .WithName("Archiving_ListAccessRequests")
            .WithSummary("Access requests, newest first. A publication reads view=mine (what it asked) or view=incoming (asked for its files); the central unit's staff read view=all or view=central (waiting for the central decision).");

    private static async Task<Results<Ok<AccessRequestPage>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct, string? view = null,
        RequestState? state = null, int page = 1, int pageSize = 50) =>
        (await sender.Send(new ListAccessRequestsQuery(view, state, page, pageSize), ct)).ToOkResult();
}

/// <summary>GET /central/requests/{id}: one request.</summary>
public sealed class GetAccessRequest : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder central) =>
        central.MapGet("/requests/{id:guid}", HandleAsync)
            .RequireAuthorization()
            .CrossTenant(Agreement.ArchiveRead)
            .WithName("Archiving_GetAccessRequest")
            .WithSummary("One access request, for the publication that asked, the one that owns the file, or the central unit's staff.");

    private static async Task<Results<Ok<AccessRequestDto>, ProblemHttpResult>> HandleAsync(Guid id, ISender sender, CancellationToken ct) =>
        (await sender.Send(new GetAccessRequestQuery(id), ct)).ToOkResult();
}

/// <summary>POST /central/requests/{id}/owner-decision: the owner's decision, the first of two.</summary>
public sealed class OwnerDecision : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder central) =>
        central.MapPost("/requests/{id:guid}/owner-decision", HandleAsync)
            .RequireAuthorization()
            .CrossTenant(Agreement.ArchiveRead)
            .WithName("Archiving_OwnerDecision")
            .WithSummary("The owner (the publication that deposited the file) approves or refuses. A yes goes to the central unit when the archive asks for its decision, else it grants.");

    private static async Task<Results<Ok<AccessRequestDto>, ProblemHttpResult>> HandleAsync(Guid id, OwnerDecisionBody body, ISender sender, CancellationToken ct) =>
        (await sender.Send(new OwnerDecideCommand(id, body.Approve, body.Note, body.Days), ct)).ToOkResult();
}

/// <summary>POST /central/requests/{id}/central-decision: the central unit's decision, after the owner's yes.</summary>
public sealed class CentralDecision : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder central) =>
        central.MapPost("/requests/{id:guid}/central-decision", HandleAsync)
            .RequirePermission(ArchivingPermissions.CentralApprove, ArchivingPermissions.CentralManage)
            .WithName("Archiving_CentralDecision")
            .WithSummary("The central unit approves or refuses a request its owner approved. A yes starts the timed access.");

    private static async Task<Results<Ok<AccessRequestDto>, ProblemHttpResult>> HandleAsync(Guid id, CentralDecisionBody body, ISender sender, CancellationToken ct) =>
        (await sender.Send(new CentralDecideCommand(id, body.Approve, body.Note), ct)).ToOkResult();
}

/// <summary>POST /central/requests/{id}/cancel: the requester takes a waiting request back.</summary>
public sealed class CancelAccessRequest : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder central) =>
        central.MapPost("/requests/{id:guid}/cancel", HandleAsync)
            .RequireAuthorization()
            .CrossTenant(Agreement.ArchiveRead)
            .WithName("Archiving_CancelAccessRequest")
            .WithSummary("Take back a request that still waits; only the person who asked.");

    private static async Task<Results<Ok<AccessRequestDto>, ProblemHttpResult>> HandleAsync(Guid id, ISender sender, CancellationToken ct) =>
        (await sender.Send(new CancelAccessRequestCommand(id), ct)).ToOkResult();
}

/// <summary>POST /central/requests/{id}/revoke: end a running grant early.</summary>
public sealed class RevokeAccessRequest : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder central) =>
        central.MapPost("/requests/{id:guid}/revoke", HandleAsync)
            .RequireAuthorization()
            .CrossTenant(Agreement.ArchiveRead)
            .WithName("Archiving_RevokeAccessRequest")
            .WithSummary("End access that still runs: the file's owner, or the central unit's managers. The file stays; copies already made are the owner's to decide.");

    private static async Task<Results<Ok<AccessRequestDto>, ProblemHttpResult>> HandleAsync(Guid id, RevokeBody body, ISender sender, CancellationToken ct) =>
        (await sender.Send(new RevokeAccessRequestCommand(id, body.Reason), ct)).ToOkResult();
}
