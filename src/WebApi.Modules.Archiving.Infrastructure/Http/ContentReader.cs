using System.Net;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Archiving.UseCases;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Records;

namespace soft.square.net.WebApi.Modules.Archiving.Infrastructure.Http;

/// <summary>
/// <see cref="IContentReader"/> over Content's public read, through the gateway (<c>Archiving:ApiBaseUrl</c>): never in
/// process, modules load in isolated contexts. The read is anonymous (what readers get); the tenant goes in
/// <c>X-Tenant</c>. The body is kept as Content sent it.
/// </summary>
internal sealed class ContentReader(HttpClient http, ITenantContext tenant, IOptions<ArchivingOptions> options, ILogger<ContentReader> log) : IContentReader
{
    public async Task<string?> ReadPublishedAsync(string publicId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(options.Value.ApiBaseUrl)) return null;
        using var request = new HttpRequestMessage(HttpMethod.Get,
            options.Value.ApiBaseUrl.TrimEnd('/') + "/api/content/public/" + Uri.EscapeDataString(publicId));
        if (tenant.TenantId is { } id) request.Headers.TryAddWithoutValidation(TenancyNames.Header, id);
        try
        {
            using var response = await http.SendAsync(request, ct);
            if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone) return null;
            if (!response.IsSuccessStatusCode)
            {
                log.LogWarning("Archiving: Content answered {Status} for the public version of {PublicId}.", (int)response.StatusCode, publicId);
                return null;
            }
            return await response.Content.ReadAsStringAsync(ct);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            log.LogWarning(e, "Archiving: Content could not be reached for {PublicId}.", publicId);
            return null;
        }
    }
}
