using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using soft.square.net.WebApi.Contracts;
using soft.square.net.WebApi.Modules.Archiving.Web.Configurations;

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
    public ModuleManifest Manifest { get; } = new("archiving", "Archiving", "0.1.0", "archiving")
    {
        Description = "Archiving: a snapshot of every published post at each live change (Content's event and the public version), searchable by the newsroom.",
        DefaultSettings = new Dictionary<string, string?> { ["Archiving:MaxPageSize"] = "100", ["Archiving:ApiBaseUrl"] = "" },
        Permissions = ArchivingPermissions.All,
        // Integration event patterns this module handles: the host binds the module's queue to them at install.
        Subscriptions = ArchivingEvents.Subscriptions
    };

    public void ConfigureServices(IServiceCollection services, IConfiguration settings) => services.AddServiceConfigs(settings);
}
