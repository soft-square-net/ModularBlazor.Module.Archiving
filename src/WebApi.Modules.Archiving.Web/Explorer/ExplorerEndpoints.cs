using Microsoft.AspNetCore.Http.HttpResults;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Explorer;

namespace soft.square.net.WebApi.Modules.Archiving.Web.Explorer;

/// <summary>
/// The Files explorer's "Central archive" place (Storage's place contract, "Places from other modules"): four endpoints under
/// <c>/api/archiving/explorer</c>, all over <see cref="CentralPlace"/>, which asks the connector's own use cases (so the centre's trimming
/// and the caller's <c>archiving.*</c> permissions decide). Not in the OpenAPI document: the explorer's contract is the README's, not a client's.
/// </summary>
internal static class ExplorerLanguage
{
    public static string Of(HttpRequest request) => PlaceTexts.LanguageOf(request.Headers.AcceptLanguage.ToString());
}

/// <summary>GET /explorer/place: the place, or 404 when this publication has none (not a Connector, no archive to read, no right to browse).</summary>
public sealed class ExplorerPlace : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder explorer) =>
        explorer.MapGet("/place", HandleAsync).RequirePermission(ArchivingPermissions.Browse).ExcludeFromDescription().WithName("Archiving_ExplorerPlace");

    private static async Task<Results<Ok<PlaceInfoDto>, NotFound, ProblemHttpResult>> HandleAsync(CentralPlace place, HttpRequest request, CancellationToken ct)
    {
        var result = await place.PlaceAsync(ExplorerLanguage.Of(request), ct);
        if (!result.IsSuccess) return result.ToProblem(ExplorerLanguage.Of(request));
        return result.Value is { } info ? TypedResults.Ok(info) : TypedResults.NotFound();
    }
}

/// <summary>GET /explorer/list?folderId=&amp;search=: the collections, one collection's files, or a catalogue search.</summary>
public sealed class ExplorerList : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder explorer) =>
        explorer.MapGet("/list", HandleAsync).RequirePermission(ArchivingPermissions.Browse).ExcludeFromDescription().WithName("Archiving_ExplorerList");

    private static async Task<Results<Ok<PlaceListingDto>, ProblemHttpResult>> HandleAsync(CentralPlace place, HttpRequest request, CancellationToken ct,
        string? folderId = null, string? search = null) =>
        (await place.ListAsync(folderId, search, ExplorerLanguage.Of(request), ct)).ToOkResult(ExplorerLanguage.Of(request));
}

/// <summary>GET /explorer/children?folderId=: the folder tree.</summary>
public sealed class ExplorerChildren : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder explorer) =>
        explorer.MapGet("/children", HandleAsync).RequirePermission(ArchivingPermissions.Browse).ExcludeFromDescription().WithName("Archiving_ExplorerChildren");

    private static async Task<Results<Ok<IReadOnlyList<PlaceNodeDto>>, ProblemHttpResult>> HandleAsync(CentralPlace place, CancellationToken ct, string? folderId = null) =>
        (await place.ChildrenAsync(folderId, ct)).ToOkResult();
}

/// <summary>POST /explorer/command: a menu command on the selected files.</summary>
public sealed class ExplorerCommand : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder explorer) =>
        explorer.MapPost("/command", HandleAsync).RequirePermission(ArchivingPermissions.Browse).ExcludeFromDescription().WithName("Archiving_ExplorerCommand");

    private static async Task<Results<Ok<PlaceCommandResultDto>, ProblemHttpResult>> HandleAsync(PlaceCommandRequestDto body, CentralPlace place, HttpRequest request, CancellationToken ct) =>
        (await place.CommandAsync(body, ExplorerLanguage.Of(request), ct)).ToOkResult(ExplorerLanguage.Of(request));
}
