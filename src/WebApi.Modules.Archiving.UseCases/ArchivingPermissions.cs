namespace soft.square.net.WebApi.Modules.Archiving.UseCases;

/// <summary>
/// The module's permissions, named <c>archiving.&lt;action&gt;</c>. The manifest lists <see cref="All"/>; admins grant them
/// per tenant. Phase 1 uses <see cref="View"/> and <see cref="Manage"/>; the others are declared for the policies,
/// restore and legal holds of the next phases, so grants can be prepared.
/// </summary>
public static class ArchivingPermissions
{
    public const string View = "archiving.view";
    public const string Manage = "archiving.manage";
    public const string Restore = "archiving.restore";
    public const string Purge = "archiving.purge";
    public const string LegalHold = "archiving.legal-hold";

    public static IReadOnlyList<PermissionDefinition> All { get; } =
    [
        new(View, "Search the archive of published posts and read their snapshots."),
        new(Manage, "Manage the archive: capture missing snapshot texts, and (later) the archiving and retention policies."),
        new(Restore, "Restore an archived post as a new draft (later phase)."),
        new(Purge, "Approve purging archived snapshots past their retention (later phase)."),
        new(LegalHold, "Place and release legal holds on archived posts and their media (later phase).")
    ];
}
