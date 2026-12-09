using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using soft.square.net.WebApi.Contracts;
using soft.square.net.WebApi.Contracts.Security;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Requests;
using soft.square.net.WebApi.Modules.Archiving.Web.Configurations;
using soft.square.net.WebApi.Modules.Archiving.Web.Requests;

namespace soft.square.net.WebApi.Modules.Archiving.Web;

/// <summary>
/// The module: its manifest (id, name, version, route prefix, default settings, permissions) and its services.
/// This is the composition root (the Ardalis template's Program.cs): the runtime creates it, reads the manifest and
/// calls <see cref="ConfigureServices"/> on the module's own container; the endpoints are in
/// <see cref="ArchivingRoutes"/>, mapped under <c>/api/archiving</c>. Tenant data, schema "archiving". It subscribes to
/// Content's live-version events (<see cref="ArchivingEvents.Subscriptions"/>).
/// </summary>
public sealed class ArchivingModule : IRuntimeModule
{
    public ModuleManifest Manifest => Declared;

    /// <summary>The manifest, also for the workflow guards (they read the declared actions and events from it).</summary>
    public static ModuleManifest Declared { get; } = new("archiving", "Archiving", "0.4.0", "archiving")
    {
        Description = "Archiving: a snapshot of every published post at each live change (Content's event and the public version), searchable by the newsroom.",
        DefaultSettings = new Dictionary<string, string?>
        {
            ["Archiving:MaxPageSize"] = "100",
            ["Archiving:ApiBaseUrl"] = "",
            // Connector (default) or Central: the one tenant that is the organization's central archive runs it as Central.
            ["Archiving:Mode"] = "Connector",
            // The archive's own service client (Central mode: Storage's collections and imports); empty: the caller's token is used.
            ["Archiving:ServiceAuthority"] = "",
            ["Archiving:ServiceClientId"] = "",
            ["Archiving:AgreementCacheSeconds"] = "30",
            ["Archiving:DeploymentId"] = "",
            // Connector mode: the central archive's tenant (empty: this publication has none) and how many deposits one publish event sends at once.
            ["Archiving:CentralTenant"] = "",
            ["Archiving:MaxDepositsPerEvent"] = "20",
            // Central mode: the archive's OpenSearch (empty: the catalogue is searched in SQL) and the prefix of its index names.
            ["Archiving:OpenSearchUrl"] = "",
            ["Archiving:SearchIndexPrefix"] = "mb-archive",
            // Central mode: a purge also needs a workflow's approval; how often (minutes) the retention sweep runs (0: off).
            ["Archiving:PurgeNeedsWorkflow"] = "false",
            ["Archiving:RetentionSweepMinutes"] = "60",
            // Access requests (central mode): the central unit decides after the owner; days of access when none is chosen, and the most one request gets.
            ["Archiving:RequireCentralApproval"] = "true",
            ["Archiving:DefaultAccessDays"] = "30",
            ["Archiving:MaxAccessDays"] = "365"
        },
        Permissions = ArchivingPermissions.All,
        // The central archive imports files into its own Storage: the host grants the service client storage.lifecycle, storage.legal-holds and storage.archive-read (read one file by id, nothing wider) in each tenant (when a client id is set).
        ServiceClient = new ServiceClientRights("Archiving:ServiceClientId", ["storage.lifecycle", "storage.legal-holds", "storage.archive-read"]),
        // Access requests (A7): the central step as a workflow of the domain "archive" (the host lists it: Elsa:Providers:archive = archiving), and the
        // publication's My work item about a decision.
        Workflows = RequestWorkflowDeclaration.Declared,
        WorkItemTypes =
        [
            new(RequestNoticeItems.DecidedType)
            {
                PagePattern = "archiving/requests?id={id}", ClosedStates = [RequestNoticeItems.DoneState],
                Titles = new Dictionary<string, string> { ["en"] = "Archive access", ["ar"] = "الوصول إلى الأرشيف" },
                StateTitles = new Dictionary<string, IReadOnlyDictionary<string, string>>
                {
                    [RequestNoticeItems.OpenState] = new Dictionary<string, string> { ["en"] = "Open", ["ar"] = "مفتوح" },
                    [RequestNoticeItems.DoneState] = new Dictionary<string, string> { ["en"] = "Done", ["ar"] = "منتهٍ" }
                }
            }
        ],
        // Integration event patterns this module handles: the host binds the module's queue to them at install.
        Subscriptions = ArchivingEvents.Subscriptions
    };

    public void ConfigureServices(IServiceCollection services, IConfiguration settings) => services.AddServiceConfigs(settings);
}
