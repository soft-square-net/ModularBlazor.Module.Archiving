namespace soft.square.net.WebApi.Modules.Archiving.Core.RetentionAggregate;

/// <summary>
/// A legal hold on a central file, placed by the central unit's legal officer (<c>archiving.legal-hold</c>). While one is active the file
/// cannot be purged, whatever a policy or an approval says. The archive keeps its own record, and also places the hold in Storage
/// (owner <c>archiving</c>, a legal hold there: <see cref="StorageHoldId"/>), so Storage refuses a delete or a purge of the bytes too.
/// </summary>
public sealed class LegalHold : AggregateRoot<Guid>, ITenantOwned
{
    public const int CaseLength = 100;
    public const int ReasonLength = 500;
    public const int PersonLength = 128;

    private LegalHold() { } // EF Core

    public string TenantId { get; set; } = "";
    public Guid AssetId { get; private set; }
    public Guid CollectionId { get; private set; }
    /// <summary>The case or matter the hold belongs to (free text, no spaces needed): holds of one case are released together.</summary>
    public string Case { get; private set; } = "";
    public string Reason { get; private set; } = "";
    /// <summary>The hold in Storage, when the file's bytes were there to hold.</summary>
    public Guid? StorageHoldId { get; private set; }
    public string PlacedBy { get; private set; } = "";
    public DateTimeOffset PlacedAt { get; private set; }
    public DateTimeOffset? ReleasedAt { get; private set; }
    public string? ReleasedBy { get; private set; }

    public bool IsActive => ReleasedAt is null;

    public static LegalHold Place(Guid assetId, Guid collectionId, string @case, string reason, Guid? storageHoldId, string placedBy, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(@case)) throw new DomainException("A legal hold names its case.");
        if (string.IsNullOrWhiteSpace(reason)) throw new DomainException("A legal hold says why.");
        return new LegalHold
        {
            Id = Guid.CreateVersion7(now),
            AssetId = assetId,
            CollectionId = collectionId,
            Case = Clip(@case, CaseLength)!,
            Reason = Clip(reason, ReasonLength)!,
            StorageHoldId = storageHoldId,
            PlacedBy = Clip(string.IsNullOrWhiteSpace(placedBy) ? "unknown" : placedBy, PersonLength)!,
            PlacedAt = now
        };
    }

    public void Release(string by, DateTimeOffset now)
    {
        if (ReleasedAt is not null) return;
        ReleasedAt = now;
        ReleasedBy = Clip(by, PersonLength);
    }

    public void BindStorageHold(Guid storageHoldId) => StorageHoldId = storageHoldId;

    private static string? Clip(string? value, int length)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var text = value.Trim();
        return text.Length <= length ? text : text[..length];
    }
}
