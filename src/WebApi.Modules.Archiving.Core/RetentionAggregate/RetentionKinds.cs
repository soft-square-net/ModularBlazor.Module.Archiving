namespace soft.square.net.WebApi.Modules.Archiving.Core.RetentionAggregate;

/// <summary>What the activity log (central) and the connector's log record for takedowns, holds, retention and purges (A8).</summary>
public static class RetentionKinds
{
    public const string Withdrawn = "withdrawn";
    public const string WithdrawnByOwner = "withdrawn-by-owner";
    public const string Reinstated = "reinstated";
    public const string HoldPlaced = "hold-placed";
    public const string HoldReleased = "hold-released";
    public const string PolicySet = "retention-policy-set";
    public const string RetentionDue = "retention-due";
    public const string PurgeRequested = "purge-requested";
    public const string PurgeApprovedByOwner = "purge-approved-by-owner";
    public const string PurgeApprovedByCentral = "purge-approved-by-central";
    public const string PurgeApprovedByWorkflow = "purge-approved-by-workflow";
    public const string PurgeRejected = "purge-rejected";
    public const string PurgeCancelled = "purge-cancelled";
    public const string Purged = "purged";
    public const string PurgeFailed = "purge-failed";
    public const string NoticeSent = "notice-sent";
    public const string NoticeFailed = "notice-failed";
    public const string CopyFlaggedPurged = "copy-flagged";
}

/// <summary>Where a withdrawal of a central file came from: the central unit, the owner (a takedown in the publication) or the rights ending.</summary>
public static class WithdrawalOrigins
{
    public const string Central = "central";
    public const string Owner = "owner";
    public const string Rights = "rights";

    public static bool IsKnown(string? origin) => origin is Central or Owner or Rights;

    /// <summary>The owner's side may end it: only a withdrawal the owner (or the rights) began is theirs to reinstate.</summary>
    public static bool OwnerMayEnd(string? origin) => origin is Owner or Rights;
}
