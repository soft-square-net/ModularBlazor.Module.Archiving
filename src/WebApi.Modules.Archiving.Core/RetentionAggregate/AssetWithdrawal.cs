namespace soft.square.net.WebApi.Modules.Archiving.Core.RetentionAggregate;

/// <summary>
/// One withdrawal of a central file and where it came from. The asset itself only says "withdrawn" (and why); this record says
/// who began it, so the owner can reinstate what the owner (or the rights) withdrew and never what the central unit did.
/// A withdrawal is never a delete: it is kept, and ended by a reinstatement.
/// </summary>
public sealed class AssetWithdrawal : AggregateRoot<Guid>, ITenantOwned
{
    public const int ReasonLength = 500;
    public const int PersonLength = 128;

    private AssetWithdrawal() { } // EF Core

    public string TenantId { get; set; } = "";
    public Guid AssetId { get; private set; }
    public Guid CollectionId { get; private set; }
    public string Origin { get; private set; } = WithdrawalOrigins.Central;
    public string Reason { get; private set; } = "";
    public string? By { get; private set; }
    public DateTimeOffset At { get; private set; }
    public DateTimeOffset? EndedAt { get; private set; }
    public string? EndedBy { get; private set; }

    public bool IsActive => EndedAt is null;

    public static AssetWithdrawal Begin(Guid assetId, Guid collectionId, string origin, string reason, string? by, DateTimeOffset now)
    {
        if (!WithdrawalOrigins.IsKnown(origin)) throw new DomainException("A withdrawal comes from the central unit, the owner or the rights.");
        return new AssetWithdrawal
        {
            Id = Guid.CreateVersion7(now),
            AssetId = assetId,
            CollectionId = collectionId,
            Origin = origin,
            Reason = Clip(string.IsNullOrWhiteSpace(reason) ? "withdrawn" : reason, ReasonLength)!,
            By = Clip(by, PersonLength),
            At = now
        };
    }

    public void End(string? by, DateTimeOffset now)
    {
        if (EndedAt is not null) return;
        EndedAt = now;
        EndedBy = Clip(by, PersonLength);
    }

    private static string? Clip(string? value, int length)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var text = value.Trim();
        return text.Length <= length ? text : text[..length];
    }
}
