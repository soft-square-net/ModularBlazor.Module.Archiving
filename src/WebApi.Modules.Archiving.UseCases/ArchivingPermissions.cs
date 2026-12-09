namespace soft.square.net.WebApi.Modules.Archiving.UseCases;

/// <summary>
/// The module's permissions, named <c>archiving.&lt;action&gt;</c>. The manifest lists <see cref="All"/>; admins grant them
/// per tenant. <see cref="View"/> and <see cref="Manage"/> serve the archive of published posts. The central archive
/// (Central mode, in the archive tenant) is run by <see cref="CentralCurate"/> and <see cref="CentralManage"/>. The
/// permissions of the publications that use it (<see cref="Deposit"/>, <see cref="Browse"/>, <see cref="Request"/>,
/// <see cref="Download"/>, <see cref="CollectionManage"/>) are declared here so grants can be prepared; the connector (next
/// phase) checks them in the publication's own tenant before it calls the centre. The others wait for later phases.
/// </summary>
public static class ArchivingPermissions
{
    public const string View = "archiving.view";
    public const string Manage = "archiving.manage";
    public const string Restore = "archiving.restore";
    public const string Purge = "archiving.purge";
    public const string LegalHold = "archiving.legal-hold";

    // The central archive, in the archive tenant.
    public const string CentralCurate = "archiving.central.curate";
    public const string CentralManage = "archiving.central.manage";
    /// <summary>Request restores of deep-tier files (they cost money) and read the storage cost report.</summary>
    public const string CentralRestore = "archiving.central.restore";
    /// <summary>Decide access requests at the central step (also by a workflow's question; grant it on <c>collection:{id}</c> or <c>archive:central</c> for that).</summary>
    public const string CentralApprove = "archiving.central.approve";
    /// <summary>For the domain <c>archive</c>'s workflow identity only: confirm the module's events and send it workflow commands.</summary>
    public const string WorkflowCommand = "archiving.workflow.command";

    // The publications' side (connector), in each publication's tenant.
    public const string Deposit = "archiving.deposit";
    public const string Browse = "archiving.browse";
    public const string Request = "archiving.request";
    public const string Download = "archiving.download";
    public const string CollectionManage = "archiving.collection.manage";

    public static IReadOnlyList<PermissionDefinition> All { get; } =
    [
        new(View, "Search the archive of published posts and read their snapshots."),
        new(Manage, "Manage the archive: capture missing snapshot texts, and (later) the archiving and retention policies."),
        new(Restore, "Restore an archived post as a new draft (later phase)."),
        new(Purge, "Central archive: ask for the purge of a file, and give the central unit's approval (the owner approves too). Not available while acting as another user.") { BlockedWhileActing = true },
        new(LegalHold, "Central archive: place and release legal holds on deposited files. A held file cannot be purged. Not available while acting as another user.") { BlockedWhileActing = true },
        new(CentralCurate, "Central archive: see every collection's catalogue and the activity log, curate the descriptions, keywords and terms of deposited files, and confirm mapped keywords."),
        new(CentralManage, "Central archive: read the agreements, sync collections with them, narrow or withdraw deposited files. Not available while acting as another user.") { BlockedWhileActing = true },
        new(CentralRestore, "Central archive: ask Storage to restore a file kept in the Deep tier (a restore costs money), follow the restore requests, and read the monthly storage cost report. Not available while acting as another user.") { BlockedWhileActing = true },
        new(CentralApprove, "Central archive: decide access requests after their owner said yes (the central step), here or through a workflow's question. Not available while acting as another user.") { BlockedWhileActing = true },
        new(WorkflowCommand, "For the archive workflow identity only: confirm the archive's events and send workflow commands.") { BlockedWhileActing = true },
        new(Deposit, "Send files to the organization's central archive (the publication's side)."),
        new(Browse, "Search the central archive's catalogue: the metadata and previews of the files open to this publication."),
        new(Request, "Ask the central archive for a file this publication may not download yet."),
        new(Download, "Download originals from the central archive that are open to this publication."),
        new(CollectionManage, "Decide who sees this publication's collection in the central archive, and approve requests for its files.")
    ];
}
