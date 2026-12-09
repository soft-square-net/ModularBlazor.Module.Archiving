using soft.square.net.WebApi.Modules.Archiving.UseCases.Central;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Search;

namespace soft.square.net.WebApi.Modules.Archiving.Web.Central;

/// <summary>Which language the assistant writes keywords in (default Arabic).</summary>
public sealed record DescribeRequest(string? Culture);

/// <summary>What a curator picked of a suggestion: the texts to fill and the keyword names to add.</summary>
public sealed record AcceptRequest(IReadOnlyList<AcceptedText>? Texts, IReadOnlyList<NamedConcept>? Keywords);

/// <summary>POST /central/search/reindex: one step of a rebuild of the search index.</summary>
public sealed class ReindexAssets : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder central) =>
        central.MapPost("/search/reindex", HandleAsync)
            .RequirePermission(ArchivingPermissions.CentralManage)
            .WithName("Archiving_ReindexAssets")
            .WithSummary("Rebuild the search index one batch at a time: call without a cursor (it drops and makes the index again), then again with the answer's next cursor until it is null. The catalogue is searched in SQL meanwhile. 503 when no index is configured.");

    private static async Task<Results<Ok<ReindexResult>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct, int? after = null) =>
        (await sender.Send(new ReindexAssetsCommand(after), ct)).ToOkResult();
}

/// <summary>POST /central/assets/{id}/describe: ask the assistant to describe a stored file.</summary>
public sealed class StartDescribe : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder central) =>
        central.MapPost("/assets/{id:guid}/describe", HandleAsync)
            .RequirePermission(ArchivingPermissions.CentralCurate, ArchivingPermissions.CentralManage)
            .WithName("Archiving_StartDescribe")
            .WithSummary("Start the Ai module's describe job for a stored file, as the curator (needs ai.use). Nothing is changed: read the job's suggestion, then accept what you pick.");

    private static async Task<Results<Ok<DescribeStarted>, ProblemHttpResult>> HandleAsync(Guid id, DescribeRequest? request, ISender sender, CancellationToken ct) =>
        (await sender.Send(new StartDescribeCommand(id, request?.Culture), ct)).ToOkResult();
}

/// <summary>GET /central/assets/{id}/describe/{jobId}: the suggestion of a describe job.</summary>
public sealed class GetDescribe : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder central) =>
        central.MapGet("/assets/{id:guid}/describe/{jobId}", HandleAsync)
            .RequirePermission(ArchivingPermissions.CentralCurate, ArchivingPermissions.CentralManage)
            .WithName("Archiving_GetDescribe")
            .WithSummary("The job's status (running, done, failed) and, when done, the suggested titles and descriptions for empty fields and keyword names with the archive's key when it has one. A suggestion only.");

    private static async Task<Results<Ok<DescribeSuggestion>, ProblemHttpResult>> HandleAsync(Guid id, string jobId, ISender sender, CancellationToken ct) =>
        (await sender.Send(new GetDescribeQuery(id, jobId), ct)).ToOkResult();
}

/// <summary>POST /central/assets/{id}/describe/accept: apply the suggestions the curator picked.</summary>
public sealed class AcceptSuggestion : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder central) =>
        central.MapPost("/assets/{id:guid}/describe/accept", HandleAsync)
            .RequirePermission(ArchivingPermissions.CentralCurate, ArchivingPermissions.CentralManage)
            .WithName("Archiving_AcceptSuggestion")
            .WithSummary("Apply the picked texts and keywords. Only gaps are filled (a text the file has is never overwritten); new keyword names make archive keys flagged for curation.");

    private static async Task<Results<Ok<AssetDetail>, ProblemHttpResult>> HandleAsync(Guid id, AcceptRequest request, ISender sender, CancellationToken ct) =>
        (await sender.Send(new AcceptSuggestionCommand(id, request.Texts, request.Keywords), ct)).ToOkResult();
}
