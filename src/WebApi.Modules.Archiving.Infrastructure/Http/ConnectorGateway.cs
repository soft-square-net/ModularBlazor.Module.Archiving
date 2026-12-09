using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using Ardalis.Result;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Archiving.UseCases;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Connector;

namespace soft.square.net.WebApi.Modules.Archiving.Infrastructure.Http;

/// <summary>
/// The connector's calls, through the gateway (<c>Archiving:ApiBaseUrl</c>): to this publication's own modules (Storage, Media) and to the
/// central archive's tenant. A call carries either the signed-in user's own token (the user's rights apply, and the host admits it to the
/// centre as a cross-tenant call) or the module's service client (<see cref="ArchiveServiceToken"/>). For the centre the service
/// client asks for a token <em>bound to this tenant</em> (Platform preview.34, <c>Identity:ServiceClients:n:BoundTenants</c> naming this tenant), which the
/// centre accepts as a call from this publication; without it the plain token has no tenant and the centre refuses it, so a rule's deposit waits for "Send now").
/// </summary>
internal sealed class ConnectorGateway(IHttpClientFactory clients, IHttpContextAccessor accessor, ITenantContext tenant, ArchiveServiceToken service, IOptions<ArchivingOptions> options)
{
    public const string ClientName = "archiving-connector";

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    public bool Configured => !string.IsNullOrWhiteSpace(options.Value.ApiBaseUrl) && !string.IsNullOrWhiteSpace(options.Value.CentralTenant);

    public bool GatewaySet => !string.IsNullOrWhiteSpace(options.Value.ApiBaseUrl);

    public string? CentralTenant => string.IsNullOrWhiteSpace(options.Value.CentralTenant) ? null : options.Value.CentralTenant.Trim();

    /// <summary>A client for this publication's own tenant; null when the service client was asked for and is not set up (or not answering).</summary>
    public Task<HttpClient?> OwnAsync(CentralAuth auth, CancellationToken ct) => ForAsync(tenant.TenantId, auth, ct);

    /// <summary>A client for the central archive's tenant.</summary>
    public Task<HttpClient?> CentralAsync(CentralAuth auth, CancellationToken ct) =>
        ForAsync(CentralTenant, auth, ct, bindTo: string.Equals(CentralTenant, tenant.TenantId, StringComparison.OrdinalIgnoreCase) ? null : tenant.TenantId);

    private async Task<HttpClient?> ForAsync(string? forTenant, CentralAuth auth, CancellationToken ct, string? bindTo = null)
    {
        var http = clients.CreateClient(ClientName);
        http.BaseAddress = new Uri(options.Value.ApiBaseUrl!.TrimEnd('/') + "/");
        if (auth == CentralAuth.Service)
        {
            // A token bound to this tenant for the centre; when the identity service does not give one (older, or this tenant is not in the
            // client's list) the plain token is used as before.
            var token = bindTo is not null ? await service.GetAsync(ct, bindTo) ?? await service.GetAsync(ct) : await service.GetAsync(ct);
            if (token is null) return null;
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }
        else if (accessor.HttpContext?.Request.Headers.Authorization.ToString() is { Length: > 0 } authorization)
            http.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", authorization);
        if (forTenant is not null) http.DefaultRequestHeaders.TryAddWithoutValidation(TenancyNames.Header, forTenant);
        var request = accessor.HttpContext?.Request.Headers["X-Request-Id"].ToString();
        http.DefaultRequestHeaders.TryAddWithoutValidation("X-Request-Id", string.IsNullOrWhiteSpace(request) ? Guid.NewGuid().ToString("N") : request);
        return http;
    }

    public const string ServiceUnavailable = "The archive's service client is not set up (Archiving:ServiceAuthority, ServiceClientId and the host's ServiceClientSecret) or the identity service did not answer.";
    public const string Unreachable = "The gateway could not be reached; try again shortly.";

    /// <summary>A failed response as a result: what the other side said (a problem's detail), by status. The service client's refusals wait (the centre may not take it yet).</summary>
    public static async Task<Result<T>> RefusedAsync<T>(HttpResponseMessage response, string what, CentralAuth auth)
    {
        var detail = $"Could not {what} ({(int)response.StatusCode}).";
        try
        {
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            if (json.RootElement.ValueKind == JsonValueKind.Object && json.RootElement.TryGetProperty("detail", out var d) && d.GetString() is { Length: > 0 } text)
                detail = text;
        }
        catch (JsonException) { }
        if (auth == CentralAuth.Service && response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.BadRequest)
            return Result<T>.Unavailable($"{detail} (the service client's call was not accepted)");
        return response.StatusCode switch
        {
            HttpStatusCode.Unauthorized => Result<T>.Unauthorized(detail),
            HttpStatusCode.Forbidden => Result<T>.Forbidden(detail),
            HttpStatusCode.NotFound or HttpStatusCode.Gone => Result<T>.NotFound(detail),
            HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity => Result<T>.Invalid(new ValidationError(detail)),
            HttpStatusCode.Conflict => Result<T>.Conflict(detail),
            _ => Result<T>.Unavailable(detail)
        };
    }

    public static bool Quiet(Exception e, CancellationToken ct) => e is HttpRequestException || (e is TaskCanceledException && !ct.IsCancellationRequested);
}
