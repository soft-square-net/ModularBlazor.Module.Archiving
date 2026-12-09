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
/// <c>Archiving:Service*</c>; the host grants the client <c>storage.lifecycle</c> and <c>storage.archive-read</c> in each tenant): the caller of a deposit is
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
/// before it expires, one per bound tenant (a singleton).
/// <para>
/// With <c>boundTenant</c> the request carries <c>tenant=&lt;id&gt;</c> and the identity service issues a <em>tenant-bound</em> token, which the
/// centre accepts as a call from that publication (a cross-tenant call, gated by the host's grants and the agreement). Only for a
/// tenant in the client's <c>Identity:ServiceClients:n:BoundTenants</c>; an older identity service, or one that refuses, gives null
/// (the caller then keeps the plain token, and a deposit waits for "Send now" as before).
/// </para>
/// </summary>
internal sealed class ArchiveServiceToken(IHttpClientFactory clients, IOptions<ArchivingOptions> options)
{
    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly Dictionary<string, (string? Token, DateTimeOffset Expires)> _tokens = new(StringComparer.OrdinalIgnoreCase);
    private static readonly TimeSpan RefusedFor = TimeSpan.FromMinutes(2);

    public async Task<string?> GetAsync(CancellationToken ct, string? boundTenant = null)
    {
        var o = options.Value;
        if (string.IsNullOrWhiteSpace(o.ServiceAuthority) || string.IsNullOrWhiteSpace(o.ServiceClientId) || string.IsNullOrWhiteSpace(o.ServiceClientSecret))
            return null;
        var key = boundTenant?.Trim() ?? "";
        if (Fresh(key) is { } cached) return cached.Token;
        await _lock.WaitAsync(ct);
        try
        {
            if (Fresh(key) is { } again) return again.Token;
            using var http = clients.CreateClient(nameof(ArchiveServiceToken));
            var form = new Dictionary<string, string>
            {
                ["grant_type"] = "client_credentials",
                ["client_id"] = o.ServiceClientId,
                ["client_secret"] = o.ServiceClientSecret,
                ["scope"] = "api"
            };
            if (key.Length > 0) form["tenant"] = key;
            using var response = await http.PostAsync($"{o.ServiceAuthority.TrimEnd('/')}/connect/token", new FormUrlEncodedContent(form), ct);
            if (!response.IsSuccessStatusCode)
            {
                // A refused bound token is not asked for again at once (the plain token is used meanwhile).
                if (key.Length > 0) Remember(key, null, DateTimeOffset.UtcNow + RefusedFor + TimeSpan.FromMinutes(1));
                return null;
            }
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            if (json.RootElement.TryGetProperty("access_token", out var t) && t.GetString() is { Length: > 0 } token)
            {
                var seconds = json.RootElement.TryGetProperty("expires_in", out var e) && e.TryGetInt32(out var s) ? s : 300;
                Remember(key, token, DateTimeOffset.UtcNow.AddSeconds(seconds));
                return token;
            }
            return null;
        }
        catch (Exception e) when (e is HttpRequestException or JsonException || (e is TaskCanceledException && !ct.IsCancellationRequested))
        {
            return null;
        }
        finally { _lock.Release(); }
    }

    /// <summary>What is kept for the key and still good (a null token: the identity service refused it a moment ago); null: ask again.</summary>
    private (string? Token, DateTimeOffset Expires)? Fresh(string key)
    {
        lock (_tokens) return _tokens.TryGetValue(key, out var entry) && entry.Expires > DateTimeOffset.UtcNow.AddMinutes(1) ? entry : null;
    }

    private void Remember(string key, string? token, DateTimeOffset expires)
    {
        lock (_tokens) _tokens[key] = (token, expires);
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
