using soft.square.net.WebApi.Modules.Archiving.UseCases.Requests;

namespace soft.square.net.WebApi.Modules.Archiving.Web.Requests;

/// <summary>POST /connector/archive/assets/{id}/requests: ask the central archive for a file's original.</summary>
public sealed class RequestAccess : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder connector) =>
        connector.MapPost("/archive/assets/{id:guid}/requests", HandleAsync)
            .RequirePermission(ArchivingPermissions.Request)
            .WithName("Archiving_RequestAccess")
            .WithSummary("Ask for the original of a central file this publication may see but not download: the owner decides first, then the central unit.");

    private static async Task<Results<Ok<AccessRequestDto>, ProblemHttpResult>> HandleAsync(Guid id, RequestAccessBody body, ISender sender, CancellationToken ct) =>
        (await sender.Send(new RequestAccessCommand(id, body), ct)).ToOkResult();
}

/// <summary>GET /connector/requests/mine: what this publication asked for.</summary>
public sealed class MyRequests : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder connector) =>
        connector.MapGet("/requests/mine", HandleAsync)
            .RequirePermission(ArchivingPermissions.Request, ArchivingPermissions.Browse, ArchivingPermissions.Download)
            .WithName("Archiving_MyRequests")
            .WithSummary("The requests this publication made, newest first. Reading them also tells the people who asked (My work) what was decided.");

    private static async Task<Results<Ok<AccessRequestPage>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct, int page = 1, int pageSize = 50) =>
        (await sender.Send(new MyRequestsQuery(page, pageSize), ct)).ToOkResult();
}

/// <summary>GET /connector/requests/incoming: the requests for this publication's own files.</summary>
public sealed class IncomingRequests : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder connector) =>
        connector.MapGet("/requests/incoming", HandleAsync)
            .RequirePermission(ArchivingPermissions.CollectionManage)
            .WithName("Archiving_IncomingRequests")
            .WithSummary("The requests of other publications for this publication's files: the owner's inbox.");

    private static async Task<Results<Ok<AccessRequestPage>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct, int page = 1, int pageSize = 50) =>
        (await sender.Send(new IncomingRequestsQuery(page, pageSize), ct)).ToOkResult();
}

/// <summary>POST /connector/requests/{id}/decision: the owner decides.</summary>
public sealed class DecideIncoming : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder connector) =>
        connector.MapPost("/requests/{id:guid}/decision", HandleAsync)
            .RequirePermission(ArchivingPermissions.CollectionManage)
            .WithName("Archiving_DecideIncoming")
            .WithSummary("Approve or refuse a request for one of this publication's files, with the days of access you allow.");

    private static async Task<Results<Ok<AccessRequestDto>, ProblemHttpResult>> HandleAsync(Guid id, OwnerDecisionBody body, ISender sender, CancellationToken ct) =>
        (await sender.Send(new DecideIncomingCommand(id, body), ct)).ToOkResult();
}

/// <summary>POST /connector/requests/{id}/revoke: the owner ends a running grant.</summary>
public sealed class RevokeIncoming : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder connector) =>
        connector.MapPost("/requests/{id:guid}/revoke", HandleAsync)
            .RequirePermission(ArchivingPermissions.CollectionManage)
            .WithName("Archiving_RevokeIncoming")
            .WithSummary("End access that another publication still has to one of this publication's files.");

    private static async Task<Results<Ok<AccessRequestDto>, ProblemHttpResult>> HandleAsync(Guid id, RevokeBody body, ISender sender, CancellationToken ct) =>
        (await sender.Send(new RevokeIncomingCommand(id, body), ct)).ToOkResult();
}

/// <summary>POST /connector/requests/{id}/cancel: the person who asked takes the request back.</summary>
public sealed class CancelMyRequest : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder connector) =>
        connector.MapPost("/requests/{id:guid}/cancel", HandleAsync)
            .RequirePermission(ArchivingPermissions.Request)
            .WithName("Archiving_CancelMyRequest")
            .WithSummary("Take back a request that still waits.");

    private static async Task<Results<Ok<AccessRequestDto>, ProblemHttpResult>> HandleAsync(Guid id, ISender sender, CancellationToken ct) =>
        (await sender.Send(new CancelMyRequestCommand(id), ct)).ToOkResult();
}
