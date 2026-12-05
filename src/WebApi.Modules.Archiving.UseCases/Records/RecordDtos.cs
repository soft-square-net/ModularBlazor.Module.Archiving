using soft.square.net.WebApi.Modules.Archiving.Core.RecordAggregate;

namespace soft.square.net.WebApi.Modules.Archiving.UseCases.Records;

/// <summary>
/// A post's record. <see cref="Title"/> is the post's working title; <see cref="Headlines"/> its headline in each language
/// it is published in (from the public version last kept), and <see cref="Addresses"/> its site path in each.
/// </summary>
public sealed record RecordDto(Guid Id, int PostId, string PublicId, string Title, string PostKind, string PressId, string PrimaryCategoryId,
    IReadOnlyList<string> Categories, string? UnitPath, string? Permalink, IReadOnlyList<string> Languages, RecordState State,
    DateTimeOffset FirstPublishedAt, DateTimeOffset LastPublishedAt, DateTimeOffset ChangedAt, int Snapshots,
    IReadOnlyDictionary<string, string> Headlines, IReadOnlyList<string> Addresses)
{
    public static RecordDto From(ArchiveRecord r) => new(r.Id, r.PostId, r.PublicId, r.Title, r.PostKind, r.PressId, r.PrimaryCategoryId,
        Split(r.Categories), r.UnitPath, r.Permalink, Split(r.Languages), r.State, r.FirstPublishedAt, r.LastPublishedAt, r.ChangedAt, r.Snapshots,
        r.Headlines(), Split(r.Addresses));

    private static IReadOnlyList<string> Split(string list) => list.Split(' ', StringSplitOptions.RemoveEmptyEntries);
}

public sealed record RecordPage(IReadOnlyList<RecordDto> Records, int Total, int Page, int PageSize);

/// <summary>A snapshot in a list: no texts.</summary>
public sealed record SnapshotSummary(int Number, int PostVersion, string Kind, string Title, DateTimeOffset At, string By, BodyStatus BodyStatus,
    string? BodyHash)
{
    public static SnapshotSummary From(ArchiveSnapshot s) => new(s.Number, s.PostVersion, s.Kind, s.Title, s.At, s.By, s.BodyStatus, s.BodyHash);
}

public sealed record RecordDetail(RecordDto Record, IReadOnlyList<SnapshotSummary> Snapshots);

/// <summary>One snapshot with Content's event and the public version it kept (JSON texts, as they were).</summary>
public sealed record SnapshotDetail(Guid RecordId, SnapshotSummary Snapshot, string Event, string? Body, DateTimeOffset? CapturedAt);
