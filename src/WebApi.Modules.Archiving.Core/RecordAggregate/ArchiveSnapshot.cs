using System.Security.Cryptography;
using System.Text;

namespace soft.square.net.WebApi.Modules.Archiving.Core.RecordAggregate;

/// <summary>What happened to the live version, as a snapshot records it.</summary>
public static class SnapshotKinds
{
    public const string Published = "published";
    public const string Republished = "republished";
    public const string Translations = "translations";
    public const string Filing = "filing";
    public const string Unpublished = "unpublished";
    public const string Takedown = "takedown";

    public static bool IsRemoval(string kind) => kind is Unpublished or Takedown;
}

/// <summary>Whether a snapshot holds the published text.</summary>
public enum BodyStatus
{
    /// <summary>The public version was read from Content and is kept here.</summary>
    Captured,
    /// <summary>Content could not be read when the change arrived (not configured, unreachable, already changed again).</summary>
    Missing,
    /// <summary>A removal: there is no live version to keep; the previous snapshot has the text that came down.</summary>
    None
}

/// <summary>
/// One snapshot of a post, taken when its live version changed: Content's event as it arrived and, for a live
/// version, the public version read from Content right then (<see cref="Body"/>). Never changed, except that a missing
/// body can be captured later (<see cref="Capture"/>) while the record still shows that version. Numbered per record.
/// </summary>
public sealed class ArchiveSnapshot : AggregateRoot<Guid>, ITenantOwned
{
    public const int KindLength = 20;
    public const int ByLength = 128;
    public const int HashLength = 64;

    private ArchiveSnapshot() { } // EF Core

    public string TenantId { get; set; } = "";
    public Guid RecordId { get; private set; }
    public int Number { get; private set; }
    public int PostVersion { get; private set; }
    public string Kind { get; private set; } = "";
    private string? _title = ""; // Oracle stores "" as NULL: read back as ""
    public string Title { get => _title ?? ""; private set => _title = value; }
    public DateTimeOffset At { get; private set; }
    /// <summary>The user who made the change (Content's <c>by</c>): for the newsroom only, never for readers.</summary>
    private string? _by = ""; // Oracle stores "" as NULL: read back as ""
    public string By { get => _by ?? ""; private set => _by = value; }
    /// <summary>Content's event data, as it arrived (JSON).</summary>
    public string Event { get; private set; } = "";
    /// <summary>The public version as Content served it (JSON), when <see cref="BodyStatus"/> is Captured.</summary>
    public string? Body { get; private set; }
    public BodyStatus BodyStatus { get; private set; }
    /// <summary>SHA-256 of <see cref="Body"/> (hex), to show when two snapshots have the same text.</summary>
    public string? BodyHash { get; private set; }
    public DateTimeOffset? CapturedAt { get; private set; }

    public static ArchiveSnapshot Take(ArchiveRecord record, string kind, string title, string by, DateTimeOffset at, string eventJson)
    {
        if (record.Snapshots <= 0) throw new DomainException("Apply the change to the record first.");
        if (string.IsNullOrWhiteSpace(kind) || kind.Length > KindLength) throw new DomainException("A snapshot needs a kind.");
        return new ArchiveSnapshot
        {
            Id = Guid.CreateVersion7(at),
            RecordId = record.Id,
            Number = record.Snapshots,
            PostVersion = record.PostVersion,
            Kind = kind,
            Title = title.Length <= ArchiveRecord.TitleLength ? title : title[..ArchiveRecord.TitleLength],
            By = by.Length <= ByLength ? by : by[..ByLength],
            At = at,
            Event = eventJson,
            BodyStatus = SnapshotKinds.IsRemoval(kind) ? BodyStatus.None : BodyStatus.Missing
        };
    }

    /// <summary>Keeps the public version read from Content; only a live snapshot whose text is still missing takes one.</summary>
    public void Capture(string bodyJson, DateTimeOffset now)
    {
        if (BodyStatus == BodyStatus.None) throw new DomainException("A removal has no text to keep.");
        if (BodyStatus == BodyStatus.Captured) throw new DomainException("This snapshot already keeps its text: a snapshot never changes.");
        if (string.IsNullOrWhiteSpace(bodyJson)) throw new DomainException("There is no text to keep.");
        Body = bodyJson;
        BodyHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(bodyJson)));
        BodyStatus = BodyStatus.Captured;
        CapturedAt = now;
    }
}
