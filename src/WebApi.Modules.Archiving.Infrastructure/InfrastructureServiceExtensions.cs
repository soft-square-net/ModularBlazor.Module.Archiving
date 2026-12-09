using Microsoft.Extensions.DependencyInjection;
using soft.square.net.WebApi.Data;
using soft.square.net.WebApi.Modules.Archiving.Infrastructure.Data;
using soft.square.net.WebApi.Modules.Archiving.Infrastructure.Http;
using soft.square.net.WebApi.Modules.Archiving.Infrastructure.Search;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Search;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Central;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Connector;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Records;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Retention;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Requests;

namespace soft.square.net.WebApi.Modules.Archiving.Infrastructure;

public static class InfrastructureServiceExtensions
{
    /// <summary>
    /// The module's data access, in the module's own container: the tenant DbContext, and through it
    /// <c>IRepository&lt;T&gt;</c> / <c>IReadRepository&lt;T&gt;</c> for every aggregate root (ArchiveRecord, ArchiveSnapshot) and the
    /// domain event dispatcher. The connection comes from the tenant, so there is no connection string here.
    /// <para>Integration events: <c>IIntegrationEvents</c> (publish through the outbox), the after-commit sender, the
    /// outbox sweeper and the inbox the host delivers subscribed events to. All in the module's container, so they stop
    /// with the module.</para>
    /// </summary>
    public static IServiceCollection AddInfrastructureServices(this IServiceCollection services)
    {
        services.AddTenantDbContext<ArchivingDbContext>();
        services.AddIntegrationEvents<ArchivingDbContext>(o => o.Source = "archiving");
        services.AddScoped<IArchiveStore, ArchiveStore>();
        services.AddHttpClient<IContentReader, ContentReader>(client => client.Timeout = TimeSpan.FromSeconds(15));

        // The central archive (Central mode): its data, and its calls to Storage and Organization through the gateway.
        services.AddScoped<ICentralStore, CentralStore>();
        services.AddHttpContextAccessor();
        services.AddHttpClient(ArchiveGateway.ClientName, client => client.Timeout = TimeSpan.FromSeconds(30));
        services.AddHttpClient(nameof(ArchiveServiceToken), client => client.Timeout = TimeSpan.FromSeconds(15));
        services.AddSingleton<ArchiveServiceToken>();
        services.AddSingleton<AgreementCache>();
        services.AddScoped<ArchiveGateway>();
        services.AddScoped<IAgreementSource, OrganizationAgreementSource>();
        services.AddScoped<IArchiveStorage, StorageGatewayPort>();

        // The central archive's search index (OpenSearch, optional), the database side of search, and the Ai module's describe job for curators.
        services.AddHttpClient<IAssetIndex, OpenSearchAssetIndex>(client => client.Timeout = TimeSpan.FromSeconds(20));
        services.AddScoped<AssetReader>();
        services.AddScoped<IAssetReader>(sp => sp.GetRequiredService<AssetReader>());
        services.AddScoped<AssetIndexSync>();
        services.AddScoped<IAssetDescriber, AiDescriber>();

        // The publication's connector (Connector mode): its data, and its calls to its own Storage and Media and to the central archive.
        services.AddScoped<IConnectorStore, ConnectorStore>();
        services.AddHttpClient(ConnectorGateway.ClientName, client => client.Timeout = TimeSpan.FromSeconds(30));
        services.AddScoped<ConnectorGateway>();
        services.AddScoped<ICentralClient, CentralGatewayClient>();
        services.AddScoped<IOwnStorage, OwnStorageGateway>();
        services.AddScoped<IMediaReader, MediaGateway>();

        // Takedowns, holds, retention and purges (A8).
        services.AddScoped<IRetentionStore, RetentionStore>();
        services.AddScoped<IRetentionStorage, StorageHoldsPort>();
        services.AddScoped<IDeepStorage, DeepStoragePort>();
        services.AddScoped<IRetentionCentral, RetentionCentralClient>();
        // Access requests: the centre's store, the publication's notices and its calls to the centre's request routes.
        services.AddScoped<IRequestStore, RequestStore>();
        services.AddScoped<IRequestNotices, RequestNoticeStore>();
        services.AddScoped<IRequestsClient, RequestsGatewayClient>();
        return services;
    }
}
