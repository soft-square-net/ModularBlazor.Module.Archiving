using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Archiving.UseCases;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Central;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Connector;

namespace soft.square.net.WebApi.Modules.Archiving.Web.Configurations;

/// <summary>
/// Every <c>Archiving:SyncMinutes</c> (30 seconds after the module is loaded; 0 turns it off) visits every active tenant. In the central archive it
/// runs the staff's sync (the agreements' changes, such as a link's new quota, reach the collections; imports Storage finished become Stored,
/// the ones that failed give their bytes back; the collections follow Storage's quota counters), so nobody has to press "Sync" or open an asset.
/// In a publication, once the module's service client is set, it sends the deposits that wait and finishes the copies whose import ended; a
/// deposit refused for lack of a tenant-bound token stays Pending for "Send now". Every replica runs it; a run is safe to repeat.
/// Takes <see cref="ILoggerFactory"/>, not <c>ILogger&lt;T&gt;</c>, so the host's container caches no module type.
/// </summary>
internal sealed class SyncWorker(IServiceProvider services, ITenantDirectory tenants, IOptions<ArchivingOptions> options, TimeProvider clock, ILoggerFactory loggers) : BackgroundService
{
    private readonly ILogger _log = loggers.CreateLogger("soft.square.net.WebApi.Modules.Archiving.SyncWorker");

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = TimeSpan.FromMinutes(Math.Max(0, options.Value.SyncMinutes));
        if (interval <= TimeSpan.Zero) return;
        var wait = interval < TimeSpan.FromSeconds(30) ? interval : TimeSpan.FromSeconds(30);
        try
        {
            while (true)
            {
                await Task.Delay(wait, clock, stoppingToken);
                await RunAllAsync(stoppingToken);
                wait = interval;
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }

    internal async Task RunAllAsync(CancellationToken ct)
    {
        foreach (var tenant in tenants.All.Where(t => t.IsActive))
        {
            try
            {
                await using var scope = services.CreateTenantScope(tenant);
                var provider = scope.ServiceProvider;
                if (provider.GetRequiredService<CentralGuard>().IsCentral)
                {
                    var result = await provider.GetRequiredService<CentralSync>().RunAsync(ct);
                    await provider.GetRequiredService<ICentralStore>().SaveAsync(ct);
                    if (result.CollectionsChanged + result.CollectionsFrozen + result.ImportsStored + result.ImportsFailed != 0)
                        _log.LogInformation("Archiving sync of {Tenant}: {Changed} collection(s) changed, {Frozen} frozen, {Stored} import(s) stored, {Failed} failed, {Waiting} waiting.",
                            tenant.Id, result.CollectionsChanged, result.CollectionsFrozen, result.ImportsStored, result.ImportsFailed, result.ImportsWaiting);
                }
                else
                {
                    var guard = provider.GetRequiredService<ConnectorGuard>();
                    if (guard.CentralTenant is null || !guard.ServiceClientConfigured) continue;
                    var sent = await provider.GetRequiredService<PendingSender>().SendAsync(CentralAuth.Service, includeRefused: false, 20, ct);
                    var copies = await provider.GetRequiredService<CopyImports>().RefreshAllAsync(CentralAuth.Service, ct);
                    if (sent.Count + copies != 0)
                        _log.LogInformation("Archiving sync of {Tenant}: {Deposits} waiting deposit(s) tried, {Copies} copy import(s) finished.", tenant.Id, sent.Count, copies);
                }
            }
            catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                _log.LogWarning(e, "Archiving sync of {Tenant} failed; it runs again in {Minutes} minute(s).", tenant.Id, options.Value.SyncMinutes);
            }
        }
    }
}
