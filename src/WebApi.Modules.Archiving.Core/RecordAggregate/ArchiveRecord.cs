namespace soft.square.net.WebApi.Modules.Archiving.Core.RecordAggregate;

/// <summary>Where a post stands, as the archive last heard it from Content.</summary>
public enum RecordState
{
    /// <summary>It has a live version.</summary>
    Live,
    /// <summary>Taken down by the desk; its addresses answer "gone".</summary>
    Unpublished,
    /// <summary>Taken down for a legal or editorial reason (a takedown); its addresses answer "gone".</summary>
    TakenDown
}

/// <summary>
/// The archive's entry for one published post: what it is, where it was, its state, and how many snapshots of it the
/// archive keeps (<see cref="ArchiveSnapshot"/>, one per live change). It is filled only from Content's integration
/// events; nothing of a draft is ever in it. Events can arrive more than once and out of order: one whose post
/// <see cref="PostVersion"/> is not newer than the last one applied changes nothing.
/// </summary>
public sealed class ArchiveRecord : AggregateRoot<Guid>, ITenantOwned
{
    public const int PublicIdLength = 64;
    public const int TitleLength = 500;
    public const int KeyLength = 100;
    public const int PathLength = 500;
    public const int ListLength = 1000;
    public const int SearchLength = 2000;

    private ArchiveRecord() { } // EF Core

    public string TenantId { get; set; } = "";
    /// <summary>Content's post id in the tenant.</summary>
    public int PostId { get; private set; }
    public string PublicId { get; private set; } = "";
    public string Title { get; private set; } = "";
    public string PostKind { get; private set; } = "";
    public string PressId { get; private set; } = "";
    public string PrimaryCategoryId { get; private set; } = "";
    /// <summary>The categories, primary first, separated by spaces (ids have none).</summary>
    public string Categories { get; private set; } = "";
    public string? UnitPath { get; private set; }
    /// <summary>The canonical path it had last (kept after a takedown: it is what answers "gone").</summary>
    public string? Permalink { get; private set; }
    /// <summary>Translations, space separated.</summary>
    public string Languages { get; private set; } = "";
    public RecordState State { get; private set; }
    public DateTimeOffset FirstPublishedAt { get; private set; }
    public DateTimeOffset LastPublishedAt { get; private set; }
    /// <summary>When the archive last recorded a change (published, updated, taken down).</summary>
    public DateTimeOffset ChangedAt { get; private set; }
    /// <summary>The post's version in the last event applied.</summary>
    public int PostVersion { get; private set; }
    public int Snapshots { get; private set; }
    /// <summary>Title, categories and path, normalized for search (<see cref="SearchText"/>).</summary>
    public string SearchKey { get; private set; } = "";

    /// <summary>What Content said about the live version (published, or a later change of it).</summary>
    public sealed record Live(int PostId, string PublicId, int Version, string Title, string PostKind, string PressId, string PrimaryCategoryId,
        IReadOnlyList<string> Categories, string? UnitPath, string? Permalink, IReadOnlyList<string> Languages, DateTimeOffset PublishedAt,
        DateTimeOffset UpdatedAt);

    /// <summary>What Content said when the post came down.</summary>
    public sealed record Removal(int PostId, string PublicId, int Version, bool Takedown, string PostKind, string PressId, string PrimaryCategoryId,
        IReadOnlyList<string> Categories, string? UnitPath, string? Permalink, IReadOnlyList<string> Languages, DateTimeOffset At);

    public static ArchiveRecord Start(int postId, string publicId, DateTimeOffset now)
    {
        if (postId <= 0) throw new DomainException("A post id is positive.");
        return new ArchiveRecord { Id = Guid.CreateVersion7(now), PostId = postId, PublicId = Clip(Require(publicId, "public id"), PublicIdLength) };
    }

    /// <summary>Applies a live version; false when the event is not newer than what the record has (nothing changes).</summary>
    public bool Published(Live live, DateTimeOffset now)
    {
        if (!Newer(live.Version)) return false;
        Title = Clip(live.Title, TitleLength);
        File(live.PostKind, live.PressId, live.PrimaryCategoryId, live.Categories, live.UnitPath, live.Permalink, live.Languages);
        if (Snapshots == 0 || live.PublishedAt < FirstPublishedAt) FirstPublishedAt = live.PublishedAt;
        LastPublishedAt = live.UpdatedAt > live.PublishedAt ? live.UpdatedAt : live.PublishedAt;
        State = RecordState.Live;
        Recorded(live.Version, now);
        return true;
    }

    /// <summary>Applies a removal; false when the event is not newer than what the record has.</summary>
    public bool Removed(Removal removal, DateTimeOffset now)
    {
        if (!Newer(removal.Version)) return false;
        File(removal.PostKind, removal.PressId, removal.PrimaryCategoryId, removal.Categories, removal.UnitPath,
            removal.Permalink ?? Permalink, removal.Languages);
        if (Snapshots == 0) FirstPublishedAt = LastPublishedAt = removal.At;
        State = removal.Takedown ? RecordState.TakenDown : RecordState.Unpublished;
        Recorded(removal.Version, now);
        return true;
    }

    private bool Newer(int version) => Snapshots == 0 || version > PostVersion;

    private void File(string postKind, string pressId, string primaryCategoryId, IReadOnlyList<string> categories, string? unitPath,
        string? permalink, IReadOnlyList<string> languages)
    {
        PostKind = Clip(postKind, KeyLength);
        PressId = Clip(pressId, KeyLength);
        PrimaryCategoryId = Clip(primaryCategoryId, KeyLength);
        Categories = Clip(string.Join(' ', categories), ListLength);
        UnitPath = unitPath is null ? null : Clip(unitPath, PathLength);
        Permalink = permalink is null ? null : Clip(permalink, PathLength);
        Languages = Clip(string.Join(' ', languages), KeyLength);
        SearchKey = Clip(SearchText.Normalize($"{Title} {Categories} {Permalink} {PublicId}"), SearchLength);
    }

    private void Recorded(int version, DateTimeOffset now)
    {
        PostVersion = version;
        ChangedAt = now;
        Snapshots++;
    }

    private static string Require(string value, string what) =>
        string.IsNullOrWhiteSpace(value) ? throw new DomainException($"A {what} is required.") : value.Trim();

    private static string Clip(string? value, int length)
    {
        var text = (value ?? "").Trim();
        return text.Length <= length ? text : text[..length];
    }
}
