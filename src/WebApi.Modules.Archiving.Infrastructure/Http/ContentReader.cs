using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Archiving.UseCases;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Records;

namespace soft.square.net.WebApi.Modules.Archiving.Infrastructure.Http;

/// <summary>
/// <see cref="IContentReader"/> over Content's public read, through the gateway (<c>Archiving:ApiBaseUrl</c>): never in
/// process, modules load in isolated contexts. The read is anonymous (what readers get); the tenant goes in
/// <c>X-Tenant</c>. The post is read in its own language first, then once in each language it is translated into
/// (<c>?culture=</c>), since each language's page has its own headline and text. Each document is kept as Content sent it,
/// keyed by its language, the post's own first: <c>{"en": {...}, "ar": {...}}</c>. A translation that cannot be read is
/// left out; when the post's own language cannot be read, there is nothing.
/// </summary>
internal sealed class ContentReader(HttpClient http, ITenantContext tenant, IOptions<ArchivingOptions> options, ILogger<ContentReader> log) : IContentReader
{
    /// <summary>At most this many languages are read for one post.</summary>
    private const int MaxLanguages = 12;

    public async Task<string?> ReadPublishedAsync(string publicId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(options.Value.ApiBaseUrl)) return null;
        var own = await ReadAsync(publicId, null, ct);
        if (own is null) return null;

        var versions = new JsonObject();
        var language = Text(own, "language") ?? Text(own, "originalLanguage") ?? "";
        versions[language] = own;
        if (own["languages"] is JsonArray translations)
            foreach (var culture in translations.Select(t => t?.GetValueKind() == JsonValueKind.String ? t.GetValue<string>() : null)
                         .Where(c => !string.IsNullOrWhiteSpace(c)).Distinct(StringComparer.OrdinalIgnoreCase).Take(MaxLanguages))
            {
                if (versions.ContainsKey(culture!)) continue;
                if (await ReadAsync(publicId, culture, ct) is { } translated)
                    versions[Text(translated, "language") is { } served && !versions.ContainsKey(served) ? served : culture!] = translated;
            }
        return versions.ToJsonString();
    }

    private async Task<JsonObject?> ReadAsync(string publicId, string? culture, CancellationToken ct)
    {
        var url = options.Value.ApiBaseUrl!.TrimEnd('/') + "/api/content/public/" + Uri.EscapeDataString(publicId)
            + (culture is null ? "" : "?culture=" + Uri.EscapeDataString(culture));
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (tenant.TenantId is { } id) request.Headers.TryAddWithoutValidation(TenancyNames.Header, id);
        try
        {
            using var response = await http.SendAsync(request, ct);
            if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone) return null;
            if (!response.IsSuccessStatusCode)
            {
                log.LogWarning("Archiving: Content answered {Status} for the public version of {PublicId} ({Culture}).",
                    (int)response.StatusCode, publicId, culture ?? "own language");
                return null;
            }
            return JsonNode.Parse(await response.Content.ReadAsStringAsync(ct)) as JsonObject;
        }
        catch (JsonException e)
        {
            log.LogWarning(e, "Archiving: Content's public version of {PublicId} ({Culture}) is not JSON.", publicId, culture ?? "own language");
            return null;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            log.LogWarning(e, "Archiving: Content could not be reached for {PublicId}.", publicId);
            return null;
        }
    }

    private static string? Text(JsonObject json, string name) =>
        json[name] is JsonValue v && v.GetValueKind() == JsonValueKind.String && v.GetValue<string>() is { Length: > 0 } s ? s : null;
}
