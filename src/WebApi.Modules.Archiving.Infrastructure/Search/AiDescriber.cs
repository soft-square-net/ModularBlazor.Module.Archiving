using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Ardalis.Result;
using Microsoft.Extensions.Logging;
using soft.square.net.WebApi.Modules.Archiving.Infrastructure.Http;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Search;

namespace soft.square.net.WebApi.Modules.Archiving.Infrastructure.Search;

/// <summary>
/// <see cref="IAssetDescriber"/> over the Ai module's media describe job (<c>POST /api/ai/media/describe</c>, then
/// <c>GET /api/ai/jobs/{id}</c> and <c>/result</c>), through the gateway, as the curator: Ai reads the file from Media in the archive's tenant
/// with the caller's token and needs <c>ai.use</c>. The tenant's AI policy for <c>media</c> decides which model runs, or none. Nothing is
/// saved by Ai: what comes back is a proposal (<c>media</c> patch: texts of empty fields; <c>keywords</c> patch: names).
/// </summary>
internal sealed class AiDescriber(ArchiveGateway gateway, ILogger<AiDescriber> log) : IAssetDescriber
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private const string Unreachable = "The assistant (the Ai module) could not be reached; try again shortly.";

    public async Task<Result<DescribeStarted>> StartAsync(Guid fileId, string culture, IReadOnlyList<DescribeSource> current, CancellationToken ct)
    {
        if (!gateway.Configured) return Result<DescribeStarted>.Unavailable("Archiving:ApiBaseUrl is not set: the archive cannot reach the Ai module.");
        try
        {
            var http = await gateway.ClientAsync(ct, asCaller: true);
            // Ai's texts are Media's: the archive's title is the caption. Given texts stand for the saved ones, so only empty fields are proposed.
            var texts = current.Select(t => new { language = t.Language, description = t.Description, altText = (string?)null, caption = t.Title, credit = t.Credit });
            using var response = await http.PostAsJsonAsync("api/ai/media/describe", new { fileId, culture, texts }, Json, ct);
            if (!response.IsSuccessStatusCode) return await RefusedAsync<DescribeStarted>(response);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            var root = json.RootElement;
            return Text(root, "jobId") is { Length: > 0 } id
                ? new DescribeStarted(id, Text(root, "servedBy"), Text(root, "note"))
                : Result<DescribeStarted>.Unavailable("The assistant answered without a job.");
        }
        catch (Exception e) when (Quiet(e, ct))
        {
            log.LogWarning(e, "Archiving: the Ai module did not answer for a describe job.");
            return Result<DescribeStarted>.Unavailable(Unreachable);
        }
    }

    public async Task<Result<AiOutcome>> OutcomeAsync(string jobId, CancellationToken ct)
    {
        if (!gateway.Configured) return Result<AiOutcome>.Unavailable("Archiving:ApiBaseUrl is not set: the archive cannot reach the Ai module.");
        var id = Uri.EscapeDataString(jobId);
        try
        {
            var http = await gateway.ClientAsync(ct, asCaller: true);
            using (var status = await http.GetAsync($"api/ai/jobs/{id}", ct))
            {
                if (status.StatusCode == HttpStatusCode.NotFound) return Result<AiOutcome>.NotFound("The assistant has no such job (it may have expired).");
                if (!status.IsSuccessStatusCode) return await RefusedAsync<AiOutcome>(status);
                using var view = JsonDocument.Parse(await status.Content.ReadAsStringAsync(ct));
                var state = Text(view.RootElement, "status");
                if (state is "failed" or "cancelled")
                    return new AiOutcome(AiOutcome.Failed, Text(view.RootElement, "error") ?? "The assistant did not finish.", Text(view.RootElement, "servedBy"), [], []);
                if (state != "done") return new AiOutcome(AiOutcome.Running, null, Text(view.RootElement, "servedBy"), [], []);
            }

            using var response = await http.GetAsync($"api/ai/jobs/{id}/result", ct);
            if (response.StatusCode == HttpStatusCode.Conflict) return new AiOutcome(AiOutcome.Running, null, null, [], []);
            if (!response.IsSuccessStatusCode) return await RefusedAsync<AiOutcome>(response);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            return Parse(json.RootElement);
        }
        catch (Exception e) when (Quiet(e, ct) || e is JsonException)
        {
            log.LogWarning(e, "Archiving: the Ai module did not answer for a describe result.");
            return Result<AiOutcome>.Unavailable(Unreachable);
        }
    }

    /// <summary>Ai's result: <c>patches[]</c> with a <c>media</c> patch (<c>fields[{field, language, value, basis}]</c>) and a <c>keywords</c> patch (<c>candidates[{label, culture}]</c>), and <c>issues[]</c>.</summary>
    internal static AiOutcome Parse(JsonElement result)
    {
        var texts = new List<AiText>();
        var keywords = new List<AiKeyword>();
        if (result.TryGetProperty("patches", out var patches) && patches.ValueKind == JsonValueKind.Array)
            foreach (var patch in patches.EnumerateArray())
            {
                if (patch.TryGetProperty("media", out var media) && media.ValueKind == JsonValueKind.Object
                    && media.TryGetProperty("fields", out var fields) && fields.ValueKind == JsonValueKind.Array)
                    foreach (var f in fields.EnumerateArray())
                        if (Text(f, "field") is { } field && Text(f, "language") is { } language && Text(f, "value") is { } value)
                            texts.Add(new AiText(field, language, value, Text(f, "basis")));
                if (patch.TryGetProperty("keywords", out var kw) && kw.ValueKind == JsonValueKind.Object
                    && kw.TryGetProperty("candidates", out var candidates) && candidates.ValueKind == JsonValueKind.Array)
                    foreach (var c in candidates.EnumerateArray())
                        if (Text(c, "label") is { } label) keywords.Add(new AiKeyword(label, Text(c, "culture") ?? "und"));
            }
        var note = Text(result, "note");
        if (result.TryGetProperty("issues", out var issues) && issues.ValueKind == JsonValueKind.Array && issues.GetArrayLength() > 0 && texts.Count + keywords.Count == 0)
            note = Text(issues[0], "message") ?? note;
        return new AiOutcome(AiOutcome.Done, note, Text(result, "servedBy"), texts, keywords);
    }

    private static string? Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static async Task<Result<T>> RefusedAsync<T>(HttpResponseMessage response)
    {
        var detail = $"The assistant refused ({(int)response.StatusCode}).";
        try
        {
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            if (Text(json.RootElement, "detail") is { Length: > 0 } text) detail += " " + text;
        }
        catch (JsonException) { }
        return response.StatusCode switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => Result<T>.Forbidden(detail + " Describing needs ai.use and the Ai module's media policy."),
            HttpStatusCode.NotFound => Result<T>.NotFound(detail),
            HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity => Result<T>.Invalid(new ValidationError(detail)),
            HttpStatusCode.Conflict => Result<T>.Conflict(detail),
            _ => Result<T>.Unavailable(detail)
        };
    }

    private static bool Quiet(Exception e, CancellationToken ct) => e is HttpRequestException || (e is TaskCanceledException && !ct.IsCancellationRequested);
}
