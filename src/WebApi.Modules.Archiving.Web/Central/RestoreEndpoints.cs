using soft.square.net.WebApi.Modules.Archiving.UseCases.Central;

namespace soft.square.net.WebApi.Modules.Archiving.Web.Central;

public sealed record RestoreAssetRequest(int? Days, string? Speed, string? Reason);

/// <summary>POST /central/assets/{id}/restore: ask Storage to restore a file kept in the Deep tier.</summary>
public sealed class RestoreAsset : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder central) =>
        central.MapPost("/assets/{id:guid}/restore", HandleAsync)
            .RequirePermission(ArchivingPermissions.CentralRestore)
            .WithName("Archiving_RestoreAsset")
            .WithSummary("Ask Storage to restore a file that sits in its Deep tier (S3 GLACIER / DEEP_ARCHIVE): the file becomes readable for some days, and the answer says when. A restore costs money, so the right is its own. A file that can be read at once answers 409.");

    private static async Task<Results<Ok<DeepRestore>, ProblemHttpResult>> HandleAsync(Guid id, RestoreAssetRequest request, ISender sender, CancellationToken ct) =>
        (await sender.Send(new RestoreAssetCommand(id, request.Days, request.Speed, request.Reason), ct)).ToOkResult();
}

/// <summary>GET /central/restores: the restore requests.</summary>
public sealed class ListRestores : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder central) =>
        central.MapGet("/restores", HandleAsync)
            .RequirePermission(ArchivingPermissions.CentralRestore)
            .WithName("Archiving_ListRestores")
            .WithSummary("The restore requests of the archive's Storage, newest first, with the file each is for, its state, when its copy is available until, and an estimated cost (placeholder prices say so).");

    private static async Task<Results<Ok<IReadOnlyList<DeepRestore>>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct, bool activeOnly = true) =>
        (await sender.Send(new GetRestoresQuery(activeOnly), ct)).ToOkResult();
}

/// <summary>DELETE /central/restores/{id}: withdraw a restore that is not ready yet.</summary>
public sealed class CancelRestore : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder central) =>
        central.MapDelete("/restores/{id:guid}", HandleAsync)
            .RequirePermission(ArchivingPermissions.CentralRestore)
            .WithName("Archiving_CancelRestore")
            .WithSummary("Withdraw a restore that is not ready yet. What the provider has already been asked for runs on.");

    private static async Task<Results<NoContent, ProblemHttpResult>> HandleAsync(Guid id, ISender sender, CancellationToken ct) =>
        (await sender.Send(new CancelRestoreCommand(id), ct)).ToNoContentResult();
}

/// <summary>GET /central/costs: the monthly storage cost report.</summary>
public sealed class GetStorageCosts : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder central) =>
        central.MapGet("/costs", HandleAsync)
            .RequirePermission(ArchivingPermissions.CentralRestore, ArchivingPermissions.CentralManage)
            .WithName("Archiving_GetStorageCosts")
            .WithSummary("The monthly cost of the archive's storage, by tenant, unit or collection, as Storage reports it: an estimate from its price table. Prices that are not the tenant's own are placeholders and the report says so; it is never an invoice.");

    private static async Task<Results<Ok<StorageCostReport>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct, string? month = null, string? by = null) =>
        (await sender.Send(new GetStorageCostsQuery(month, by), ct)).ToOkResult();
}
