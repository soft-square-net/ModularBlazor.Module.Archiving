using System.Text.Json.Nodes;
using soft.square.net.WebApi.Modules.Archiving.Core.CentralAggregate;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Central;

namespace soft.square.net.WebApi.Modules.Archiving.UseCases.Search;

/// <summary>
/// The OpenSearch query of a catalogue search, built from checked values only (no caller ever sends query syntax). The
/// <b>security trimming</b> is here: a publication's query always carries <see cref="Trim"/>, the index form of
/// <see cref="AssetAccess.CanSee"/>, as a filter (not a score), so no text, filter or page can widen it. The use case reads every hit from
/// the database again and applies <see cref="AssetAccess"/> itself; this filter keeps the pages and totals honest.
/// </summary>
public static class AssetSearchQuery
{
    /// <summary>OpenSearch's default <c>index.max_result_window</c>: deeper pages are read in SQL.</summary>
    public const int MaxWindow = 10_000;

    /// <summary>Each text field is indexed three ways (folded, <c>.ar</c> stemmed, <c>.en</c> stemmed): see <c>IndexDefinition</c>.</summary>
    private static readonly string[] Fields = ["title^4", "keywords^3", "fileName^3", "description^2", "credit", "terms", "links"];

    public static JsonObject Build(AssetFilter filter)
    {
        var filters = new JsonArray();
        // Fail closed: a viewer that is present but empty sees nothing, never everything (null is the central unit's staff).
        if (filter.ViewerTenant is { } viewer) filters.Add(Trim(viewer));
        if (filter.CollectionId is { } collection) filters.Add(Term("collectionId", collection.ToString("D")));
        if (filter.Licence is { } licence) filters.Add(Term("licence", licence.ToLowerInvariant()));
        if (filter.ContentTypePrefix is { } type) filters.Add(new JsonObject { ["prefix"] = new JsonObject { ["contentType"] = type.ToLowerInvariant() } });
        if (filter.Language is { } language) filters.Add(Term("language", language.ToLowerInvariant()));
        if (filter.State is { } state) filters.Add(Term("state", state.ToString().ToLowerInvariant()));

        var bool_ = new JsonObject { ["filter"] = filters };
        JsonArray sort;
        if (filter.Text is { Length: > 0 } text)
        {
            bool_["should"] = Text(text);
            bool_["minimum_should_match"] = 1;
            sort = [new JsonObject { ["_score"] = "desc" }, new JsonObject { ["depositedAt"] = "desc" }];
        }
        else sort = [new JsonObject { ["depositedAt"] = "desc" }];
        sort.Add(new JsonObject { ["id"] = "asc" });

        return new JsonObject
        {
            ["from"] = filter.Skip,
            ["size"] = filter.Take,
            ["track_total_hits"] = true,
            ["_source"] = false,
            ["sort"] = sort,
            ["query"] = new JsonObject { ["bool"] = bool_ }
        };
    }

    /// <summary>
    /// What a publication may see, as <see cref="AssetAccess.CanSee"/> says: its own files in any state; the others' only when stored
    /// and open to everyone (<c>organization</c>) or naming it (<c>publications</c>). Withdrawn, failed and importing files of
    /// others, and <c>owner</c>-only ones, match nothing.
    /// </summary>
    public static JsonObject Trim(string viewerTenant)
    {
        if (string.IsNullOrWhiteSpace(viewerTenant)) return new JsonObject { ["match_none"] = new JsonObject() };
        var tenant = viewerTenant.Trim().ToLowerInvariant();
        return new JsonObject
        {
            ["bool"] = new JsonObject
            {
                ["should"] = new JsonArray(
                    Term("ownerTenant", tenant),
                    All(Term("state", "stored"), Term("visibility", VisibilityNames.Organization)),
                    All(Term("state", "stored"), Term("visibility", VisibilityNames.Publications), Term("allowedTenants", tenant))),
                ["minimum_should_match"] = 1
            }
        };
    }

    /// <summary>Every word must match, in the folded text or in either language's stems; a phrase scores higher.</summary>
    private static JsonArray Text(string text)
    {
        JsonObject Match(string suffix) => new()
        {
            ["multi_match"] = new JsonObject
            {
                ["query"] = text,
                ["fields"] = new JsonArray(Fields.Select(f => (JsonNode)Field(f, suffix)).ToArray()),
                ["type"] = "cross_fields",
                ["operator"] = "and"
            }
        };
        return
        [
            Match(""), Match(".ar"), Match(".en"),
            new JsonObject
            {
                ["multi_match"] = new JsonObject
                {
                    ["query"] = text, ["type"] = "phrase", ["boost"] = 2,
                    ["fields"] = new JsonArray("title^4", "keywords^2", "description^2", "fileName^2")
                }
            }
        ];
    }

    private static string Field(string spec, string suffix) =>
        spec.IndexOf('^') is var i and >= 0 ? spec[..i] + suffix + spec[i..] : spec + suffix;

    private static JsonObject All(params JsonObject[] clauses) =>
        new() { ["bool"] = new JsonObject { ["filter"] = new JsonArray(clauses.Select(c => (JsonNode)c).ToArray()) } };

    private static JsonObject Term(string field, string value) => new() { ["term"] = new JsonObject { [field] = value } };
}
