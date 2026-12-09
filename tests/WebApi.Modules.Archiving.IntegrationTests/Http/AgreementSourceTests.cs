using System.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Archiving.Infrastructure.Http;
using soft.square.net.WebApi.Modules.Archiving.UseCases;

namespace soft.square.net.WebApi.Modules.Archiving.IntegrationTests.Http;

/// <summary>Organization's links name tenants (their ids since preview.3); an older link names only seeds, resolved from the deployment's seeds.</summary>
public sealed class AgreementSourceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const string Links = """
        [{"id":"11111111-1111-1111-1111-111111111111","fromSeedId":"seed-daily","toSeedId":"seed-archive","state":"Active",
          "capabilities":["archive.deposit","archive.read"],"settings":{"defaultVisibility":"publications","collectionQuotaBytes":100}}]
        """;

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<string> Paths { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Paths.Add(request.RequestUri!.PathAndQuery);
            return Task.FromResult(answer(request));
        }
    }

    private sealed class Factory(Handler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class Archive : ITenantContext
    {
        public TenantInfo? Tenant { get; } = new("archive", "archive", TenantStatus.Active, [], "", "");
        public string? ResolvedBy => "test";
    }

    // The same link as a current Organization service writes it: with the tenant ids of both sides (not the seed ids).
    private const string LinksWithTenants = """
        [{"id":"11111111-1111-1111-1111-111111111111","fromSeedId":"seed-daily","toSeedId":"seed-archive","fromDeploymentId":"central","fromTenantId":"daily",
          "toDeploymentId":"central","toTenantId":"archive","state":"Active","capabilities":["archive.deposit"]}]
        """;

    private static async Task<(IReadOnlyList<UseCases.Central.Agreement>? Agreements, Handler Handler)> ReadAsync(string? deployment, Func<string, HttpResponseMessage> seeds, string links = Links)
    {
        var handler = new Handler(r => r.RequestUri!.AbsolutePath.EndsWith("/links", StringComparison.Ordinal)
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(links) }
            : seeds(r.RequestUri!.Query));
        var options = Options.Create(new ArchivingOptions { ApiBaseUrl = "http://gateway:5080/", DeploymentId = deployment, AgreementCacheSeconds = 0 });
        var gateway = new ArchiveGateway(new Factory(handler), new HttpContextAccessor(), new Archive(), new ArchiveServiceToken(new Factory(handler), options), options);
        var source = new OrganizationAgreementSource(gateway, new AgreementCache(), options, NullLogger<OrganizationAgreementSource>.Instance);
        return (await source.ListAsync(Ct), handler);
    }

    [Fact]
    public async Task ALinkWithTenantIdsNeedsNoDeploymentAndNoSeedRead()
    {
        var (agreements, handler) = await ReadAsync(null, _ => throw new InvalidOperationException("seeds must not be read"), LinksWithTenants);

        var agreement = agreements.ShouldHaveSingleItem();
        (agreement.FromTenant, agreement.ToTenant).ShouldBe(("daily", "archive"));
        handler.Paths.ShouldNotContain(p => p.Contains("seeds"));

        // Even with a deployment set: the link's own ids win, the seeds are not asked.
        var (withDeployment, again) = await ReadAsync("central", _ => throw new InvalidOperationException("seeds must not be read"), LinksWithTenants);
        withDeployment.ShouldHaveSingleItem().ToTenant.ShouldBe("archive");
        again.Paths.ShouldNotContain(p => p.Contains("seeds"));
    }

    [Fact]
    public async Task WithADeploymentTheSeedsAreReadAndTheAgreementNamesTenants()
    {
        var (agreements, handler) = await ReadAsync("central", _ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""[{"id":"seed-daily","tenantId":"daily"},{"id":"seed-archive","tenantId":"archive"}]""")
        });

        var agreement = agreements.ShouldHaveSingleItem();
        (agreement.FromTenant, agreement.ToTenant).ShouldBe(("daily", "archive"));
        handler.Paths.ShouldContain("/api/organization/seeds?deployment=central");
    }

    [Fact]
    public async Task WithoutADeploymentASeedIdStandsForTheTenant()
    {
        var (agreements, handler) = await ReadAsync(null, _ => throw new InvalidOperationException("seeds must not be read"));

        var agreement = agreements.ShouldHaveSingleItem();
        (agreement.FromTenant, agreement.ToTenant).ShouldBe(("seed-daily", "seed-archive"));
        handler.Paths.ShouldNotContain(p => p.Contains("seeds"));
    }

    [Fact]
    public async Task ARefusedSeedReadFallsBackToTheSeedIds()
    {
        var (agreements, _) = await ReadAsync("central", _ => new HttpResponseMessage(HttpStatusCode.Forbidden));

        agreements.ShouldHaveSingleItem().FromTenant.ShouldBe("seed-daily");
    }
}
