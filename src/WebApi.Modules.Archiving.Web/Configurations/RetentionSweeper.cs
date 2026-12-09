using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Archiving.UseCases;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Central;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Connector;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Retention;

namespace soft.square.net.WebApi.Modules.Archiving.Web.Configurations;

/// <summary>
/// Every <c>Archiving:RetentionSweepMinutes</c> (a minute after the module is loaded; 0 turns it off) visits every active tenant in a tenant scope of the
/// module's own provider. In the central archive it raises the purge requests that retention policies are due for and finishes approved purges; in a
/// publication it sends the takedown notices the centre did not take yet (with the service client, once the platform issues it a token the centre
/// accepts: until then they wait for "Send now"). Every replica sweeps; a sweep is safe to run twice. Takes <see cref="ILoggerFactory"/>, not
/// <c>ILogger&lt;T&gt;</c>, so the host's container caches no module type.
/// </summary>
internal sealed class RetentionSweeper(IServiceProvider services, ITenantDirectory tenants, IOptions<ArchivingOptions> options, TimeProvider clock, ILoggerFactory loggers) : BackgroundService
{
    private readonly ILogger _log = loggers.CreateLogger("soft.square.net.WebApi.Modules.Archiving.RetentionSweeper");

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = TimeSpan.FromMinutes(Math.Max(0, options.Value.RetentionSweepMinutes));
        if (interval <= TimeSpan.Zero) return;
        var wait = interval < TimeSpan.FromMinutes(1) ? interval : TimeSpan.FromMinutes(1);
        try
        {
            while (true)
            {
                await Task.Delay(wait, clock, stoppingToken);
                await SweepAllAsync(stoppingToken);
                wait = interval;
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }

    private async Task SweepAllAsync(CancellationToken ct)
    {
        foreach (var tenant in tenants.All.Where(t => t.IsActive))
        {
            try
            {
                await using var scope = services.CreateTenantScope(tenant);
                var provider = scope.ServiceProvider;
                if (provider.GetRequiredService<CentralGuard>().IsCentral)
                {
                    var done = await provider.GetRequiredService<RetentionSweep>().RunAsync(ct);
                    if (done.Raised + done.Purged != 0)
                        _log.LogInformation("Archiving retention sweep of {Tenant}: {Raised} purge request(s) raised, {Purged} file(s) purged, {Waiting} waiting.", tenant.Id, done.Raised, done.Purged, done.Waiting);
                }
                else
                {
                    var guard = provider.GetRequiredService<ConnectorGuard>();
                    if (guard.CentralTenant is not null && guard.ServiceClientConfigured)
                    {
                        await provider.GetRequiredService<OwnerNotices>().SendPendingAsync(CentralAuth.Service, 50, ct);
                        // A running backfill goes on with the module's own sign-in (a few steps a sweep; people can press Run for more).
                        if (await provider.GetRequiredService<BackfillRunner>().RunAsync(CentralAuth.Service, 20, ct) is { } job)
                            _log.LogInformation("Archiving backfill of {Tenant}: {State}, {Posts} post(s) done, {Sent} file version(s) sent, {Waiting} waiting.", tenant.Id, job.State, job.Posts, job.Sent, job.Waiting);
                    }
                }
            }
            catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                _log.LogWarning(e, "Archiving retention sweep of {Tenant} failed; it runs again in {Minutes} minute(s).", tenant.Id, options.Value.RetentionSweepMinutes);
            }
        }
    }
}
