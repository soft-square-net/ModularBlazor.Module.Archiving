using soft.square.net.WebApi.Modules.Archiving.Core.RecordAggregate;

namespace soft.square.net.WebApi.Modules.Archiving.UseCases.Records;

/// <summary>A search of the archive: every part optional; the text is matched after <see cref="SearchText.Normalize"/>.</summary>
public sealed record RecordFilter(string? Text, RecordState? State, DateTimeOffset? PublishedFrom, DateTimeOffset? PublishedTo, string? Category,
    int Skip, int Take);

/// <summary>
/// The archive's data for the use cases (the current tenant's database) and its unit of work. Integration event
/// handlers only stage changes: the platform saves them with the inbox row.
/// </summary>
public interface IArchiveStore
{
    Task<ArchiveRecord?> RecordByPostAsync(int postId, CancellationToken ct);

    Task<ArchiveRecord?> RecordAsync(Guid id, CancellationToken ct);

    /// <summary>The live records of posts after <paramref name="afterPostId"/>, by post id: the backfill's walk.</summary>
    Task<IReadOnlyList<ArchiveRecord>> LiveRecordsAfterAsync(int afterPostId, int take, CancellationToken ct);

    /// <summary>A page of records, the most recently changed first, and how many match.</summary>
    Task<(IReadOnlyList<ArchiveRecord> Records, int Total)> SearchAsync(RecordFilter filter, CancellationToken ct);

    /// <summary>A record's snapshots, newest first (without their texts).</summary>
    Task<IReadOnlyList<ArchiveSnapshot>> SnapshotsAsync(Guid recordId, CancellationToken ct);

    Task<ArchiveSnapshot?> SnapshotAsync(Guid recordId, int number, CancellationToken ct);

    void Add<T>(T entity) where T : class;

    Task SaveAsync(CancellationToken ct);
}

/// <summary>Reads the public version of a post from Content (through the gateway), as readers get it.</summary>
public interface IContentReader
{
    /// <summary>
    /// The public version in every language it is published in, as JSON keyed by language, the post's own first
    /// (<c>{"en": {...}, "ar": {...}}</c>, read by <see cref="Core.RecordAggregate.PublicVersion"/>); null when it is gone,
    /// Content is not configured or cannot be reached.
    /// </summary>
    Task<string?> ReadPublishedAsync(string publicId, CancellationToken ct);
}
