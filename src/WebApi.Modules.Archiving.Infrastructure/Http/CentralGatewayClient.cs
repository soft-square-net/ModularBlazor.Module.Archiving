using System.Net.Http.Json;
using System.Text.Json;
using Ardalis.Result;
using Microsoft.Extensions.Logging;
using soft.square.net.WebApi.Modules.Archiving.UseCases;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Central;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Connector;

namespace soft.square.net.WebApi.Modules.Archiving.Infrastructure.Http;

/// <summary><see cref="ICentralClient"/> over the gateway: <c>/api/archiving/central/...</c> in the central archive's tenant.</summary>
internal sealed class CentralGatewayClient(ConnectorGateway gateway, ILogger<CentralGatewayClient> log) : ICentralClient
{
    private const string Root = "api/archiving/central/";

    public bool Configured => gateway.Configured;

    public Task<Result<DepositResult>> DepositAsync(DepositRequest request, CentralAuth auth, CancellationToken ct) =>
        SendAsync<DepositResult>(HttpMethod.Post, "deposits", request, "deposit the file", auth, ct);

    public Task<Result<AssetPage>> SearchAsync(string? text, Guid? collection, string? licence, string? contentType, string? language, int page, int pageSize, CancellationToken ct)
    {
        var query = new List<string>();
        void Add(string name, string? value) { if (!string.IsNullOrWhiteSpace(value)) query.Add($"{name}={Uri.EscapeDataString(value)}"); }
        Add("text", text);
        Add("collection", collection?.ToString("D"));
        Add("licence", licence);
        Add("contentType", contentType);
        Add("language", language);
        query.Add($"page={Math.Max(1, page)}");
        query.Add($"pageSize={Math.Clamp(pageSize, 1, 200)}");
        return SendAsync<AssetPage>(HttpMethod.Get, "catalog?" + string.Join('&', query), null, "search the central archive", CentralAuth.Caller, ct);
    }

    public Task<Result<AssetDetail>> AssetAsync(Guid id, CancellationToken ct) =>
        SendAsync<AssetDetail>(HttpMethod.Get, $"assets/{id:D}", null, "read the file", CentralAuth.Caller, ct);

    public async Task<Result<IReadOnlyList<BrowseCollection>>> CollectionsAsync(CancellationToken ct)
    {
        var list = await SendAsync<List<BrowseCollection>>(HttpMethod.Get, "browse/collections", null, "list the collections", CentralAuth.Caller, ct);
        return list.IsSuccess ? Result<IReadOnlyList<BrowseCollection>>.Success(list.Value) : list.As<IReadOnlyList<BrowseCollection>>();
    }

    public Task<Result<DownloadGrant>> DownloadAsync(Guid id, CancellationToken ct) =>
        SendAsync<DownloadGrant>(HttpMethod.Post, $"assets/{id:D}/download", null, "get the download link", CentralAuth.Caller, ct);

    public Task<Result<CopyTicket>> TicketAsync(Guid id, CancellationToken ct) =>
        SendAsync<CopyTicket>(HttpMethod.Post, $"assets/{id:D}/export-ticket", null, "get the copy ticket", CentralAuth.Caller, ct);

    private async Task<Result<T>> SendAsync<T>(HttpMethod method, string path, object? body, string what, CentralAuth auth, CancellationToken ct)
    {
        if (!gateway.Configured) return Result<T>.Unavailable(ConnectorMessages.NotConfigured);
        try
        {
            var http = await gateway.CentralAsync(auth, ct);
            if (http is null) return Result<T>.Unavailable(ConnectorGateway.ServiceUnavailable);
            using var message = new HttpRequestMessage(method, Root + path);
            if (body is not null) message.Content = JsonContent.Create(body, options: ConnectorGateway.Json);
            using var response = await http.SendAsync(message, ct);
            if (!response.IsSuccessStatusCode) return await ConnectorGateway.RefusedAsync<T>(response, what, auth);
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
