using soft.square.net.WebApi.Modules.Archiving.Core.RecordAggregate;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Records;

namespace soft.square.net.WebApi.Modules.Archiving.Web.Records;

/// <summary>GET /records: search the archive of published posts.</summary>
public sealed class Search : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder records) =>
        records.MapGet("", HandleAsync)
            .RequirePermission(ArchivingPermissions.View, ArchivingPermissions.Manage)
            .WithName("Archiving_SearchRecords")
            .WithSummary("Archived posts, the most recently changed first: text in the title, categories, path or public id (Arabic letters normalized), state, publication dates, category.");

    private static async Task<Results<Ok<RecordPage>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct, string? text = null,
        RecordState? state = null, DateTimeOffset? from = null, DateTimeOffset? to = null, string? category = null, int page = 1, int pageSize = 20) =>
        (await sender.Send(new SearchRecordsQuery(text, state, from, to, category, page, pageSize), ct)).ToOkResult();
}

/// <summary>GET /records/{id}: a record and its snapshots.</summary>
public sealed class GetById : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder records) =>
        records.MapGet("/{id:guid}", HandleAsync)
            .RequirePermission(ArchivingPermissions.View, ArchivingPermissions.Manage)
            .WithName("Archiving_GetRecord")
            .WithSummary("An archived post and its snapshots, newest first (without their texts).");

    private static async Task<Results<Ok<RecordDetail>, ProblemHttpResult>> HandleAsync(Guid id, ISender sender, CancellationToken ct) =>
        (await sender.Send(new GetRecordQuery(id), ct)).ToOkResult();
}

/// <summary>GET /records/{id}/snapshots/{number}: one snapshot with its texts.</summary>
public sealed class GetSnapshot : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder records) =>
        records.MapGet("/{id:guid}/snapshots/{number:int}", HandleAsync)
            .RequirePermission(ArchivingPermissions.View, ArchivingPermissions.Manage)
            .WithName("Archiving_GetSnapshot")
            .WithSummary("One snapshot: Content's event as it arrived and the public version it kept (JSON).");

    private static async Task<Results<Ok<SnapshotDetail>, ProblemHttpResult>> HandleAsync(Guid id, int number, ISender sender, CancellationToken ct) =>
        (await sender.Send(new GetSnapshotQuery(id, number), ct)).ToOkResult();
}

/// <summary>POST /records/{id}/snapshots/{number}/capture: read a missing text again.</summary>
public sealed class Capture : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder records) =>
        records.MapPost("/{id:guid}/snapshots/{number:int}/capture", HandleAsync)
            .RequirePermission(ArchivingPermissions.Manage)
            .WithName("Archiving_CaptureSnapshot")
            .WithSummary("Read a missing text from Content again: only the latest snapshot of a live post (Content serves only the live version).");

    private static async Task<Results<Ok<SnapshotDetail>, ProblemHttpResult>> HandleAsync(Guid id, int number, ISender sender, CancellationToken ct) =>
        (await sender.Send(new CaptureSnapshotCommand(id, number), ct)).ToOkResult();
}
