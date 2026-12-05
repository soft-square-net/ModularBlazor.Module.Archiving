using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Modules.Archiving.Core.RecordAggregate;

namespace soft.square.net.WebApi.Modules.Archiving.UseCases.Records;

/// <summary>
/// Search the archive (<c>archiving.view</c>): text in the title, categories, path or public id (Arabic letters
/// normalized), state, publication dates and a category. Most recently changed first.
/// </summary>
public sealed record SearchRecordsQuery(string? Text, RecordState? State, DateTimeOffset? From, DateTimeOffset? To, string? Category,
    int Page = 1, int PageSize = 20) : IQuery<Result<RecordPage>>;

public sealed class SearchRecordsHandler(IArchiveStore store, IOptions<ArchivingOptions> options) : IQueryHandler<SearchRecordsQuery, Result<RecordPage>>
{
    public async ValueTask<Result<RecordPage>> Handle(SearchRecordsQuery query, CancellationToken ct)
    {
        var page = Math.Max(1, query.Page);
        var size = Math.Clamp(query.PageSize, 1, Math.Max(1, options.Value.MaxPageSize));
        var text = SearchText.Normalize(query.Text);
        if (text.Length == 1) return Result<RecordPage>.Invalid(new ValidationError("Search for at least 2 characters."));
        var (records, total) = await store.SearchAsync(new RecordFilter(text.Length == 0 ? null : text, query.State, query.From, query.To,
            string.IsNullOrWhiteSpace(query.Category) ? null : query.Category.Trim(), (page - 1) * size, size), ct);
        return new RecordPage(records.Select(RecordDto.From).ToList(), total, page, size);
    }
}

/// <summary>A record and its snapshots, newest first (<c>archiving.view</c>).</summary>
public sealed record GetRecordQuery(Guid Id) : IQuery<Result<RecordDetail>>;

public sealed class GetRecordHandler(IArchiveStore store) : IQueryHandler<GetRecordQuery, Result<RecordDetail>>
{
    public async ValueTask<Result<RecordDetail>> Handle(GetRecordQuery query, CancellationToken ct)
    {
        var record = await store.RecordAsync(query.Id, ct);
        if (record is null) return Result<RecordDetail>.NotFound("The archive has no such post.");
        var snapshots = await store.SnapshotsAsync(record.Id, ct);
        return new RecordDetail(RecordDto.From(record), snapshots.Select(SnapshotSummary.From).ToList());
    }
}

/// <summary>One snapshot with its texts (<c>archiving.view</c>).</summary>
public sealed record GetSnapshotQuery(Guid RecordId, int Number) : IQuery<Result<SnapshotDetail>>;

public sealed class GetSnapshotHandler(IArchiveStore store) : IQueryHandler<GetSnapshotQuery, Result<SnapshotDetail>>
{
    public async ValueTask<Result<SnapshotDetail>> Handle(GetSnapshotQuery query, CancellationToken ct)
    {
        var snapshot = await store.SnapshotAsync(query.RecordId, query.Number, ct);
        return snapshot is null
            ? Result<SnapshotDetail>.NotFound("The archive has no such snapshot.")
            : Snapshots.Detail(snapshot);
    }
}

/// <summary>
/// Reads a missing text again (<c>archiving.manage</c>): only for the record's latest snapshot, while it is live, since
/// Content serves only the live version; an older snapshot's text is lost for good when it was not read in time.
/// </summary>
public sealed record CaptureSnapshotCommand(Guid RecordId, int Number) : ICommand<Result<SnapshotDetail>>;

public sealed class CaptureSnapshotHandler(IArchiveStore store, IContentReader content, TimeProvider clock) : ICommandHandler<CaptureSnapshotCommand, Result<SnapshotDetail>>
{
    public async ValueTask<Result<SnapshotDetail>> Handle(CaptureSnapshotCommand command, CancellationToken ct)
    {
        var record = await store.RecordAsync(command.RecordId, ct);
        var snapshot = record is null ? null : await store.SnapshotAsync(record.Id, command.Number, ct);
        if (record is null || snapshot is null) return Result<SnapshotDetail>.NotFound("The archive has no such snapshot.");
        if (snapshot.BodyStatus == BodyStatus.Captured) return Snapshots.Detail(snapshot);
        if (snapshot.BodyStatus == BodyStatus.None) return Result<SnapshotDetail>.Invalid(new ValidationError("A removal has no text to keep."));
        if (record.State != RecordState.Live || snapshot.Number != record.Snapshots)
            return Result<SnapshotDetail>.Conflict("Content serves only the live version: only the latest snapshot of a live post can be read again.");
        var body = await content.ReadPublishedAsync(record.PublicId, ct);
        if (string.IsNullOrWhiteSpace(body)) return Result<SnapshotDetail>.Error(new ErrorList(["Content could not be read; try again later."]));
        snapshot.Capture(body, clock.GetUtcNow());
        record.Indexed(PublicVersion.Read(body));
        await store.SaveAsync(ct);
        return Snapshots.Detail(snapshot);
    }
}

internal static class Snapshots
{
    public static SnapshotDetail Detail(ArchiveSnapshot s) => new(s.RecordId, SnapshotSummary.From(s), s.Event, s.Body, s.CapturedAt);
}
