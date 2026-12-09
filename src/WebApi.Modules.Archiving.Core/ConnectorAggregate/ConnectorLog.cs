namespace soft.square.net.WebApi.Modules.Archiving.Core.ConnectorAggregate;

/// <summary>What the publication's own log records: "who in my publication took what" (the centre keeps its own).</summary>
public static class ConnectorKinds
{
    public const string Deposited = "deposited";
    public const string Downloaded = "downloaded";
    public const string Used = "used-in-post";
    public const string RuleChanged = "rule-changed";
    public const string CopyFlagged = "copy-flagged";
    public const string BackfillStarted = "backfill-started";
    public const string BackfillFinished = "backfill-finished";
}

/// <summary>One line of the publication's connector log: never changed or removed. Names the user and, when impersonated, the person really acting.</summary>
public sealed class ConnectorLog : AggregateRoot<Guid>, ITenantOwned
{
    public const int KindLength = 40;
    public const int PersonLength = 128;
    public const int DetailLength = 1000;

    private ConnectorLog() { } // EF Core

    public string TenantId { get; set; } = "";
    public DateTimeOffset At { get; private set; }
    public string Kind { get; private set; } = "";
    public Guid? AssetId { get; private set; }
    public string? UserId { get; private set; }
    public string? ActingUserId { get; private set; }
    public string? Detail { get; private set; }

    public static ConnectorLog Record(string kind, string? userId, string? actingUserId, Guid? assetId, string? detail, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(now),
        At = now,
        Kind = Clip(kind, KindLength) ?? "unknown",
        AssetId = assetId,
        UserId = Clip(userId, PersonLength),
        ActingUserId = Clip(actingUserId, PersonLength),
        Detail = Clip(detail, DetailLength)
    };

    private static string? Clip(string? value, int length)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var text = value.Trim();
        return text.Length <= length ? text : text[..length];
    }
}
