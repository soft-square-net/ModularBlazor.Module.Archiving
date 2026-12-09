using soft.square.net.WebApi.Modules.Archiving.Core.ConnectorAggregate;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Central;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Connector;

namespace soft.square.net.WebApi.Modules.Archiving.Web.Connector;

/// <summary>The files whose deposit state a badge needs.</summary>
public sealed record DepositStatusRequest(IReadOnlyList<Guid> FileIds);

/// <summary>GET /connector/status: where the connector stands and what the caller may do.</summary>
public sealed class Status : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder connector) =>
        connector.MapGet("/status", HandleAsync)
            .RequireAuthorization()
            .WithName("Archiving_GetConnectorStatus")
            .WithSummary("The connector's mode, whether the central archive is set, the deposits by state, flagged copies, and what the caller may do.");

    private static async Task<Results<Ok<ConnectorStatus>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct) =>
        (await sender.Send(new GetConnectorStatusQuery(), ct)).ToOkResult();
}

/// <summary>GET /connector/rules: the deposit rules (the built-in default first when none is saved).</summary>
public sealed class ListRules : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder connector) =>
        connector.MapGet("/rules", HandleAsync)
            .RequirePermission(ArchivingPermissions.CollectionManage, ArchivingPermissions.Deposit)
            .WithName("Archiving_ListDepositRules")
            .WithSummary("The publication's deposit rules: on publish (pinned files; on unless switched off) and folder rules.");

    private static async Task<Results<Ok<IReadOnlyList<RuleDto>>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct) =>
        (await sender.Send(new ListRulesQuery(), ct)).ToOkResult();
}

/// <summary>PUT /connector/rules: save a rule.</summary>
public sealed class SaveRule : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder connector) =>
        connector.MapPut("/rules", HandleAsync)
            .RequirePermission(ArchivingPermissions.CollectionManage)
            .WithName("Archiving_SaveDepositRule")
            .WithSummary("Create or change a deposit rule (an on-publish rule is one per publication; a folder rule names its folder).");

    private static async Task<Results<Ok<RuleDto>, ProblemHttpResult>> HandleAsync(SaveRuleRequest request, ISender sender, CancellationToken ct) =>
        (await sender.Send(new SaveRuleCommand(request), ct)).ToOkResult();
}

/// <summary>DELETE /connector/rules/{id}: remove a rule.</summary>
public sealed class DeleteRule : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder connector) =>
        connector.MapDelete("/rules/{id:guid}", HandleAsync)
            .RequirePermission(ArchivingPermissions.CollectionManage)
            .WithName("Archiving_DeleteDepositRule")
            .WithSummary("Remove a deposit rule (removing the on-publish rule brings back the default).");

    private static async Task<Results<NoContent, ProblemHttpResult>> HandleAsync(Guid id, ISender sender, CancellationToken ct) =>
        (await sender.Send(new DeleteRuleCommand(id), ct)).ToNoContentResult();
}

/// <summary>POST /connector/deposits: deposit files (or folders) by hand.</summary>
public sealed class DepositFiles : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder connector) =>
        connector.MapPost("/deposits", HandleAsync)
            .RequirePermission(ArchivingPermissions.Deposit)
            .WithName("Archiving_DepositFiles")
            .WithSummary("Deposit files to the central archive now, with the caller's own rights on them; a folder stands for its files. Answers per file; a repeat of a file version sends nothing twice.");

    private static async Task<Results<Ok<DepositFilesResult>, ProblemHttpResult>> HandleAsync(DepositFilesRequest request, ISender sender, CancellationToken ct) =>
        (await sender.Send(new DepositFilesCommand(request), ct)).ToOkResult();
}

/// <summary>POST /connector/deposits/send: send what is waiting.</summary>
public sealed class SendDeposits : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder connector) =>
        connector.MapPost("/deposits/send", HandleAsync)
            .RequirePermission(ArchivingPermissions.Deposit)
            .WithName("Archiving_SendPendingDeposits")
            .WithSummary("Send the waiting deposits (queued by a rule, or not accepted yet) with the caller's own sign-in; includeRefused tries the refused ones again.");

    private static async Task<Results<Ok<DepositFilesResult>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct, bool includeRefused = false, int take = 20) =>
        (await sender.Send(new SendPendingCommand(includeRefused, take), ct)).ToOkResult();
}

/// <summary>GET /connector/deposits: the publication's deposits.</summary>
public sealed class ListDeposits : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder connector) =>
        connector.MapGet("/deposits", HandleAsync)
            .RequirePermission(ArchivingPermissions.Deposit, ArchivingPermissions.Browse, ArchivingPermissions.CollectionManage)
            .WithName("Archiving_ListDeposits")
            .WithSummary("The publication's deposits to the central archive, newest first, with their state and why one is waiting or refused.");

    private static async Task<Results<Ok<SentDepositPage>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct, SentState? state = null, int page = 1, int pageSize = 50) =>
        (await sender.Send(new ListDepositsQuery(state, page, pageSize), ct)).ToOkResult();
}

/// <summary>POST /connector/deposits/status: the deposit state of files (the Explorer's badge).</summary>
public sealed class GetDepositStatus : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder connector) =>
        connector.MapPost("/deposits/status", HandleAsync)
            .RequirePermission(ArchivingPermissions.Deposit, ArchivingPermissions.Browse, ArchivingPermissions.CollectionManage)
            .WithName("Archiving_GetDepositStatus")
            .WithSummary("Per file, its latest deposited version and that deposit's state (files never deposited are not listed).");

    private static async Task<Results<Ok<IReadOnlyList<FileDepositStatus>>, ProblemHttpResult>> HandleAsync(DepositStatusRequest request, ISender sender, CancellationToken ct) =>
        (await sender.Send(new GetDepositStatusQuery(request.FileIds), ct)).ToOkResult();
}

/// <summary>GET /connector/log: who in the publication deposited, took or used what.</summary>
public sealed class GetLog : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder connector) =>
        connector.MapGet("/log", HandleAsync)
            .RequirePermission(ArchivingPermissions.CollectionManage)
            .WithName("Archiving_GetConnectorLog")
            .WithSummary("The publication's own log of deposits, downloads and files used in posts, newest first (with the person acting when impersonated).");

    private static async Task<Results<Ok<ConnectorLogPage>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct, int page = 1, int pageSize = 50) =>
        (await sender.Send(new GetConnectorLogQuery(page, pageSize), ct)).ToOkResult();
}

/// <summary>GET /connector/archive/collections: the collections of the central archive this publication may see.</summary>
public sealed class BrowseCollections : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder connector) =>
        connector.MapGet("/archive/collections", HandleAsync)
            .RequirePermission(ArchivingPermissions.Browse)
            .WithName("Archiving_BrowseCollections")
            .WithSummary("The central archive's collections that hold files open to this publication (the folders of the Explorer's Central archive place).");

    private static async Task<Results<Ok<IReadOnlyList<BrowseCollection>>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct) =>
        (await sender.Send(new BrowseCollectionsQuery(), ct)).ToOkResult();
}

/// <summary>GET /connector/archive/catalog: search the central catalogue.</summary>
public sealed class BrowseCatalog : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder connector) =>
        connector.MapGet("/archive/catalog", HandleAsync)
            .RequirePermission(ArchivingPermissions.Browse)
            .WithName("Archiving_BrowseCatalog")
            .WithSummary("Files in the central archive that are open to this publication, newest deposit first.");

    private static async Task<Results<Ok<AssetPage>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct, string? text = null, Guid? collection = null,
        string? licence = null, string? contentType = null, string? language = null, int page = 1, int pageSize = 50) =>
        (await sender.Send(new BrowseCatalogQuery(text, collection, licence, contentType, language, page, pageSize), ct)).ToOkResult();
}

/// <summary>GET /connector/archive/assets/{id}: one central file.</summary>
public sealed class BrowseAsset : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder connector) =>
        connector.MapGet("/archive/assets/{id:guid}", HandleAsync)
            .RequirePermission(ArchivingPermissions.Browse)
            .WithName("Archiving_BrowseAsset")
            .WithSummary("A central file with its provenance, texts, keywords and links, and whether this caller may download the original.");

    private static async Task<Results<Ok<AssetDetail>, ProblemHttpResult>> HandleAsync(Guid id, ISender sender, CancellationToken ct) =>
        (await sender.Send(new BrowseAssetQuery(id), ct)).ToOkResult();
}

/// <summary>POST /connector/archive/assets/{id}/download: a download link.</summary>
public sealed class DownloadAsset : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder connector) =>
        connector.MapPost("/archive/assets/{id:guid}/download", HandleAsync)
            .RequirePermission(ArchivingPermissions.Download)
            .WithName("Archiving_DownloadAsset")
            .WithSummary("A short-lived presigned link to the original of a central file open to this publication. Allowed while acting as another user; both logs name the actor.");

    private static async Task<Results<Ok<DownloadGrant>, ProblemHttpResult>> HandleAsync(Guid id, ISender sender, CancellationToken ct) =>
        (await sender.Send(new DownloadAssetCommand(id), ct)).ToOkResult();
}

/// <summary>POST /connector/archive/assets/{id}/use: copy a central file into this publication's Storage.</summary>
public sealed class UseInPost : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder connector) =>
        connector.MapPost("/archive/assets/{id:guid}/use", HandleAsync)
            .RequirePermission(ArchivingPermissions.Download)
            .WithName("Archiving_UseInPost")
            .WithSummary("Use in a post: copy the file into a folder of this publication's own Storage (checked by size and SHA-256), keeping its provenance. The post then points at its own copy.");

    private static async Task<Results<Ok<CopyDto>, ProblemHttpResult>> HandleAsync(Guid id, UseInPostRequest request, ISender sender, CancellationToken ct) =>
        (await sender.Send(new UseInPostCommand(id, request), ct)).ToOkResult();
}

/// <summary>GET /connector/copies: the files taken from the central archive.</summary>
public sealed class ListCopies : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder connector) =>
        connector.MapGet("/copies", HandleAsync)
            .RequirePermission(ArchivingPermissions.Download, ArchivingPermissions.Browse, ArchivingPermissions.CollectionManage)
            .WithName("Archiving_ListCopies")
            .WithSummary("Files copied from the central archive into this publication's Storage; the flagged ones (their source was withdrawn) first.");

    private static async Task<Results<Ok<IReadOnlyList<CopyDto>>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct, bool flaggedOnly = false) =>
        (await sender.Send(new ListCopiesQuery(flaggedOnly), ct)).ToOkResult();
}

/// <summary>POST /connector/copies/check: finish imports and flag copies whose source was withdrawn.</summary>
public sealed class CheckCopies : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder connector) =>
        connector.MapPost("/copies/check", HandleAsync)
            .RequirePermission(ArchivingPermissions.Download, ArchivingPermissions.CollectionManage)
            .WithName("Archiving_CheckCopies")
            .WithSummary("Bring the copies up to date: finished imports, and a flag on each copy whose central file was withdrawn (never removed or changed by itself).");

    private static async Task<Results<Ok<IReadOnlyList<CopyDto>>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct) =>
        (await sender.Send(new CheckCopiesCommand(), ct)).ToOkResult();
}

/// <summary>POST /connector/copies/{id}/dismiss: the owner keeps a flagged copy.</summary>
public sealed class DismissCopy : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder connector) =>
        connector.MapPost("/copies/{id:guid}/dismiss", HandleAsync)
            .RequirePermission(ArchivingPermissions.CollectionManage)
            .WithName("Archiving_DismissCopy")
            .WithSummary("The owner looked at a flagged copy and keeps it; it is not flagged again.");

    private static async Task<Results<Ok<CopyDto>, ProblemHttpResult>> HandleAsync(Guid id, ISender sender, CancellationToken ct) =>
        (await sender.Send(new DismissCopyCommand(id), ct)).ToOkResult();
}

/// <summary>GET /connector/backfill: the running or paused backfill, else the latest one (state None when there never was one).</summary>
public sealed class GetBackfill : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder connector) =>
        connector.MapGet("/backfill", HandleAsync)
            .RequirePermission(ArchivingPermissions.CollectionManage, ArchivingPermissions.Deposit)
            .WithName("Archiving_GetBackfill")
            .WithSummary("The move of the publication's existing archive to the central archive: its state, cursor and counts.");

    private static async Task<Results<Ok<BackfillDto>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct) =>
        (await sender.Send(new GetBackfillQuery(), ct)).ToOkResult();
}

/// <summary>POST /connector/backfill: start moving the existing archive.</summary>
public sealed class StartBackfill : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder connector) =>
        connector.MapPost("/backfill", HandleAsync)
            .RequirePermission(ArchivingPermissions.CollectionManage)
            .WithName("Archiving_StartBackfill")
            .WithSummary("Start a backfill: every live post's pinned files (and, when asked, the folder rules' files) are deposited, resumable and without repeats. One at a time.");

    private static async Task<Results<Ok<BackfillDto>, ProblemHttpResult>> HandleAsync(StartBackfillRequest request, ISender sender, CancellationToken ct) =>
        (await sender.Send(new StartBackfillCommand(request), ct)).ToOkResult();
}

/// <summary>POST /connector/backfill/run: do steps of the running backfill now.</summary>
public sealed class RunBackfill : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder connector) =>
        connector.MapPost("/backfill/run", HandleAsync)
            .RequirePermission(ArchivingPermissions.CollectionManage)
            .WithName("Archiving_RunBackfill")
            .WithSummary("Do up to `steps` steps (default 1, at most 20) of the running backfill with the caller's own sign-in; call again until the state is Completed.");

    private static async Task<Results<Ok<BackfillDto>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct, int steps = 1) =>
        (await sender.Send(new RunBackfillCommand(steps), ct)).ToOkResult();
}

/// <summary>POST /connector/backfill/{action}: pause, resume or cancel.</summary>
public sealed class ControlBackfill : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder connector) =>
        connector.MapPost("/backfill/{action}", HandleAsync)
            .RequirePermission(ArchivingPermissions.CollectionManage)
            .WithName("Archiving_ControlBackfill")
            .WithSummary("Pause, resume or cancel the active backfill (action: pause, resume or cancel).");

    private static async Task<Results<Ok<BackfillDto>, ProblemHttpResult>> HandleAsync(string action, ISender sender, CancellationToken ct)
    {
        if (!Enum.TryParse<BackfillControl>(action, ignoreCase: true, out var control))
            return TypedResults.Problem("The action is pause, resume or cancel.", statusCode: StatusCodes.Status400BadRequest);
        return (await sender.Send(new ControlBackfillCommand(control), ct)).ToOkResult();
    }
}
