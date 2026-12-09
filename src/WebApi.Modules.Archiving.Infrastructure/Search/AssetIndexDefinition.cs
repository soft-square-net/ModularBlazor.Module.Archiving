using System.Text.Json.Nodes;
using System.Security.Cryptography;
using System.Text;

namespace soft.square.net.WebApi.Modules.Archiving.Infrastructure.Search;

/// <summary>
/// The index body and names. Every text field is indexed three ways: as written but folded (exact words), <c>.ar</c> (Arabic light
/// stemming) and <c>.en</c> (English stemming). The folding is the one of <c>SearchText.Normalize</c> (the query is normalized
/// with it before it arrives), including the ta marbuta, which Module.Search's own post index does not fold. The Arabic and English
/// analysis otherwise follows Module.Search (<c>Search.Indexing.IndexDefinition</c>); that project is not a package, so it is
/// repeated here.
/// </summary>
public static class AssetIndexDefinition
{
    /// <summary>Raised when the mapping or the analysis changes: a new index version, then a rebuild.</summary>
    public const int MappingVersion = 1;

    /// <summary>The alias of the archive tenant's index: <c>{prefix}-{tenant}-assets</c>. A tenant id an index name cannot hold gets a hash, so two tenants never share one.</summary>
    public static string Alias(string prefix, string tenantId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prefix);
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        var safe = new string(tenantId.ToLowerInvariant().Where(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_').Take(80).ToArray());
        if (safe != tenantId)
            safe += "." + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(tenantId)).AsSpan(0, 6));
        return $"{prefix.ToLowerInvariant()}-{safe}-assets";
    }

    public static string Index(string alias) => $"{alias}-v{MappingVersion}";

    public static JsonObject Build(string alias)
    {
        // Applied before the tokenizer, so every analyzer folds the same way (SearchText.Normalize).
        var fold = new JsonArray("أ=>ا", "إ=>ا", "آ=>ا", "ٱ=>ا", "ى=>ي", "ة=>ه", "ؤ=>و", "ئ=>ي");
        for (var d = 0; d <= 9; d++)
        {
            fold.Add($"{(char)('٠' + d)}=>{d}");
            fold.Add($"{(char)('۰' + d)}=>{d}");
        }

        JsonObject Analyzer(params string[] filters) => new()
        {
            ["type"] = "custom",
            ["char_filter"] = new JsonArray("strip_marks", "split_names", "fold_chars"),
            ["tokenizer"] = "standard",
            ["filter"] = new JsonArray(filters.Select(f => (JsonNode)f).ToArray())
        };

        JsonObject Text() => new()
        {
            ["type"] = "text",
            ["analyzer"] = "folded",
            ["fields"] = new JsonObject
            {
                ["ar"] = new JsonObject { ["type"] = "text", ["analyzer"] = "ar_light" },
                ["en"] = new JsonObject { ["type"] = "text", ["analyzer"] = "en_light" }
            }
        };

        JsonObject Keyword() => new() { ["type"] = "keyword" };

        return new JsonObject
        {
            ["aliases"] = new JsonObject { [alias] = new JsonObject() },
            ["settings"] = new JsonObject
            {
                ["number_of_shards"] = 1,
                ["auto_expand_replicas"] = "0-1",
                ["analysis"] = new JsonObject
                {
                    ["char_filter"] = new JsonObject
                    {
                        // Harakat, shadda, sukun, hamza marks, superscript alef, tatweel.
                        ["strip_marks"] = new JsonObject { ["type"] = "pattern_replace", ["pattern"] = "[\\u064B-\\u065F\\u0670\\u0640]", ["replacement"] = "" },
                        // File names and addresses: photo_01.jpg is the words photo, 01 and jpg.
                        ["split_names"] = new JsonObject { ["type"] = "pattern_replace", ["pattern"] = "[_./]", ["replacement"] = " " },
                        ["fold_chars"] = new JsonObject { ["type"] = "mapping", ["mappings"] = fold }
                    },
                    ["filter"] = new JsonObject
                    {
                        ["en_stop"] = new JsonObject { ["type"] = "stop", ["stopwords"] = "_english_" },
                        ["en_stem"] = new JsonObject { ["type"] = "stemmer", ["language"] = "light_english" },
                        // A single-letter proclitic (ب ل ك ف و) stays on the word, and arabic_stem only strips the article forms and و:
                        // the word is read both ways at one position.
                        ["ar_proclitic"] = new JsonObject { ["type"] = "pattern_replace", ["pattern"] = "^[بلكفو](?=\\p{L}{3,})", ["replacement"] = "" },
                        ["ar_stem_both"] = new JsonObject
                        {
                            ["type"] = "multiplexer", ["filters"] = new JsonArray("arabic_stem", "ar_proclitic, arabic_stem"), ["preserve_original"] = false
                        }
                    },
                    ["analyzer"] = new JsonObject
                    {
                        ["folded"] = Analyzer("lowercase", "asciifolding"),
                        ["ar_light"] = Analyzer("lowercase", "asciifolding", "ar_stem_both"),
                        ["en_light"] = Analyzer("lowercase", "asciifolding", "en_stop", "en_stem")
                    }
                }
            },
            ["mappings"] = new JsonObject
            {
                ["dynamic"] = "strict",
                ["properties"] = new JsonObject
                {
                    ["id"] = Keyword(),
                    ["collectionId"] = Keyword(),
                    ["ownerTenant"] = Keyword(),
                    ["visibility"] = Keyword(),
                    ["allowedTenants"] = Keyword(),
                    ["state"] = Keyword(),
                    ["contentType"] = Keyword(),
                    ["licence"] = Keyword(),
                    ["language"] = Keyword(),
                    ["depositedAt"] = new JsonObject { ["type"] = "date" },
                    ["updatedAt"] = new JsonObject { ["type"] = "date" },
                    ["fileName"] = Text(),
                    ["title"] = Text(),
                    ["description"] = Text(),
                    ["credit"] = Text(),
                    ["keywords"] = Text(),
                    ["terms"] = Text(),
                    ["links"] = Text()
                }
            }
        };
    }
}
