using System.Net;
using Ardalis.Result;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Modules.Archiving.UseCases;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Central;

namespace soft.square.net.WebApi.Modules.Archiving.Infrastructure.Http;

/// <summary>
/// <see cref="IAgreementSource"/> over Organization's local read API (<c>GET /api/organization/local/links</c>: the links that
/// name this tenant, with their state, capabilities and settings, from the deployment's replica), through the gateway. The
/// wire shape is Organization's <c>TenantLinkDto</c> (Organization.Contracts, A4), read here without the package so the
/// archive builds against the contract rather than a release; the capability words are the contract's stable ids.
/// </summary>
internal sealed class OrganizationAgreementSource(ArchiveGateway gateway, AgreementCache cache, IOptions<ArchivingOptions> options,
    ILogger<OrganizationAgreementSource> log) : IAgreementSource
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<IReadOnlyList<Agreement>?> ListAsync(CancellationToken ct)
    {
        if (!gateway.Configured || gateway.TenantId is not { } tenant) return null;
        if (cache.Get(tenant) is { } known) return known;
        try
        {
            var http = await gateway.ClientAsync(ct);
            using var response = await http.GetAsync("api/organization/local/links", ct);
            if (!response.IsSuccessStatusCode)
            {
                log.LogWarning("Archiving: Organization answered {Status} for the tenant's links.", (int)response.StatusCode);
                return null;
            }
            var links = await response.Content.ReadFromJsonAsync<List<LinkWire>>(Json, ct) ?? [];
            // A link carries the tenant ids of its two sides (Organization.Contracts preview.3). One an older service wrote has none:
            // only then are the deployment's seeds read to map a seed to the tenant it made.
            var tenants = links.Any(l => l.FromTenantId is not { Length: > 0 } || l.ToTenantId is not { Length: > 0 })
                ? await SeedTenantsAsync(http, ct)
                : new Dictionary<string, string>();
            string TenantOf(string? tenantId, string? seed) =>
                tenantId is { Length: > 0 } ? tenantId : seed is { Length: > 0 } && tenants.TryGetValue(seed, out var id) ? id : seed ?? "";
            IReadOnlyList<Agreement> agreements =
            [
                .. links.Select(l => new Agreement(l.Id, TenantOf(l.FromTenantId, l.FromSeedId), TenantOf(l.ToTenantId, l.ToSeedId), l.State ?? "", l.Capabilities ?? [], l.Settings?.DefaultVisibility,
                    l.Settings?.CollectionQuotaBytes, l.RequestedAt, l.DecidedAt, l.RevokedAt))
            ];
            cache.Set(tenant, agreements, TimeSpan.FromSeconds(Math.Max(0, options.Value.AgreementCacheSeconds)));
            return agreements;
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or NotSupportedException || (e is TaskCanceledException && !ct.IsCancellationRequested))
        {
            log.LogWarning(e, "Archiving: Organization could not be read for the tenant's links.");
            return null;
        }
    }

    /// <summary>
    /// Fallback for a link without tenant ids (one an older Organization service wrote, until it changes): seed id → tenant id, from the
    /// central service's deployment seeds (<c>GET /api/organization/seeds?deployment=</c>, which only the connectors' service clients may
    /// read: list this module's service client in <c>Organization:ServiceClients</c>). Needs <c>Archiving:DeploymentId</c>; without it, or
    /// when the call fails, a seed id stands for itself (the ids match when a seed is named after its tenant, as in the unit tests).
    /// </summary>
    private async Task<IReadOnlyDictionary<string, string>> SeedTenantsAsync(HttpClient http, CancellationToken ct)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (options.Value.DeploymentId is not { Length: > 0 } deployment) return map;
        try
        {
            using var response = await http.GetAsync($"api/organization/seeds?deployment={Uri.EscapeDataString(deployment)}", ct);
            if (!response.IsSuccessStatusCode)
            {
                log.LogWarning("Archiving: Organization answered {Status} for the seeds of deployment {Deployment}; seed ids are taken as tenant ids.", (int)response.StatusCode, deployment);
                return map;
            }
            foreach (var seed in await response.Content.ReadFromJsonAsync<List<SeedWire>>(Json, ct) ?? [])
                if (seed.Id is { Length: > 0 } && seed.TenantId is { Length: > 0 }) map[seed.Id] = seed.TenantId;
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or NotSupportedException)
        {
            log.LogWarning(e, "Archiving: the seeds of deployment {Deployment} could not be read.", deployment);
        }
        return map;
    }

    private sealed record SeedWire(string? Id, string? TenantId);

    private sealed record LinkWire(Guid Id, string? FromSeedId, string? ToSeedId, string? State, List<string>? Capabilities, SettingsWire? Settings,
        DateTimeOffset? RequestedAt, DateTimeOffset? DecidedAt, DateTimeOffset? RevokedAt, string? FromTenantId = null, string? ToTenantId = null);

    private sealed record SettingsWire(string? DefaultVisibility, long? CollectionQuotaBytes);
}

/// <summary>
/// <see cref="IArchiveStorage"/> over Storage's API (A3: collections and import by ticket), through the gateway, in the archive's
/// own tenant with its service client (<c>storage.lifecycle</c> and <c>storage.legal-holds</c> from the module, <c>storage.archive-read</c> for a file's link and ticket, and
/// <c>storage.archive-write</c>, granted in the archive tenant only, for collections, imports, restores and purging: never <c>storage.admin</c>). The archive never reads or writes Storage's tables.
/// </summary>
internal sealed class StorageGatewayPort(ArchiveGateway gateway, ILogger<StorageGatewayPort> log) : IArchiveStorage
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private const string Unavailable = "Storage could not be reached; try again shortly.";

    public async Task<Result<Guid>> EnsureCollectionFolderAsync(string name, CancellationToken ct)
    {
        if (!gateway.Configured) return Result<Guid>.Unavailable("Archiving:ApiBaseUrl is not set: the archive cannot reach Storage.");
        try
        {
            var http = await gateway.ClientAsync(ct);
            using var response = await http.PostAsJsonAsync("api/storage/collections", new { name }, Json, ct);
            if (response.IsSuccessStatusCode)
                return await IdOf(response, ct) is { } id ? id : Result<Guid>.Error(new ErrorList(["Storage answered without the collection's id."]));
            if (response.StatusCode == HttpStatusCode.Conflict && await FindCollectionAsync(http, name, ct) is { } existing) return existing;
            return await RefusedAsync<Guid>(response, "make the collection's folder");
        }
        catch (Exception e) when (Quiet(e, ct))
        {
            log.LogWarning(e, "Archiving: Storage did not answer for a collection folder.");
            return Result<Guid>.Unavailable(Unavailable);
        }
    }

    public async Task<Result> SetCollectionQuotaAsync(Guid folderId, long? limit, CancellationToken ct)
    {
        if (!gateway.Configured) return Result.Unavailable("Archiving:ApiBaseUrl is not set: the archive cannot reach Storage.");
        try
        {
            var http = await gateway.ClientAsync(ct);
            using var response = await http.PutAsJsonAsync($"api/storage/collections/{folderId:D}/quota", new { limit }, Json, ct);
            if (response.IsSuccessStatusCode) return Result.Success();
            return (await RefusedAsync<bool>(response, "set the collection's quota")).Map();
        }
        catch (Exception e) when (Quiet(e, ct))
        {
            log.LogWarning(e, "Archiving: Storage did not answer for a collection quota.");
            return Result.Unavailable(Unavailable);
        }
    }

    public async Task<CollectionUsage?> CollectionUsageAsync(Guid folderId, CancellationToken ct)
    {
        if (!gateway.Configured) return null;
        try
        {
            var http = await gateway.ClientAsync(ct);
            using var response = await http.GetAsync($"api/storage/collections/{folderId:D}/quota", ct);
            if (!response.IsSuccessStatusCode) return null;
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            var r = json.RootElement;
            long Number(string name) => r.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) ? n : 0;
            long? limit = r.TryGetProperty("limit", out var l) && l.ValueKind == JsonValueKind.Number && l.TryGetInt64(out var n2) ? n2 : null;
            return new CollectionUsage(limit, Number("used"), Number("pending"));
        }
        catch (Exception e) when (Quiet(e, ct) || e is JsonException)
        {
            log.LogWarning(e, "Archiving: Storage did not answer for a collection's use.");
            return null;
        }
    }

    public async Task<Result<Guid>> StartImportAsync(string ticket, Guid folderId, string name, CancellationToken ct)
    {
        if (!gateway.Configured) return Result<Guid>.Unavailable("Archiving:ApiBaseUrl is not set: the archive cannot reach Storage.");
        try
        {
            var http = await gateway.ClientAsync(ct);
            using var response = await http.PostAsJsonAsync("api/storage/imports", new { ticket, folderId, name, conflict = "KeepBoth" }, Json, ct);
            if (!response.IsSuccessStatusCode) return await RefusedAsync<Guid>(response, "import the file");
            return await IdOf(response, ct) is { } id ? id : Result<Guid>.Error(new ErrorList(["Storage answered without the import's id."]));
        }
        catch (Exception e) when (Quiet(e, ct))
        {
            log.LogWarning(e, "Archiving: Storage did not answer for an import.");
            return Result<Guid>.Unavailable(Unavailable);
        }
    }

    public async Task<ImportState?> ImportAsync(Guid importId, CancellationToken ct)
    {
        if (!gateway.Configured) return null;
        try
        {
            var http = await gateway.ClientAsync(ct);
            using var response = await http.GetAsync($"api/storage/imports/{importId}", ct);
            if (!response.IsSuccessStatusCode) return response.StatusCode == HttpStatusCode.NotFound ? new ImportState(importId, ImportPhase.Failed, null, 0, null, "Storage has no such import.") : null;
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            var root = json.RootElement;
            var phase = Text(root, "status")?.ToLowerInvariant() switch
            {
                "completed" => ImportPhase.Completed,
                "failed" => ImportPhase.Failed,
                "running" => ImportPhase.Running,
                _ => ImportPhase.Pending
            };
            Guid? item = Text(root, "itemId") is { } i && Guid.TryParse(i, out var g) ? g : null;
            return new ImportState(importId, phase, item, root.TryGetProperty("size", out var size) && size.TryGetInt64(out var bytes) ? bytes : 0,
                Text(root, "sha256"), Text(root, "lastError"));
        }
        catch (Exception e) when (Quiet(e, ct) || e is JsonException)
        {
            log.LogWarning(e, "Archiving: Storage did not answer for import {Import}.", importId);
            return null;
        }
    }

    public async Task<Result<UseCases.Connector.DownloadGrant>> DownloadLinkAsync(Guid itemId, string fileName, CancellationToken ct)
    {
        if (!gateway.Configured) return Result<UseCases.Connector.DownloadGrant>.Unavailable("Archiving:ApiBaseUrl is not set: the archive cannot reach Storage.");
        try
        {
            var http = await gateway.ClientAsync(ct);
            using var response = await http.GetAsync($"api/storage/items/{itemId:D}/link", ct);
            if (!response.IsSuccessStatusCode) return await RefusedAsync<UseCases.Connector.DownloadGrant>(response, "make the download link");
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            var url = Text(json.RootElement, "url");
            if (string.IsNullOrWhiteSpace(url)) return Result<UseCases.Connector.DownloadGrant>.Unavailable("Storage answered without a link.");
            var expires = json.RootElement.TryGetProperty("expiresAt", out var e) && e.TryGetDateTimeOffset(out var at) ? at : DateTimeOffset.UtcNow.AddMinutes(5);
            return new UseCases.Connector.DownloadGrant(url, expires, fileName);
        }
        catch (Exception e) when (Quiet(e, ct) || e is JsonException)
        {
            log.LogWarning(e, "Archiving: Storage did not answer for a download link.");
            return Result<UseCases.Connector.DownloadGrant>.Unavailable(Unavailable);
        }
    }

    public async Task<Result<UseCases.Connector.CopyTicket>> ExportTicketAsync(Guid itemId, string forTenant, CancellationToken ct)
    {
        if (!gateway.Configured) return Result<UseCases.Connector.CopyTicket>.Unavailable("Archiving:ApiBaseUrl is not set: the archive cannot reach Storage.");
        try
        {
            var http = await gateway.ClientAsync(ct);
            using var response = await http.PostAsJsonAsync($"api/storage/items/{itemId:D}/export-ticket", new { forTenant }, Json, ct);
            if (!response.IsSuccessStatusCode) return await RefusedAsync<UseCases.Connector.CopyTicket>(response, "make the export ticket");
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            var r = json.RootElement;
            return new UseCases.Connector.CopyTicket(Text(r, "ticket") ?? "", Text(r, "fileName") ?? itemId.ToString("N"),
                r.TryGetProperty("size", out var size) && size.TryGetInt64(out var bytes) ? bytes : 0, Text(r, "sha256") ?? "");
        }
        catch (Exception e) when (Quiet(e, ct) || e is JsonException)
        {
            log.LogWarning(e, "Archiving: Storage did not answer for an export ticket.");
            return Result<UseCases.Connector.CopyTicket>.Unavailable(Unavailable);
        }
    }

    /// <summary>
    /// An existing collection by name: <c>GET /collections/by-name</c> (<c>storage.archive-write</c>, one answer, no listing); on a Storage that does not have it yet,
    /// the shared root's children (<c>GET /roots</c>, <c>GET /folders/{id}/items</c>), which needs more than the narrow right (a Storage admin).
    /// </summary>
    private static async Task<Guid?> FindCollectionAsync(HttpClient http, string name, CancellationToken ct)
    {
        using var byName = await http.GetAsync($"api/storage/collections/by-name?name={Uri.EscapeDataString(name)}", ct);
        if (byName.IsSuccessStatusCode)
        {
            using var json = JsonDocument.Parse(await byName.Content.ReadAsStringAsync(ct));
            if (Text(json.RootElement, "id") is { } id && Guid.TryParse(id, out var guid)) return guid;
        }
        return await FindFolderAsync(http, name, ct);
    }

    /// <summary>An existing collection folder by name: the shared root's children (<c>GET /roots</c>, <c>GET /folders/{id}/items</c>).</summary>
    private static async Task<Guid?> FindFolderAsync(HttpClient http, string name, CancellationToken ct)
    {
        using var roots = await http.GetAsync("api/storage/roots", ct);
        if (!roots.IsSuccessStatusCode) return null;
        using var rootsJson = JsonDocument.Parse(await roots.Content.ReadAsStringAsync(ct));
        var shared = Items(rootsJson.RootElement).FirstOrDefault(r => string.Equals(Text(r, "role"), "Root", StringComparison.OrdinalIgnoreCase));
        if (shared.ValueKind != JsonValueKind.Object || Text(shared, "id") is not { } rootId) return null;
        using var listing = await http.GetAsync($"api/storage/folders/{rootId}/items", ct);
        if (!listing.IsSuccessStatusCode) return null;
        using var listingJson = JsonDocument.Parse(await listing.Content.ReadAsStringAsync(ct));
        var match = Items(listingJson.RootElement).FirstOrDefault(i => string.Equals(Text(i, "name"), name, StringComparison.OrdinalIgnoreCase)
                                                                      && string.Equals(Text(i, "role"), "Collection", StringComparison.OrdinalIgnoreCase));
        return match.ValueKind == JsonValueKind.Object && Text(match, "id") is { } id && Guid.TryParse(id, out var guid) ? guid : null;
    }

    /// <summary>The objects of a JSON array, or of the first array property of an object (<c>items</c>, <c>roots</c>).</summary>
    private static IEnumerable<JsonElement> Items(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Array) return element.EnumerateArray().ToList();
        if (element.ValueKind == JsonValueKind.Object)
            foreach (var property in element.EnumerateObject())
                if (property.Value.ValueKind == JsonValueKind.Array) return property.Value.EnumerateArray().ToList();
        return [];
    }

    private static async Task<Guid?> IdOf(HttpResponseMessage response, CancellationToken ct)
    {
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        return Text(json.RootElement, "id") is { } id && Guid.TryParse(id, out var guid) ? guid : null;
    }

    private static string? Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value)
            ? value.ValueKind == JsonValueKind.String ? value.GetString() : value.ValueKind is JsonValueKind.Number ? value.GetRawText() : null
            : null;

    /// <summary>Storage's refusal as a result: what it said (a problem's detail), never the caller's secrets.</summary>
    private static async Task<Result<T>> RefusedAsync<T>(HttpResponseMessage response, string what)
    {
        var detail = $"Storage refused to {what} ({(int)response.StatusCode}).";
        try
        {
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            if (Text(json.RootElement, "detail") is { Length: > 0 } text) detail += " " + text;
        }
        catch (JsonException) { }
        return response.StatusCode switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden =>
                Result<T>.Unavailable(detail + " Give the archive's service client storage.lifecycle, storage.archive-read and, in the archive tenant, storage.archive-write (Archiving:ServiceClientId)."),
            HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity => Result<T>.Invalid(new ValidationError(detail)),
            HttpStatusCode.Conflict => Result<T>.Conflict(detail),
            _ => Result<T>.Unavailable(detail)
        };
    }

    private static bool Quiet(Exception e, CancellationToken ct) =>
        e is HttpRequestException || (e is TaskCanceledException && !ct.IsCancellationRequested);
}
