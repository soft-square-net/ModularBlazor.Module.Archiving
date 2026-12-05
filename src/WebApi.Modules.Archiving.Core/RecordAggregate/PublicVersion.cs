using System.Text.Json;

namespace soft.square.net.WebApi.Modules.Archiving.Core.RecordAggregate;

/// <summary>What one language of a post's public version says: its headline and summary.</summary>
public sealed record PublicTexts(string Language, string Headline, string? Summary);

/// <summary>
/// What the archive reads out of a kept public version (a snapshot's body): every language it is published in, each
/// language's headline and summary, and each language's site path. The body is the public version in each language,
/// keyed by language, the post's own first (<c>{"en": {...}, "ar": {...}}</c>), each as Content's public read returns
/// it; a body kept as one document (before languages were read one by one) is read as that one language.
/// </summary>
public sealed record PublicVersion(IReadOnlyList<string> Languages, IReadOnlyList<PublicTexts> Texts, IReadOnlyList<string> Addresses)
{
    public static readonly PublicVersion Empty = new([], [], []);

    /// <summary>The root values that are a headline or a summary, in the kinds' schemas (schema.org names).</summary>
    private static readonly string[] HeadlineKeys = ["headline", "alternativeHeadline"];
    private static readonly string[] SummaryKeys = ["description", "abstract"];

    public bool IsEmpty => Languages.Count == 0 && Texts.Count == 0 && Addresses.Count == 0;

    /// <summary>Reads a body; a body that is not JSON, or not a public version, reads as <see cref="Empty"/>.</summary>
    public static PublicVersion Read(string? body)
    {
        if (string.IsNullOrWhiteSpace(body)) return Empty;
        try
        {
            using var json = JsonDocument.Parse(body);
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return Empty;
            var documents = IsDocument(root)
                ? [root]
                : root.EnumerateObject().Select(p => p.Value).Where(v => v.ValueKind == JsonValueKind.Object && IsDocument(v)).ToList();

            var languages = new List<string>();
            var texts = new List<PublicTexts>();
            var addresses = new List<string>();
            foreach (var document in documents)
            {
                var own = Text(document, "originalLanguage");
                var language = Text(document, "language") ?? own ?? "";
                Add(languages, own);
                Add(languages, language);
                if (document.TryGetProperty("languages", out var translated) && translated.ValueKind == JsonValueKind.Array)
                    foreach (var l in translated.EnumerateArray()) Add(languages, l.ValueKind == JsonValueKind.String ? l.GetString() : null);
                if (document.TryGetProperty("addresses", out var list) && list.ValueKind == JsonValueKind.Array)
                    foreach (var a in list.EnumerateArray()) Add(addresses, a.ValueKind == JsonValueKind.Object ? Text(a, "path") : null);
                Add(addresses, Text(document, "canonicalPath"));

                var content = document.TryGetProperty("document", out var d) && d.ValueKind == JsonValueKind.Object
                    && d.TryGetProperty("content", out var c) && c.ValueKind == JsonValueKind.Object ? c : default;
                var headline = First(content, HeadlineKeys) ?? Text(document, "title");
                var summary = First(content, SummaryKeys);
                if (headline is not null && texts.All(t => t.Language != language)) texts.Add(new PublicTexts(language, headline, summary));
            }
            return new PublicVersion(languages, texts, addresses);
        }
        catch (JsonException)
        {
            return Empty;
        }
    }

    private static bool IsDocument(JsonElement e) => e.TryGetProperty("publicId", out _);

    private static string? First(JsonElement content, string[] keys)
    {
        if (content.ValueKind != JsonValueKind.Object) return null;
        foreach (var key in keys)
            if (Text(content, key) is { } value) return value;
        return null;
    }

    private static string? Text(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(v.GetString()) ? v.GetString()!.Trim() : null;

    private static void Add(List<string> list, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value) && !list.Contains(value, StringComparer.OrdinalIgnoreCase)) list.Add(value.Trim());
    }
}
