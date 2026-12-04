using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using soft.square.net.WebApi.Contracts.Messaging;
using soft.square.net.WebApi.Modules.Archiving.Infrastructure;
using soft.square.net.WebApi.Modules.Archiving.UseCases;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Events;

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

        // Integration event handlers, by event type pattern; the same patterns are the manifest's Subscriptions.
        services.TryAddSingleton(TimeProvider.System);
        foreach (var type in ArchivingEvents.Subscriptions) services.AddIntegrationHandler<ContentPostHandler>(type);

        services.AddMediatorSourceGen();
        return services;
    }
}
