using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Archiving.Core.RecordAggregate;
using soft.square.net.WebApi.Modules.Archiving.Infrastructure.Http;
using soft.square.net.WebApi.Modules.Archiving.UseCases;

namespace soft.square.net.WebApi.Modules.Archiving.IntegrationTests.Http;

/// <summary>The Content reader against a fake gateway: the post's own language first, then each translation.</summary>
public sealed class ContentReaderTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class Gateway(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request);
            return Task.FromResult(answer(request));
        }
    }

    private sealed class Acme : ITenantContext
    {
        public TenantInfo? Tenant { get; } = new("acme", "acme", TenantStatus.Active, [], "", "");
        public string? ResolvedBy => "test";
    }

    private static HttpResponseMessage Json(string language, string headline) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(JsonSerializer.Serialize(new
        {
            publicId = "p-4", language, originalLanguage = "en", languages = new[] { "ar", "fr" },
            document = new { content = new { headline } }
        }))
    };

    private static ContentReader Reader(Gateway gateway) => new(new HttpClient(gateway), new Acme(),
        Options.Create(new ArchivingOptions { ApiBaseUrl = "http://gateway:5080/" }), NullLogger<ContentReader>.Instance);

    [Fact]
    public async Task EveryLanguageIsReadAndAMissingTranslationIsLeftOut()
    {
        var gateway = new Gateway(r => r.RequestUri!.Query switch
        {
            "" => Json("en", "Penalties decide the derby"),
            "?culture=ar" => Json("ar", "ركلات الترجيح تحسم الديربي"),
            _ => new HttpResponseMessage(HttpStatusCode.InternalServerError)
        });

        var body = await Reader(gateway).ReadPublishedAsync("p-4", Ct);

        gateway.Requests.Select(r => r.RequestUri!.ToString()).ShouldBe([
            "http://gateway:5080/api/content/public/p-4",
            "http://gateway:5080/api/content/public/p-4?culture=ar",
            "http://gateway:5080/api/content/public/p-4?culture=fr"]);
        gateway.Requests.ShouldAllBe(r => r.Headers.GetValues(TenancyNames.Header).Single() == "acme");
        PublicVersion.Read(body).Texts.Select(t => (t.Language, t.Headline))
            .ShouldBe([("en", "Penalties decide the derby"), ("ar", "ركلات الترجيح تحسم الديربي")]);
    }

    [Fact]
    public async Task APostThatIsGoneReadsAsNothing()
    {
        var gateway = new Gateway(_ => new HttpResponseMessage(HttpStatusCode.NotFound));

        (await Reader(gateway).ReadPublishedAsync("p-4", Ct)).ShouldBeNull();
        gateway.Requests.Count.ShouldBe(1);
    }
}
