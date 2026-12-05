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
    private string? _title = ""; // Oracle stores "" as NULL: read back as ""
    public string Title { get => _title ?? ""; private set => _title = value; }
    private string? _postKind = ""; // Oracle stores "" as NULL: read back as ""
    public string PostKind { get => _postKind ?? ""; private set => _postKind = value; }
    private string? _pressId = ""; // Oracle stores "" as NULL: read back as ""
    public string PressId { get => _pressId ?? ""; private set => _pressId = value; }
    private string? _primaryCategoryId = ""; // Oracle stores "" as NULL: read back as ""
    public string PrimaryCategoryId { get => _primaryCategoryId ?? ""; private set => _primaryCategoryId = value; }
    /// <summary>The categories, primary first, separated by spaces (ids have none).</summary>
    private string? _categories = ""; // Oracle stores "" as NULL: read back as ""
    public string Categories { get => _categories ?? ""; private set => _categories = value; }
    public string? UnitPath { get; private set; }
    /// <summary>The canonical path it had last (kept after a takedown: it is what answers "gone").</summary>
    public string? Permalink { get; private set; }
    /// <summary>Its languages, space separated: its own and its translations.</summary>
    private string? _languages = ""; // Oracle stores "" as NULL: read back as ""
    public string Languages { get => _languages ?? ""; private set => _languages = value; }
    /// <summary>
    /// Each language's headline and summary from the public version last kept, one line per language:
    /// <c>language TAB headline TAB summary</c> (<see cref="Headlines"/>). Searched with the rest.
    /// </summary>
    private string? _texts = ""; // Oracle stores "" as NULL: read back as ""
    public string Texts { get => _texts ?? ""; private set => _texts = value; }
    /// <summary>Its site path in each language (<c>/ar/news/...</c>), space separated, from the public version last kept.</summary>
    private string? _addresses = ""; // Oracle stores "" as NULL: read back as ""
    public string Addresses { get => _addresses ?? ""; private set => _addresses = value; }
    public RecordState State { get; private set; }
    public DateTimeOffset FirstPublishedAt { get; private set; }
    public DateTimeOffset LastPublishedAt { get; private set; }
    /// <summary>When the archive last recorded a change (published, updated, taken down).</summary>
    public DateTimeOffset ChangedAt { get; private set; }
    /// <summary>The post's version in the last event applied.</summary>
    public int PostVersion { get; private set; }
    public int Snapshots { get; private set; }
    /// <summary>Title, each language's headline and summary, categories and paths, normalized for search (<see cref="SearchText"/>).</summary>
    private string? _searchKey = ""; // Oracle stores "" as NULL: read back as ""
    public string SearchKey { get => _searchKey ?? ""; private set => _searchKey = value; }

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

    /// <summary>
    /// Takes in what a kept public version says (<see cref="PublicVersion"/>): every language's headline and summary, so
    /// the post is found by its Arabic headline as well as by its working title, its languages and its addresses.
    /// A version that says nothing changes nothing.
    /// </summary>
    public void Indexed(PublicVersion version)
    {
        if (version.IsEmpty) return;
        if (version.Languages.Count > 0) Languages = Clip(string.Join(' ', version.Languages), KeyLength);
        if (version.Texts.Count > 0)
            Texts = Clip(string.Join('\n', version.Texts.Select(t => $"{Line(t.Language)}\t{Line(t.Headline)}\t{Line(t.Summary)}")), SearchLength);
        if (version.Addresses.Count > 0) Addresses = Clip(string.Join(' ', version.Addresses), ListLength);
        Rekey();
    }

    /// <summary>Each language's headline (<see cref="Texts"/>), by language.</summary>
    public IReadOnlyDictionary<string, string> Headlines() =>
        Texts.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Split('\t'))
            .Where(parts => parts.Length >= 2 && parts[1].Length > 0)
            .GroupBy(parts => parts[0])
            .ToDictionary(g => g.Key, g => g.First()[1]);

    private void Rekey() =>
        SearchKey = Clip(SearchText.Normalize($"{Title} {Texts.Replace('\t', ' ')} {Categories} {Permalink} {Addresses} {PublicId}"), SearchLength);

    private static string Line(string? text) => (text ?? "").Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' ').Trim();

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
        // Content's events name the translations only; the post's own language comes from its public version (Indexed),
        // so what is known is kept.
        Languages = Clip(string.Join(' ', Languages.Split(' ', StringSplitOptions.RemoveEmptyEntries).Concat(languages)
            .Distinct(StringComparer.OrdinalIgnoreCase)), KeyLength);
        Rekey();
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
