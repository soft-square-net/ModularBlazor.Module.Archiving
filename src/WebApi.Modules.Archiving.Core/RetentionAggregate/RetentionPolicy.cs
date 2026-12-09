using soft.square.net.WebApi.Modules.Archiving.Core.CentralAggregate;

namespace soft.square.net.WebApi.Modules.Archiving.Core.RetentionAggregate;

/// <summary>
/// A collection's retention policy: keep forever (no policy, or <see cref="KeepYears"/> null; the default), or keep each file for N years
/// after it was last published (the owner's last deposit of it). When the time is up the policy does not purge: it raises a purge request
/// (<see cref="PurgeRequest"/>), which still needs the owner's and the central unit's approval (D11a).
/// </summary>
public sealed class RetentionPolicy : AggregateRoot<Guid>, ITenantOwned
{
    public const int MaxYears = 100;
    public const int PersonLength = 128;

    private RetentionPolicy() { } // EF Core

    public string TenantId { get; set; } = "";
    public Guid CollectionId { get; private set; }
    /// <summary>Years to keep a file after its last publication; null keeps it forever.</summary>
    public int? KeepYears { get; private set; }
    public bool Enabled { get; private set; }
    public string SetBy { get; private set; } = "";
    public DateTimeOffset SetAt { get; private set; }

    public static RetentionPolicy Create(Guid collectionId, int? keepYears, bool enabled, string by, DateTimeOffset now)
    {
        var policy = new RetentionPolicy { Id = Guid.CreateVersion7(now), CollectionId = collectionId };
        policy.Change(keepYears, enabled, by, now);
        return policy;
    }

    public void Change(int? keepYears, bool enabled, string by, DateTimeOffset now)
    {
        if (keepYears is < 1 or > MaxYears) throw new DomainException($"A retention period is 1 to {MaxYears} years, or none (kept forever).");
        KeepYears = keepYears;
        Enabled = enabled && keepYears is not null;
        SetBy = string.IsNullOrWhiteSpace(by) ? "unknown" : by.Trim().Length <= PersonLength ? by.Trim() : by.Trim()[..PersonLength];
        SetAt = now;
    }

    /// <summary>When the file's time is up under this policy; null when it is kept forever.</summary>
    public DateTimeOffset? DueAt(ArchiveAsset asset) => Enabled && KeepYears is { } years ? asset.DepositedAt.AddYears(years) : null;

    public bool IsDue(ArchiveAsset asset, DateTimeOffset now) => DueAt(asset) is { } due && due <= now;
}
