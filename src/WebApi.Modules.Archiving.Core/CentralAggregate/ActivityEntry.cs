namespace soft.square.net.WebApi.Modules.Archiving.Core.CentralAggregate;

/// <summary>What the activity log records (the first set; requests, holds and purges add theirs in later phases).</summary>
public static class ActivityKinds
{
    public const string Deposited = "deposited";
    public const string DepositRepeated = "deposit-repeated";
    public const string DepositRefused = "deposit-refused";
    public const string Stored = "stored";
    public const string ImportFailed = "import-failed";
    public const string Browsed = "browsed";
    public const string Previewed = "previewed";
    public const string Downloaded = "downloaded";
    public const string CopiedToPublication = "copied-to-publication";
    public const string VisibilityChanged = "visibility-changed";
    public const string Withdrawn = "withdrawn";
    public const string Curated = "curated";
    public const string CollectionOpened = "collection-opened";
    public const string CollectionFrozen = "collection-frozen";
    public const string CollectionChanged = "collection-changed";
    public const string TermsMapped = "terms-mapped";
    public const string LegacyImported = "legacy-imported";
    public const string RestoreRequested = "restore-requested";
}

/// <summary>
/// One line of the activity log of an item or a collection. Never changed or removed. It records the user (their id and
/// their tenant), the person really acting when the user was impersonated, the agreement it went by and the request id
/// the caller sent (a connector's), so "who in which publication did what" is answerable.
/// </summary>
public sealed class ActivityEntry : AggregateRoot<Guid>, ITenantOwned
{
    public const int KindLength = 40;
    public const int PersonLength = 128;
    public const int DetailLength = 1000;

    private ActivityEntry() { } // EF Core

    public string TenantId { get; set; } = "";
    public DateTimeOffset At { get; private set; }
    public string Kind { get; private set; } = "";
    public Guid? CollectionId { get; private set; }
    public Guid? AssetId { get; private set; }
    /// <summary>The user's id (<c>sub</c>), null for the system.</summary>
    public string? UserId { get; private set; }
    /// <summary>The user's own tenant: for a call from a publication, that publication.</summary>
    public string? UserTenantId { get; private set; }
    /// <summary>The person really acting when <see cref="UserId"/> was impersonated.</summary>
    public string? ActingUserId { get; private set; }
    public Guid? AgreementId { get; private set; }
    public string? RequestId { get; private set; }
    public string? Detail { get; private set; }

    /// <summary>Who did it: the caller's identity as the archive learned it (the token's tenant and user; a connector's request id).</summary>
    public sealed record Who(string? UserId, string? UserTenantId, string? ActingUserId = null, Guid? AgreementId = null, string? RequestId = null)
    {
        public static Who System { get; } = new(null, null);
    }

    public static ActivityEntry Record(string kind, Who who, Guid? collectionId, Guid? assetId, string? detail, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(now),
        At = now,
        Kind = Clip(kind, KindLength) ?? "unknown",
        CollectionId = collectionId,
        AssetId = assetId,
        UserId = Clip(who.UserId, PersonLength),
        UserTenantId = Clip(who.UserTenantId, PersonLength),
        ActingUserId = Clip(who.ActingUserId, PersonLength),
        AgreementId = who.AgreementId,
        RequestId = Clip(who.RequestId, PersonLength),
        Detail = Clip(detail, DetailLength)
    };

    private static string? Clip(string? value, int length)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var text = value.Trim();
        return text.Length <= length ? text : text[..length];
    }
}
