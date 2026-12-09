using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Archiving.UseCases;

namespace soft.square.net.WebApi.Modules.Archiving.Infrastructure.Http;

/// <summary>
/// The central archive's calls to the other modules of its own tenant (Storage, Organization), through the gateway
/// (<c>Archiving:ApiBaseUrl</c>), never in process. They carry the archive's own service token (client credentials,
/// <c>Archiving:Service*</c>; the host grants the client <c>storage.lifecycle</c> in each tenant): the caller of a deposit is
/// another publication's user, who holds nothing here. Without a service client the caller's own token is used (the archive's
/// staff calling for themselves). The tenant is always the archive's own.
/// </summary>
internal sealed class ArchiveGateway(IHttpClientFactory clients, IHttpContextAccessor accessor, ITenantContext tenant, ArchiveServiceToken service,
    IOptions<ArchivingOptions> options)
{
    public const string ClientName = "archiving-gateway";

    public bool Configured => !string.IsNullOrWhiteSpace(options.Value.ApiBaseUrl);

    public string? TenantId => tenant.TenantId;

    /// <param name="asCaller">Carry the caller's own token even when the service client is configured: for the modules that act for the user (Ai reads the file as the curator and needs their <c>ai.use</c>).</param>
    public async Task<HttpClient> ClientAsync(CancellationToken ct, bool asCaller = false)
    {
        var http = clients.CreateClient(ClientName);
        http.BaseAddress = new Uri(options.Value.ApiBaseUrl!.TrimEnd('/') + "/");
        if (!asCaller && await service.GetAsync(ct) is { } token) http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        else if (!tenant.IsCrossTenant && accessor.HttpContext?.Request.Headers.Authorization.ToString() is { Length: > 0 } authorization)
            http.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", authorization);
        if (TenantId is { } id) http.DefaultRequestHeaders.TryAddWithoutValidation(TenancyNames.Header, id);
        return http;
    }
}

/// <summary>
/// The archive's own access token (client credentials from <c>Archiving:ServiceAuthority</c>, <c>ServiceClientId</c> and
/// <c>ServiceClientSecret</c>). Null when the settings are empty or the identity service does not answer. Cached until a minute
/// before it expires (a singleton).
/// </summary>
internal sealed class ArchiveServiceToken(IHttpClientFactory clients, IOptions<ArchivingOptions> options)
{
    private readonly SemaphoreSlim _lock = new(1, 1);
    private string? _token;
    private DateTimeOffset _expires;

    public async Task<string?> GetAsync(CancellationToken ct)
    {
        var o = options.Value;
        if (string.IsNullOrWhiteSpace(o.ServiceAuthority) || string.IsNullOrWhiteSpace(o.ServiceClientId) || string.IsNullOrWhiteSpace(o.ServiceClientSecret))
            return null;
        if (_token is not null && _expires > DateTimeOffset.UtcNow.AddMinutes(1)) return _token;
        await _lock.WaitAsync(ct);
        try
        {
            if (_token is not null && _expires > DateTimeOffset.UtcNow.AddMinutes(1)) return _token;
            using var http = clients.CreateClient(nameof(ArchiveServiceToken));
            using var response = await http.PostAsync($"{o.ServiceAuthority.TrimEnd('/')}/connect/token", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "client_credentials",
                ["client_id"] = o.ServiceClientId,
                ["client_secret"] = o.ServiceClientSecret,
                ["scope"] = "api"
            }), ct);
            if (!response.IsSuccessStatusCode) return null;
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            if (json.RootElement.TryGetProperty("access_token", out var t) && t.GetString() is { Length: > 0 } token)
            {
                _token = token;
                _expires = DateTimeOffset.UtcNow.AddSeconds(json.RootElement.TryGetProperty("expires_in", out var e) && e.TryGetInt32(out var s) ? s : 300);
            }
            return _token;
        }
        catch (Exception e) when (e is HttpRequestException or JsonException || (e is TaskCanceledException && !ct.IsCancellationRequested))
        {
            return null;
        }
        finally { _lock.Release(); }
    }
}

/// <summary>Agreements kept for a short while per archive tenant (the links change rarely, a deposit reads them every time); a singleton.</summary>
internal sealed class AgreementCache
{
    private readonly ConcurrentDictionary<string, (DateTimeOffset Until, IReadOnlyList<UseCases.Central.Agreement> Links)> _byTenant = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<UseCases.Central.Agreement>? Get(string tenant) =>
        _byTenant.TryGetValue(tenant, out var entry) && entry.Until > DateTimeOffset.UtcNow ? entry.Links : null;

    public void Set(string tenant, IReadOnlyList<UseCases.Central.Agreement> links, TimeSpan lifetime) =>
        _byTenant[tenant] = (DateTimeOffset.UtcNow + lifetime, links);
}
