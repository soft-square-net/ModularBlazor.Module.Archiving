using System.Net.Http.Json;
using System.Text.Json;
using Ardalis.Result;
using Microsoft.Extensions.Logging;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Connector;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Requests;

namespace soft.square.net.WebApi.Modules.Archiving.Infrastructure.Http;

/// <summary><see cref="IRequestsClient"/> over the gateway: <c>/api/archiving/central/requests...</c> in the central archive's tenant, with the signed-in user's token.</summary>
internal sealed class RequestsGatewayClient(ConnectorGateway gateway, ILogger<RequestsGatewayClient> log) : IRequestsClient
{
    private const string Root = "api/archiving/central/";

    public Task<Result<AccessRequestDto>> CreateAsync(Guid assetId, RequestAccessBody body, CancellationToken ct) =>
        SendAsync<AccessRequestDto>(HttpMethod.Post, $"assets/{assetId:D}/requests", body, "ask for the original", ct);

    public Task<Result<AccessRequestPage>> ListAsync(string view, int page, int pageSize, CancellationToken ct) =>
        SendAsync<AccessRequestPage>(HttpMethod.Get, $"requests?view={Uri.EscapeDataString(view)}&page={Math.Max(1, page)}&pageSize={Math.Clamp(pageSize, 1, 200)}", null,
            "list the requests", ct);

    public Task<Result<AccessRequestDto>> OwnerDecideAsync(Guid id, OwnerDecisionBody body, CancellationToken ct) =>
        SendAsync<AccessRequestDto>(HttpMethod.Post, $"requests/{id:D}/owner-decision", body, "record the decision", ct);

    public Task<Result<AccessRequestDto>> CancelAsync(Guid id, CancellationToken ct) =>
        SendAsync<AccessRequestDto>(HttpMethod.Post, $"requests/{id:D}/cancel", null, "take the request back", ct);

    public Task<Result<AccessRequestDto>> RevokeAsync(Guid id, RevokeBody body, CancellationToken ct) =>
        SendAsync<AccessRequestDto>(HttpMethod.Post, $"requests/{id:D}/revoke", body, "end the access", ct);

    private async Task<Result<T>> SendAsync<T>(HttpMethod method, string path, object? body, string what, CancellationToken ct)
    {
        if (!gateway.Configured) return Result<T>.Unavailable(ConnectorMessages.NotConfigured);
        try
        {
            var http = await gateway.CentralAsync(CentralAuth.Caller, ct);
            if (http is null) return Result<T>.Unavailable(ConnectorGateway.ServiceUnavailable);
            using var message = new HttpRequestMessage(method, Root + path);
            if (body is not null) message.Content = JsonContent.Create(body, options: ConnectorGateway.Json);
            using var response = await http.SendAsync(message, ct);
            if (!response.IsSuccessStatusCode) return await ConnectorGateway.RefusedAsync<T>(response, what, CentralAuth.Caller);
            var value = await response.Content.ReadFromJsonAsync<T>(ConnectorGateway.Json, ct);
            return value is null ? Result<T>.Unavailable("The central archive answered with nothing.") : value;
        }
        catch (Exception e) when (ConnectorGateway.Quiet(e, ct) || e is JsonException or NotSupportedException)
        {
            log.LogWarning(e, "Archiving: the central archive did not answer ({What}).", what);
            return Result<T>.Unavailable(ConnectorGateway.Unreachable);
        }
    }
}
