using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Ardalis.Result;
using Microsoft.Extensions.Logging;
using soft.square.net.WebApi.Modules.Archiving.UseCases;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Connector;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Retention;

namespace soft.square.net.WebApi.Modules.Archiving.Infrastructure.Http;

/// <summary>
/// <see cref="IRetentionStorage"/> over Storage's API (holds and delete), through the gateway, in the archive's own tenant with its service client
/// (<c>storage.lifecycle</c> to hold, <c>storage.legal-holds</c> to release a legal hold; the manifest asks the host for both). Storage is the one
/// that refuses to delete a held file: the archive only asks.
/// </summary>
internal sealed class StorageHoldsPort(ArchiveGateway gateway, ILogger<StorageHoldsPort> log) : IRetentionStorage
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private const string Unavailable = "Storage could not be reached; try again shortly.";
    private const string NotSet = "Archiving:ApiBaseUrl is not set: the archive cannot reach Storage.";

    public async Task<Result<Guid>> PlaceLegalHoldAsync(Guid itemId, string reference, string reason, CancellationToken ct)
    {
        if (!gateway.Configured) return Result<Guid>.Unavailable(NotSet);
        try
        {
            var http = await gateway.ClientAsync(ct);
            using var response = await http.PostAsJsonAsync($"api/storage/items/{itemId:D}/holds",
                new { fileVersion = (int?)null, owner = "archiving", reference, reason, legal = true }, Json, ct);
            if (!response.IsSuccessStatusCode) return await RefusedAsync<Guid>(response, "place the hold");
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            return json.RootElement.ValueKind == JsonValueKind.Object && json.RootElement.TryGetProperty("id", out var id) && Guid.TryParse(id.GetString(), out var guid)
                ? guid
                : Result<Guid>.Unavailable("Storage answered without the hold's id.");
        }
        catch (Exception e) when (Quiet(e, ct))
        {
            log.LogWarning(e, "Archiving: Storage did not answer for a hold.");
            return Result<Guid>.Unavailable(Unavailable);
        }
    }

    public async Task<Result> ReleaseHoldAsync(Guid holdId, CancellationToken ct)
    {
        if (!gateway.Configured) return Result.Unavailable(NotSet);
        try
        {
            var http = await gateway.ClientAsync(ct);
            using var response = await http.DeleteAsync($"api/storage/holds/{holdId:D}", ct);
            if (response.IsSuccessStatusCode || response.StatusCode == HttpStatusCode.NotFound) return Result.Success();
            return (await RefusedAsync<bool>(response, "release the hold")).Map();
        }
        catch (Exception e) when (Quiet(e, ct))
        {
            log.LogWarning(e, "Archiving: Storage did not answer for a hold release.");
            return Result.Unavailable(Unavailable);
        }
    }

    public async Task<Result> PurgeAsync(Guid itemId, CancellationToken ct)
    {
        if (!gateway.Configured) return Result.Unavailable(NotSet);
        try
        {
            var http = await gateway.ClientAsync(ct);
            using var response = await http.PostAsJsonAsync("api/storage/items/delete", new { ids = new[] { itemId }, permanent = true }, Json, ct);
            if (response.StatusCode == HttpStatusCode.NotFound) return Result.Success(); // already gone
            if (!response.IsSuccessStatusCode) return (await RefusedAsync<bool>(response, "delete the file")).Map();
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            // A batch answers 200 with what failed: a held file, a missing right, ...
            if (json.RootElement.ValueKind == JsonValueKind.Object && json.RootElement.TryGetProperty("failed", out var failed) && failed.ValueKind == JsonValueKind.Array
                && failed.EnumerateArray().FirstOrDefault() is { ValueKind: JsonValueKind.Object } first)
            {
                var message = first.TryGetProperty("message", out var m) && m.GetString() is { Length: > 0 } text ? text
                    : first.TryGetProperty("reason", out var r) && r.GetString() is { Length: > 0 } why ? why : "Storage did not delete the file.";
                return message.Contains("not found", StringComparison.OrdinalIgnoreCase) ? Result.Success() : Result.Conflict(message);
            }
            return Result.Success();
        }
        catch (Exception e) when (Quiet(e, ct) || e is JsonException)
        {
            log.LogWarning(e, "Archiving: Storage did not answer for a purge.");
            return Result.Unavailable(Unavailable);
        }
    }

    private static async Task<Result<T>> RefusedAsync<T>(HttpResponseMessage response, string what)
    {
        var detail = $"Storage refused to {what} ({(int)response.StatusCode}).";
        try
        {
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            if (json.RootElement.ValueKind == JsonValueKind.Object && json.RootElement.TryGetProperty("detail", out var d) && d.GetString() is { Length: > 0 } text) detail += " " + text;
        }
        catch (JsonException) { }
        return response.StatusCode switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden =>
                Result<T>.Unavailable(detail + " Give the archive's service client storage.lifecycle and storage.legal-holds (Archiving:ServiceClientId)."),
            HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity => Result<T>.Invalid(new ValidationError(detail)),
            HttpStatusCode.Conflict => Result<T>.Conflict(detail),
            _ => Result<T>.Unavailable(detail)
        };
    }

    private static bool Quiet(Exception e, CancellationToken ct) => e is HttpRequestException || (e is TaskCanceledException && !ct.IsCancellationRequested);
}

/// <summary>Result helpers for the typed refusals above.</summary>
internal static class RefusalExtensions
{
    /// <summary>The same refusal without a value.</summary>
    public static Result Map<T>(this Result<T> refusal) => refusal.Status switch
    {
        ResultStatus.Invalid => Result.Invalid([.. refusal.ValidationErrors]),
        ResultStatus.Conflict => Result.Conflict([.. refusal.Errors]),
        ResultStatus.Forbidden => Result.Forbidden(),
        ResultStatus.NotFound => Result.NotFound([.. refusal.Errors]),
        _ => Result.Unavailable([.. refusal.Errors])
    };
}

/// <summary><see cref="IRetentionCentral"/> over the gateway: notices and the owner's purge decisions, to <c>/api/archiving/central/...</c> in the central archive's tenant.</summary>
internal sealed class RetentionCentralClient(ConnectorGateway gateway, ILogger<RetentionCentralClient> log) : IRetentionCentral
{
    private const string Root = "api/archiving/central/";

    public bool Configured => gateway.Configured;

    public Task<Result<NoticeResult>> NoticeAsync(NoticeRequest request, CentralAuth auth, CancellationToken ct) =>
        SendAsync<NoticeResult>(HttpMethod.Post, "notices", request, "tell the central archive", auth, ct);

    public async Task<Result<IReadOnlyList<PurgeRequestDto>>> OwnerPurgesAsync(CancellationToken ct)
    {
        var list = await SendAsync<List<PurgeRequestDto>>(HttpMethod.Get, "owner/purges", null, "list the purge requests", CentralAuth.Caller, ct);
        return list.IsSuccess ? Result<IReadOnlyList<PurgeRequestDto>>.Success(list.Value) : list.As<IReadOnlyList<PurgeRequestDto>>();
    }

    public Task<Result<PurgeRequestDto>> OwnerDecisionAsync(Guid id, bool approve, string? reason, CancellationToken ct) =>
        SendAsync<PurgeRequestDto>(HttpMethod.Post, $"owner/purges/{id:D}/{(approve ? "approve" : "reject")}", new { reason }, "answer the purge request", CentralAuth.Caller, ct);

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
