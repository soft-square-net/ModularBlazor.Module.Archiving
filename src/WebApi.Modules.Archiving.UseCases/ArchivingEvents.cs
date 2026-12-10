namespace soft.square.net.WebApi.Modules.Archiving.UseCases;

/// <summary>
/// The integration events the archive handles: Content's events about the live version of a post. Each is listed in
/// the manifest (<see cref="Subscriptions"/>, so the host binds the module's queue at install) and in
/// <c>ServiceConfigs</c> (the handler). The data records below are the archive's own copies of Content's: only the
/// fields it reads, so Content can add fields freely.
/// </summary>
public static class ArchivingEvents
{
    public const string PostPublished = "content.post-published.v1";
    public const string PostUpdated = "content.post-updated.v1";
    public const string PostUnpublished = "content.post-unpublished.v1";

    /// <summary>Storage's event for a created file (its first version): a folder rule of the connector reacts to it as it does to a new version.</summary>
    public const string FileCreated = "storage.file-created.v1";

    /// <summary>Storage's event for a new file version: a folder rule of the connector reacts to it.</summary>
    public const string FileVersioned = "storage.file-versioned.v1";

    /// <summary>Storage's takedown pair: a file this publication deposited was withdrawn or reinstated, and the central archive must hear of it (A8).</summary>
    public const string FileWithdrawn = "storage.file-withdrawn.v1";
    public const string FileReinstated = "storage.file-reinstated.v1";

    public static IReadOnlyList<string> Subscriptions { get; } = [PostPublished, PostUpdated, PostUnpublished, FileCreated, FileVersioned, FileWithdrawn, FileReinstated];

    /// <summary>The events the post archive (<c>ContentPostHandler</c>) handles.</summary>
    public static IReadOnlyList<string> PostEvents { get; } = [PostPublished, PostUpdated, PostUnpublished];
}

/// <summary>The archive's copy of Content's <c>PostPublication</c> (published and updated).</summary>
public sealed record PostPublicationData(int PostId, string PublicId, int Version, string Change, string PostKind, string Title,
    string PressId, string PrimaryCategoryId, IReadOnlyList<string>? Categories, Guid? UnitId, string? UnitPath, string PublicPath,
    string? Permalink, IReadOnlyList<string>? Languages, DateTimeOffset PublishedAt, DateTimeOffset UpdatedAt, string By);

/// <summary>The archive's copy of Content's <c>PostUnpublished</c>.</summary>
public sealed record PostUnpublishedData(int PostId, string PublicId, int Version, string Reason, string PostKind, string PressId,
    string PrimaryCategoryId, IReadOnlyList<string>? Categories, Guid? UnitId, string? UnitPath, string PublicPath, string? Permalink,
    IReadOnlyList<string>? Languages, DateTimeOffset At, string By);

/// <summary>The archive's copy of Storage's <c>StorageItemChanged</c>: only what a folder rule reads.</summary>
public sealed record StorageFileData(string Change, Guid ItemId, string Kind, string Name, Guid? ParentId, int? FileVersion, string By, DateTimeOffset At, string? Detail);
