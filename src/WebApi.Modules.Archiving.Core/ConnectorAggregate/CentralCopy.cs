namespace soft.square.net.WebApi.Modules.Archiving.Core.ConnectorAggregate;

public enum CopyState
{
    /// <summary>The copy into this publication's own Storage is running.</summary>
    Importing,
    /// <summary>The file is in this publication's Storage (<see cref="CentralCopy.LocalItemId"/>).</summary>
    Done,
    Failed
}

/// <summary>
/// "Use in a post" (D13a): a file taken from the central archive into this publication's own Storage, as a new file the post
/// can point at. Its provenance is kept here (the central asset, who took it, when). When the central unit withdraws the
/// asset the copy is <see cref="Flagged"/> for the owner to decide (D13b): it is never removed or changed by itself.
/// </summary>
public sealed class CentralCopy : AggregateRoot<Guid>, ITenantOwned
{
    public const int NameLength = 300;
    public const int PersonLength = 128;
    public const int ReasonLength = 1000;

    private CentralCopy() { } // EF Core

    /// <summary>The publication's tenant.</summary>
    public string TenantId { get; set; } = "";
    public Guid AssetId { get; private set; }
    public Guid? CollectionId { get; private set; }
    public string FileName { get; private set; } = "";
    /// <summary>The Storage import job in this tenant.</summary>
    public Guid? ImportId { get; private set; }
    /// <summary>The new file in this publication's Storage, once imported.</summary>
    public Guid? LocalItemId { get; private set; }
    public Guid? FolderId { get; private set; }
    public int? PostId { get; private set; }
    public CopyState State { get; private set; }
    public string? Failure { get; private set; }
    /// <summary>The central asset was withdrawn (or no longer open to this publication): the owner should look at the copy.</summary>
    public bool Flagged { get; private set; }
    public string? FlagReason { get; private set; }
    public DateTimeOffset? FlaggedAt { get; private set; }
    /// <summary>The owner looked at the flag and keeps the copy: it is not flagged again.</summary>
    public bool Reviewed { get; private set; }
    public string CreatedBy { get; private set; } = "";
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset CheckedAt { get; private set; }

    public static CentralCopy Start(Guid assetId, Guid? collectionId, string fileName, Guid folderId, int? postId, string createdBy, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(now),
        AssetId = assetId,
        CollectionId = collectionId,
        FileName = Clip(fileName, NameLength) ?? assetId.ToString("N"),
        FolderId = folderId,
        PostId = postId,
        State = CopyState.Importing,
        CreatedBy = Clip(createdBy, PersonLength) ?? "unknown",
        CreatedAt = now,
        CheckedAt = now
    };

    public void ImportStarted(Guid importId, DateTimeOffset now)
    {
        ImportId = importId;
        CheckedAt = now;
    }

    public void Imported(Guid itemId, DateTimeOffset now)
    {
        LocalItemId = itemId;
        State = CopyState.Done;
        Failure = null;
        CheckedAt = now;
    }

    public void Failed(string reason, DateTimeOffset now)
    {
        State = CopyState.Failed;
        Failure = Clip(reason, ReasonLength);
        CheckedAt = now;
    }

    /// <summary>The central asset was withdrawn: flag the copy (once; the first reason stays).</summary>
    public bool Flag(string reason, DateTimeOffset now)
    {
        CheckedAt = now;
        if (Flagged || Reviewed) return false;
        Flagged = true;
        FlagReason = Clip(reason, ReasonLength);
        FlaggedAt = now;
        return true;
    }

    /// <summary>The owner looked at the copy and keeps it.</summary>
    public void Dismiss(DateTimeOffset now)
    {
        Flagged = false;
        Reviewed = true;
        CheckedAt = now;
    }

    private static string? Clip(string? value, int length)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var text = value.Trim();
        return text.Length <= length ? text : text[..length];
    }
}
