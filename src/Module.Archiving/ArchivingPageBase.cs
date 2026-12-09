using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.WebAssembly.Authentication;
using Microsoft.Extensions.Localization;
using soft.square.net.ModularBlazor.Abstractions;
using soft.square.net.ModularBlazor.Abstractions.MudTail;
using soft.square.net.WebApi.Modules.Archiving.Client;

namespace soft.square.net.Module.Archiving;

/// <summary>
/// What every page of this module shares: the API client on the host's "WebApi" HttpClient (the gateway, with the
/// access token), one-call-at-a-time state and readable error messages.
/// </summary>
public abstract class ArchivingPageBase : ComponentBase
{
    [Inject] protected IHttpClientFactory HttpClients { get; set; } = default!;
    [Inject] protected MudTailRuntime MudTail { get; set; } = default!;
    [Inject] protected NavigationManager Nav { get; set; } = default!;
    [Inject] private IStringLocalizerFactory Texts { get; set; } = default!;

    private IStringLocalizer? _l;
    /// <summary>The page's texts in the user's language (i18n/{culture}.json; the key is the English text).</summary>
    protected IStringLocalizer L => _l ??= Texts.Create(GetType());

    /// <summary>The module's routes (/api/archiving/...) reach the pool that runs the module through the gateway.</summary>
    protected ArchivingClient Api => new(HttpClients.CreateClient(HttpClientNames.WebApi));

    protected bool Busy { get; private set; }
    protected string? Error { get; set; }

    /// <summary>Runs one API call: busy flag, error message and toast, and <paramref name="then"/> when it succeeded.</summary>
    protected async Task<bool> RunAsync(Func<Task> call, Func<Task>? then = null, bool toast = true)
    {
        Busy = true;
        Error = null;
        StateHasChanged();
        try
        {
            await call();
        }
        catch (AccessTokenNotAvailableException ex)
        {
            ex.Redirect(); // the session ended: sign in again and come back
            return false;
        }
        catch (Exception ex)
        {
            Error = Describe(ex);
            if (toast) await MudTail.ToastAsync(Error, "error");
            return false;
        }
        finally
        {
            Busy = false;
            StateHasChanged();
        }

        if (then is not null) await then();
        StateHasChanged();
        return true;
    }

    protected string Describe(Exception ex) => ex switch
    {
        ArchivingApiException { StatusCode: 400 } api when Mentions(api, "tenant") =>
            L["400: no tenant. The archive belongs to a tenant: sign in to one (your organisation) to use it."],
        ArchivingApiException { StatusCode: 401 } => L["401: the gateway did not accept the access token. Sign in again."],
        ArchivingApiException { StatusCode: 403 } api =>
            $"403: {ProblemDetail(api) ?? L["your account lacks the permission for this (archiving.* in this tenant)."]}",
        ArchivingApiException { StatusCode: 404 } api => $"404: {ProblemDetail(api) ?? L["not found."]}",
        ArchivingApiException { StatusCode: 409 } api => $"409: {ProblemDetail(api) ?? L["someone changed it meanwhile. Reload and try again."]}",
        ArchivingApiException api => $"{api.StatusCode}: {ProblemDetail(api) ?? FirstLine(api.Response) ?? FirstLine(api.Message)}",
        HttpRequestException http => L["The gateway is not reachable ({0}).", http.Message],
        _ => ex.Message,
    };

    /// <summary>
    /// A message the server worded in English, in the user's language when the module knows its code (<c>msg.{code}</c> in i18n, the arguments
    /// as {0}, {1}); else the server's own text.
    /// </summary>
    protected string Msg(string? code, IEnumerable<string>? args, string? fallback)
    {
        if (!string.IsNullOrEmpty(code))
        {
            var text = L["msg." + code, [.. (args ?? []).Cast<object>()]];
            if (!text.ResourceNotFound) return text.Value;
        }
        return fallback ?? "";
    }

    /// <summary>The "detail" (else "title") of a problem-details response body, if it is one.</summary>
    private string? ProblemDetail(ArchivingApiException api)
    {
        if (string.IsNullOrWhiteSpace(api.Response) || !api.Response.TrimStart().StartsWith('{')) return null;
        try
        {
            using var json = System.Text.Json.JsonDocument.Parse(api.Response);
            if (json.RootElement.TryGetProperty("code", out var code) && code.ValueKind == System.Text.Json.JsonValueKind.String)
            {
                var args = json.RootElement.TryGetProperty("args", out var list) && list.ValueKind == System.Text.Json.JsonValueKind.Array
                    ? list.EnumerateArray().Select(a => a.GetString() ?? "").ToList() : [];
                var detail = json.RootElement.TryGetProperty("detail", out var d) ? d.GetString() : null;
                var translated = Msg(code.GetString(), args, null);
                if (translated.Length > 0) return translated;
                if (detail is { Length: > 0 }) return detail;
            }
            foreach (var name in new[] { "detail", "title" })
                if (json.RootElement.TryGetProperty(name, out var value) && value.GetString() is { Length: > 0 } text)
                    return text;
        }
        catch (System.Text.Json.JsonException) { }
        return null;
    }

    private static bool Mentions(ArchivingApiException api, string word) =>
        (api.Response ?? "").Contains(word, StringComparison.OrdinalIgnoreCase);

    private static string? FirstLine(string? text)
        => string.IsNullOrWhiteSpace(text) ? null : text.Split('\n', 2)[0].Trim();

    protected static string When(DateTimeOffset? at) => at?.ToLocalTime().ToString("yyyy-MM-dd HH:mm") ?? "";
}
