using System.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Archiving.Infrastructure.Http;
using soft.square.net.WebApi.Modules.Archiving.UseCases;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Connector;

namespace soft.square.net.WebApi.Modules.Archiving.IntegrationTests.Http;

/// <summary>The service client's token: plain, or bound to the publication's tenant for calls to the centre (Platform preview.34).</summary>
public sealed class ServiceTokenTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>An identity service that gives a bound token only to tenants in <paramref name="boundTenants"/>.</summary>
    private sealed class Identity(params string[] boundTenants) : HttpMessageHandler
    {
        public List<string> Forms { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var form = await request.Content!.ReadAsStringAsync(ct);
            Forms.Add(form);
            var values = form.Split('&').Select(p => p.Split('=')).ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1]));
            if (values.TryGetValue("tenant", out var tenant))
                return boundTenants.Contains(tenant, StringComparer.OrdinalIgnoreCase)
                    ? Json($"bound-{tenant}")
                    : new HttpResponseMessage(HttpStatusCode.Forbidden);
            return Json("plain");
        }

        private static HttpResponseMessage Json(string token) =>
            new(HttpStatusCode.OK) { Content = new StringContent($$"""{"access_token":"{{token}}","expires_in":3600}""") };
    }

    private sealed class Factory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class Publication(string id) : ITenantContext
    {
        public TenantInfo? Tenant { get; } = new(id, id, TenantStatus.Active, [], "", "");
        public string? ResolvedBy => "test";
    }

    private static IOptions<ArchivingOptions> Options() => Microsoft.Extensions.Options.Options.Create(new ArchivingOptions
    {
        ApiBaseUrl = "http://gateway:5080/", CentralTenant = "archive", ServiceAuthority = "http://identity", ServiceClientId = "archiving-service", ServiceClientSecret = "s"
    });

    [Fact]
    public async Task ABoundTokenIsAskedForWithTheTenantAndKeptPerTenant()
    {
        var identity = new Identity("daily", "weekly");
        var token = new ArchiveServiceToken(new Factory(identity), Options());

        (await token.GetAsync(Ct, "daily")).ShouldBe("bound-daily");
        (await token.GetAsync(Ct, "weekly")).ShouldBe("bound-weekly");
        (await token.GetAsync(Ct)).ShouldBe("plain");
        (await token.GetAsync(Ct, "daily")).ShouldBe("bound-daily"); // cached: no second request
        identity.Forms.Count.ShouldBe(3);
        identity.Forms.Count(f => f.Contains("tenant=")).ShouldBe(2);
        identity.Forms.ShouldAllBe(f => f.Contains("scope=api") && f.Contains("grant_type=client_credentials"));
    }

    [Fact]
    public async Task ATenantNotInTheClientsListGetsNoBoundTokenAndIsNotAskedAgainAtOnce()
    {
        var identity = new Identity("daily");
        var token = new ArchiveServiceToken(new Factory(identity), Options());

        (await token.GetAsync(Ct, "other")).ShouldBeNull();
        (await token.GetAsync(Ct, "other")).ShouldBeNull();
        identity.Forms.Count.ShouldBe(1);
        (await token.GetAsync(Ct)).ShouldBe("plain");   // the plain token is unaffected
    }

    private sealed class Seen : HttpMessageHandler
    {
        public List<(string? Authorization, string? Tenant, string Path)> Calls { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls.Add((request.Headers.Authorization?.Parameter, request.Headers.TryGetValues(TenancyNames.Header, out var t) ? t.Single() : null, request.RequestUri!.PathAndQuery));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        }
    }

    private static async Task<(Seen Gateway, ConnectorGateway Connector)> ConnectorFor(string publication, params string[] bound)
    {
        var gateway = new Seen();
        var identity = new Identity(bound);
        var options = Options();
        var connector = new ConnectorGateway(new Factory(gateway), new HttpContextAccessor(), new Publication(publication), new ArchiveServiceToken(new Factory(identity), options), options);
        await Task.CompletedTask;
        return (gateway, connector);
    }

    [Fact]
    public async Task TheCentreGetsATokenBoundToThisPublicationAndItsOwnModulesThePlainOne()
    {
        var (gateway, connector) = await ConnectorFor("daily", "daily");

        (await connector.CentralAsync(CentralAuth.Service, Ct))!.GetAsync("api/archiving/central/x", Ct).Result.Dispose();
        (await connector.OwnAsync(CentralAuth.Service, Ct))!.GetAsync("api/storage/x", Ct).Result.Dispose();

        gateway.Calls[0].ShouldBe(("bound-daily", "archive", "/api/archiving/central/x"));
        gateway.Calls[1].ShouldBe(("plain", "daily", "/api/storage/x"));
    }

    [Fact]
    public async Task WhenTheIdentityServiceRefusesTheBoundTokenThePlainOneIsUsedAsBefore()
    {
        var (gateway, connector) = await ConnectorFor("daily"); // the client's list does not name daily

        (await connector.CentralAsync(CentralAuth.Service, Ct))!.GetAsync("api/archiving/central/x", Ct).Result.Dispose();

        gateway.Calls.Single().Authorization.ShouldBe("plain");
    }

    [Fact]
    public async Task TheCentreItselfAsksForNoBoundToken()
    {
        var (gateway, connector) = await ConnectorFor("archive", "archive"); // this tenant is the centre

        (await connector.CentralAsync(CentralAuth.Service, Ct))!.GetAsync("api/archiving/central/x", Ct).Result.Dispose();

        gateway.Calls.Single().Authorization.ShouldBe("plain");
    }
}
