using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Ardalis.Result;
using Microsoft.Extensions.Logging;
using soft.square.net.WebApi.Modules.Archiving.UseCases;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Central;

namespace soft.square.net.WebApi.Modules.Archiving.Infrastructure.Http;

/// <summary>
/// <see cref="IDeepStorage"/> over Storage's API (restores and the cost report), through the gateway, in the archive's own tenant with its service
/// client (restores of a file of a collection need <c>storage.archive-write</c> in the archive tenant; the cost report needs <c>storage.lifecycle</c>). Storage decides everything:
/// whether a file needs a restore, how long the copy lasts, what the prices are; the archive only asks and passes the answers on.
/// </summary>
internal sealed class DeepStoragePort(ArchiveGateway gateway, ILogger<DeepStoragePort> log) : IDeepStorage
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };
    private const string Unavailable = "Storage could not be reached; try again shortly.";
    private const string NotSet = "Archiving:ApiBaseUrl is not set: the archive cannot reach Storage.";

    public Task<Result<DeepRestore>> RequestRestoreAsync(Guid itemId, int? days, string? speed, string? reason, CancellationToken ct) =>
        SendAsync<DeepRestore>(HttpMethod.Post, "api/storage/restores", new { itemId, days, speed, reason }, "ask for the restore", ct);

    public async Task<Result<IReadOnlyList<DeepRestore>>> RestoresAsync(bool activeOnly, CancellationToken ct)
    {
        var list = await SendAsync<List<DeepRestore>>(HttpMethod.Get, $"api/storage/restores?all=true&activeOnly={activeOnly.ToString().ToLowerInvariant()}", null, "list the restores", ct);
        return list.IsSuccess ? Result<IReadOnlyList<DeepRestore>>.Success(list.Value) : list.As<IReadOnlyList<DeepRestore>>();
    }

    public async Task<Result> CancelRestoreAsync(Guid id, CancellationToken ct)
    {
        if (!gateway.Configured) return Result.Unavailable(NotSet);
        try
        {
            var http = await gateway.ClientAsync(ct);
            using var response = await http.DeleteAsync($"api/storage/restores/{id:D}", ct);
            if (response.IsSuccessStatusCode) return Result.Success();
            return (await RefusedAsync<bool>(response, "cancel the restore")).Map();
        }
        catch (Exception e) when (Quiet(e, ct))
        {
            log.LogWarning(e, "Archiving: Storage did not answer for a restore cancel.");
            return Result.Unavailable(Unavailable);
        }
    }

    public Task<Result<StorageCostReport>> CostReportAsync(string month, string by, CancellationToken ct) =>
        SendAsync<StorageCostReport>(HttpMethod.Get, $"api/storage/admin/costs?month={Uri.EscapeDataString(month)}&by={Uri.EscapeDataString(by)}", null, "read the cost report", ct);

    private async Task<Result<T>> SendAsync<T>(HttpMethod method, string path, object? body, string what, CancellationToken ct)
    {
        if (!gateway.Configured) return Result<T>.Unavailable(NotSet);
        try
        {
            var http = await gateway.ClientAsync(ct);
            using var message = new HttpRequestMessage(method, path);
            if (body is not null) message.Content = JsonContent.Create(body, options: Json);
            using var response = await http.SendAsync(message, ct);
            if (!response.IsSuccessStatusCode) return await RefusedAsync<T>(response, what);
            var value = await response.Content.ReadFromJsonAsync<T>(Json, ct);
            return value is null ? Result<T>.Unavailable("Storage answered with nothing.") : value;
        }
        catch (Exception e) when (Quiet(e, ct) || e is JsonException or NotSupportedException)
        {
            log.LogWarning(e, "Archiving: Storage did not answer ({What}).", what);
            return Result<T>.Unavailable(Unavailable);
        }
    }

    private static async Task<Result<T>> RefusedAsync<T>(HttpResponseMessage response, string what)
    {
        var detail = $"Storage refused to {what} ({(int)response.StatusCode}).";
        try
        {
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            if (json.RootElement.ValueKind == JsonValueKind.Object && json.RootElement.TryGetProperty("detail", out var d) && d.GetString() is { Length: > 0 } text) detail = text;
        }
        catch (JsonException) { }
        return response.StatusCode switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden =>
                Result<T>.Unavailable(detail + " Give the archive's service client storage.lifecycle in the archive tenant (Archiving:ServiceClientId)."),
            HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity => Result<T>.Invalid(new ValidationError(detail)),
            HttpStatusCode.NotFound => Result<T>.NotFound(detail),
            HttpStatusCode.Conflict => Result<T>.Conflict(detail),
            _ => Result<T>.Unavailable(detail)
        };
    }

    private static bool Quiet(Exception e, CancellationToken ct) => e is HttpRequestException || (e is TaskCanceledException && !ct.IsCancellationRequested);
}
