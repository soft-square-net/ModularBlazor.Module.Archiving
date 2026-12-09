using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using soft.square.net.ModularBlazor.Abstractions;
using soft.square.net.ModularBlazor.Abstractions.MudTail;

namespace soft.square.net.Module.Archiving.Tests.Components;

/// <summary>The gateway, faked: answers each "/api/archiving/..." path with canned JSON and remembers what it was asked.</summary>
internal sealed class FakeGateway : HttpMessageHandler
{
    public Dictionary<string, string> Answers { get; } = [];
    public List<(HttpMethod Method, string Path, string? Body)> Calls { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var path = request.RequestUri!.AbsolutePath;
        Calls.Add((request.Method, path, request.Content is null ? null : await request.Content.ReadAsStringAsync(ct)));
        var key = Answers.Keys.Where(path.EndsWith).OrderByDescending(k => k.Length).FirstOrDefault();
        if (key is null) return new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{\"detail\":\"nothing here\"}", Encoding.UTF8, "application/json") };
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Answers[key], new MediaTypeHeaderValue("application/json")) };
    }
}

internal sealed class FakeHttpClients(HttpClient client) : IHttpClientFactory
{
    public HttpClient CreateClient(string name) => client;
}

/// <summary>Echoes the English key as the text (no translation), like a missing ar.json key.</summary>
internal sealed class KeyLocalizerFactory : IStringLocalizerFactory
{
    public IStringLocalizer Create(Type resourceSource) => new KeyLocalizer();
    public IStringLocalizer Create(string baseName, string location) => new KeyLocalizer();

    private sealed class KeyLocalizer : IStringLocalizer
    {
        public LocalizedString this[string name] => new(name, name, true);
        public LocalizedString this[string name, params object[] arguments] => new(name, string.Format(name, arguments), true);
        public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) => [];
    }
}

/// <summary>A localizer with a few texts (the rest is not found, so the page falls back to the key or the server's text).</summary>
internal sealed class ArabicLocalizerFactory(Dictionary<string, string> texts) : IStringLocalizerFactory
{
    public IStringLocalizer Create(Type resourceSource) => new Localizer(texts);
    public IStringLocalizer Create(string baseName, string location) => new Localizer(texts);

    private sealed class Localizer(Dictionary<string, string> texts) : IStringLocalizer
    {
        public LocalizedString this[string name] => texts.TryGetValue(name, out var t) ? new(name, t, false) : new(name, name, true);
        public LocalizedString this[string name, params object[] arguments] => texts.TryGetValue(name, out var t) ? new(name, string.Format(t, arguments), false) : new(name, name, true);
        public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) => [];
    }
}

internal sealed class FakeDialog(string? json) : IDialogReference
{
    public object? Closed { get; private set; }
    public bool Cancelled { get; private set; }
    public string Id => "Module.Archiving/deposit";
    public System.Text.Json.JsonElement? Parameters => json is null ? null : System.Text.Json.JsonDocument.Parse(json).RootElement.Clone();
    public T? GetParameters<T>() => json is null ? default : System.Text.Json.JsonSerializer.Deserialize<T>(json, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
    public void Close(object? data = null) => Closed = data ?? new object();
    public void Cancel() => Cancelled = true;
}
