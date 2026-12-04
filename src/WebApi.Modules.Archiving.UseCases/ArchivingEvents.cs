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

    public static IReadOnlyList<string> Subscriptions { get; } = [PostPublished, PostUpdated, PostUnpublished];
}

/// <summary>The archive's copy of Content's <c>PostPublication</c> (published and updated).</summary>
public sealed record PostPublicationData(int PostId, string PublicId, int Version, string Change, string PostKind, string Title,
    string PressId, string PrimaryCategoryId, IReadOnlyList<string>? Categories, Guid? UnitId, string? UnitPath, string PublicPath,
    string? Permalink, IReadOnlyList<string>? Languages, DateTimeOffset PublishedAt, DateTimeOffset UpdatedAt, string By);

/// <summary>The archive's copy of Content's <c>PostUnpublished</c>.</summary>
public sealed record PostUnpublishedData(int PostId, string PublicId, int Version, string Reason, string PostKind, string PressId,
    string PrimaryCategoryId, IReadOnlyList<string>? Categories, Guid? UnitId, string? UnitPath, string PublicPath, string? Permalink,
    IReadOnlyList<string>? Languages, DateTimeOffset At, string By);
