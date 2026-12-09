using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Archiving.UseCases;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Search;

namespace soft.square.net.WebApi.Modules.Archiving.Infrastructure.Search;

/// <summary>
/// <see cref="IAssetIndex"/> over OpenSearch's HTTP API (plain JSON, like Module.Search's client): one index per archive tenant behind
/// the alias <see cref="AssetIndexDefinition.Alias"/>. The alias comes only from the tenant of the request, never from a value in it.
/// </summary>
internal sealed class OpenSearchAssetIndex : IAssetIndex
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly HttpClient _http;
    private readonly Uri? _cluster;
    private readonly AuthenticationHeaderValue? _credentials;
    private readonly string? _alias;
    private bool _ensured;

    public OpenSearchAssetIndex(HttpClient http, ITenantContext tenant, IOptions<ArchivingOptions> options)
    {
        _http = http;
        var o = options.Value;
        if (string.IsNullOrWhiteSpace(o.OpenSearchUrl) || tenant.TenantId is not { Length: > 0 } id || !Uri.TryCreate(o.OpenSearchUrl.Trim(), UriKind.Absolute, out var url)) return;
        if (url.UserInfo.Length > 0)
            _credentials = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(Uri.UnescapeDataString(url.UserInfo))));
        _cluster = new UriBuilder(url) { UserName = "", Password = "", Path = url.AbsolutePath.TrimEnd('/') + "/" }.Uri;
        _alias = AssetIndexDefinition.Alias(string.IsNullOrWhiteSpace(o.SearchIndexPrefix) ? "mb-archive" : o.SearchIndexPrefix, id);
    }

    public bool Enabled => _cluster is not null;

    public async Task EnsureAsync(CancellationToken ct)
    {
        if (_ensured) return;
        using (var head = await SendAsync(HttpMethod.Head, $"_alias/{_alias}", null, ct))
        {
            if (head.IsSuccessStatusCode) { _ensured = true; return; }
            if (head.StatusCode != HttpStatusCode.NotFound) throw await FailureAsync("Reading the alias", head, ct);
        }
        using var put = await SendAsync(HttpMethod.Put, AssetIndexDefinition.Index(_alias!), Body(AssetIndexDefinition.Build(_alias!)), ct);
        if (!put.IsSuccessStatusCode)
        {
            var text = await put.Content.ReadAsStringAsync(ct);
            // Another replica made it first.
            if (!(put.StatusCode == HttpStatusCode.BadRequest && text.Contains("resource_already_exists_exception", StringComparison.Ordinal)))
                throw new AssetIndexUnavailableException($"Creating the index: {(int)put.StatusCode} {Trim(text)}");
        }
        _ensured = true;
    }

    public async Task ResetAsync(CancellationToken ct)
    {
        using (var delete = await SendAsync(HttpMethod.Delete, AssetIndexDefinition.Index(_alias!), null, ct))
            if (!delete.IsSuccessStatusCode && delete.StatusCode != HttpStatusCode.NotFound) throw await FailureAsync("Dropping the index", delete, ct);
        _ensured = false;
        await EnsureAsync(ct);
    }

    public async Task UpsertAsync(IReadOnlyList<AssetDocument> documents, CancellationToken ct)
    {
        if (documents.Count == 0) return;
        await EnsureAsync(ct);
        var lines = new StringBuilder();
        foreach (var document in documents)
            lines.Append(new JsonObject { ["index"] = new JsonObject { ["_id"] = document.Id.ToString("D") } }.ToJsonString()).Append('\n')
                .Append(JsonSerializer.Serialize(document, Json)).Append('\n');
        await BulkAsync(lines, "Writing", ct);
    }

    public async Task RemoveAsync(IReadOnlyList<Guid> ids, CancellationToken ct)
    {
        if (ids.Count == 0) return;
        await EnsureAsync(ct);
        var lines = new StringBuilder();
        foreach (var id in ids)
            lines.Append(new JsonObject { ["delete"] = new JsonObject { ["_id"] = id.ToString("D") } }.ToJsonString()).Append('\n');
        await BulkAsync(lines, "Removing", ct);
    }

    public async Task<AssetHits?> SearchAsync(JsonObject body, CancellationToken ct)
    {
        using var response = await SendAsync(HttpMethod.Post, $"{_alias}/_search", Body(body), ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        if (response.StatusCode == HttpStatusCode.NotFound && text.Contains("index_not_found_exception", StringComparison.Ordinal)) return null;
        if (!response.IsSuccessStatusCode) throw new AssetIndexUnavailableException($"Search: {(int)response.StatusCode} {Trim(text)}");
        try
        {
            using var answer = JsonDocument.Parse(text);
            var hits = answer.RootElement.GetProperty("hits");
            var ids = hits.GetProperty("hits").EnumerateArray().Select(h => Guid.TryParse(h.GetProperty("_id").GetString(), out var id) ? id : (Guid?)null)
                .OfType<Guid>().ToList();
            return new AssetHits(ids, hits.GetProperty("total").GetProperty("value").GetInt64());
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw new AssetIndexUnavailableException("Search: the answer was not understood.", e);
        }
    }

    private async Task BulkAsync(StringBuilder lines, string what, CancellationToken ct)
    {
        // require_alias: never let a write make an index of its own, without the mapping, under the alias's name.
        using var bulk = await SendAsync(HttpMethod.Post, $"{_alias}/_bulk?refresh=wait_for&require_alias=true",
            new StringContent(lines.ToString(), Encoding.UTF8, "application/x-ndjson"), ct);
        if (!bulk.IsSuccessStatusCode) throw await FailureAsync(what, bulk, ct);
        using var result = JsonDocument.Parse(await bulk.Content.ReadAsStringAsync(ct));
        if (result.RootElement.GetProperty("errors").GetBoolean())
            // A delete of a file that is not indexed answers 404 with errors=true: that is fine.
            if (result.RootElement.GetProperty("items").EnumerateArray().Any(i => i.EnumerateObject().First().Value is var item
                    && item.TryGetProperty("error", out _) && !(item.TryGetProperty("status", out var s) && s.GetInt32() == 404)))
                throw new AssetIndexUnavailableException($"{what}: {Trim(result.RootElement.GetRawText())}");
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, HttpContent? content, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, new Uri(_cluster!, path)) { Content = content };
        request.Headers.Authorization = _credentials;
        try
        {
            return await _http.SendAsync(request, ct);
        }
        catch (Exception e) when (e is HttpRequestException || (e is TaskCanceledException && !ct.IsCancellationRequested))
        {
            throw new AssetIndexUnavailableException("OpenSearch is unreachable.", e);
        }
    }

    private static async Task<AssetIndexUnavailableException> FailureAsync(string what, HttpResponseMessage response, CancellationToken ct) =>
        new($"{what}: {(int)response.StatusCode} {Trim(await response.Content.ReadAsStringAsync(ct))}");

    private static StringContent Body(JsonNode node) => new(node.ToJsonString(), Encoding.UTF8, "application/json");

    private static string Trim(string text) => text.Length <= 500 ? text : text[..500];
}
