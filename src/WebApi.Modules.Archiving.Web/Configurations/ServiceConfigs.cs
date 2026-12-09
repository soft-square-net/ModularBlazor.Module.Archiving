using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using soft.square.net.WebApi.Contracts.Messaging;
using soft.square.net.WebApi.Modules.Archiving.Infrastructure;
using soft.square.net.WebApi.Modules.Archiving.UseCases;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Central;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Connector;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Events;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Explorer;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Search;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Retention;
using soft.square.net.WebApi.Modules.Archiving.Web.Requests;

namespace soft.square.net.WebApi.Modules.Archiving.Web.Configurations;

public static class ServiceConfigs
{
    /// <summary>
    /// Everything the module registers, in the module's own container (never the host's): settings, data access, any
    /// services the use cases share, and the mediator with every handler.
    /// </summary>
    public static IServiceCollection AddServiceConfigs(this IServiceCollection services, IConfiguration settings)
    {
        services.Configure<ArchivingOptions>(settings.GetSection("Archiving"));
        services.AddInfrastructureServices();

        // Services shared by several use cases go here (AddScoped<...>()); Mediator handlers need no registration.
        services.AddScoped<ArchiveCaller>();
        services.AddScoped<CentralGuard>();
        services.AddScoped<AgreementResolver>();
        services.AddScoped<ActivityLog>();
        services.AddScoped<TermMapper>();
        services.AddScoped<ImportSync>();
        services.AddScoped<CentralSync>();
        services.AddScoped<PendingSender>();
        services.AddScoped<CopyImports>();
        services.AddScoped<AssetSearcher>();
        services.AddScoped<AssetIndexer>();
        services.AddRequestServices();

        // The publication's connector (Connector mode).
        services.AddScoped<CentralPlace>();
        services.AddScoped<ConnectorCaller>();
        services.AddScoped<ConnectorGuard>();
        services.AddScoped<ConnectorLogger>();
        services.AddScoped<DepositService>();
        services.AddScoped<RuleDeposits>();
        services.AddScoped<BackfillRunner>();
        services.AddScoped<ContentPostHandler>();

        // Takedowns, holds, retention and purges (A8).
        services.AddScoped<WithdrawalService>();
        services.AddScoped<PurgeExecutor>();
        services.AddScoped<RetentionSweep>();
        services.AddScoped<OwnerNotices>();
        services.AddScoped<RetentionEventHandler>();
        services.AddHostedService<RetentionSweeper>();
        services.AddHostedService<SyncWorker>();

        // Integration event handlers, by event type pattern; the same patterns are the manifest's Subscriptions.
        services.TryAddSingleton(TimeProvider.System);
        // One handler for every pattern: the post archive first, then the deposit rules (ArchivingEventHandler).
        foreach (var type in ArchivingEvents.Subscriptions) services.AddIntegrationHandler<ArchivingEventHandler>(type);

        services.AddMediatorSourceGen();
        return services;
    }
}
