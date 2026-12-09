using System.Text.Json.Nodes;
using soft.square.net.WebApi.Modules.Archiving.Core.CentralAggregate;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Central;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Search;

namespace soft.square.net.WebApi.Modules.Archiving.UnitTests.Search;

/// <summary>
/// Security trimming of the search index. The query's filter is evaluated here by a small interpreter of the few OpenSearch clauses the
/// builder uses (term, bool/filter/should, match_none) against the document the indexer writes, and must give the same answer as
/// <see cref="AssetAccess.CanSee"/> for every combination of owner, visibility, named tenants, state and viewer. No cluster needed;
/// the same matrix runs against a real cluster in the integration tests.
/// </summary>
public sealed class TrimmingRules
{
    private static readonly DateTimeOffset Now = TestClock.Start;
    private const string Hash = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    private static readonly string[] Tenants = ["acme", "globex", "initech", "ACME"];

    private static ArchiveAsset Asset(string owner, ArchiveVisibility visibility, string[]? allowed, AssetState state)
    {
        var collection = Collection.Open(owner, owner, ArchiveVisibility.Organization, null, Now);
        var asset = ArchiveAsset.Deposit(collection, "f", 1, new("a.jpg", "image/jpeg", 1, Hash, "Own", null, [new("ar", "صورة", null)], [], [], [], "ar", null, null, "publish"),
            visibility, allowed, true, "u", Now);
        switch (state)
        {
            case AssetState.Stored: asset.Stored(Guid.NewGuid(), Now); break;
            case AssetState.Failed: asset.Failed("x", Now); break;
            case AssetState.Withdrawn: asset.Withdraw("x", Now); break;
        }
        return asset;
    }

    public static IEnumerable<object[]> Matrix()
    {
        foreach (var owner in new[] { "acme", "Globex" })
            foreach (var visibility in Enum.GetValues<ArchiveVisibility>())
                foreach (var state in Enum.GetValues<AssetState>())
                    foreach (var allowed in new string[]?[] { null, ["initech"], ["Globex", "initech"], ["acme"] })
                        yield return [owner, visibility, state, allowed is null ? "" : string.Join(',', allowed)];
    }

    [Theory]
    [MemberData(nameof(Matrix))]
    public void The_index_filter_agrees_with_the_visibility_rule_for_every_viewer(string owner, ArchiveVisibility visibility, AssetState state, string allowedList)
    {
        var asset = Asset(owner, visibility, allowedList.Length == 0 ? null : allowedList.Split(','), state);
        var document = AssetDocument.From(asset, new Dictionary<string, IReadOnlyList<string>>());
        foreach (var viewer in Tenants)
        {
            var filter = new AssetFilter(null, null, null, null, null, null, viewer, 0, 10);
            var matches = Matches(AssetSearchQuery.Build(filter)["query"]!, document);
            matches.ShouldBe(AssetAccess.CanSee(asset, viewer, hasReadLink: true),
                $"viewer {viewer} on {owner}/{visibility}/{state}/[{allowedList}]");
        }
    }

    [Fact]
    public void A_viewer_that_is_blank_matches_nothing_never_everything()
    {
        var document = AssetDocument.From(Asset("acme", ArchiveVisibility.Organization, null, AssetState.Stored), new Dictionary<string, IReadOnlyList<string>>());
        foreach (var blank in new[] { "", " ", "\t" })
            Matches(AssetSearchQuery.Build(new AssetFilter(null, null, null, null, null, null, blank, 0, 10))["query"]!, document).ShouldBeFalse();
    }

    [Fact]
    public void Staff_have_no_trimming_filter_a_publication_always_has_one()
    {
        AssetSearchQuery.Build(new AssetFilter("x1", null, null, null, null, null, null, 0, 10))["query"]!["bool"]!["filter"]!.AsArray().Count.ShouldBe(0);
        var filters = AssetSearchQuery.Build(new AssetFilter("x1", Guid.NewGuid(), "Own", "image/", "ar", AssetState.Stored, "acme", 0, 10))["query"]!["bool"]!["filter"]!.AsArray();
        filters.Count.ShouldBe(6);
        filters[0]!.ToJsonString().ShouldContain("ownerTenant");
    }

    [Theory]
    [InlineData("\" OR 1=1 } {\"match_all\":{}")]
    [InlineData("*:*")]
    [InlineData("acme\",\"visibility\":\"x")]
    public void Text_is_always_a_query_string_never_query_syntax_and_cannot_remove_the_trim(string text)
    {
        var body = AssetSearchQuery.Build(new AssetFilter(text, null, null, null, null, null, "acme", 0, 10));
        var bool_ = body["query"]!["bool"]!;
        // The trim stays in "filter"; the text is only a value of multi_match clauses in "should".
        bool_["filter"]!.AsArray().Count.ShouldBe(1);
        bool_["should"]!.AsArray().ShouldAllBe(clause => clause!["multi_match"] != null && clause["multi_match"]!["query"]!.GetValue<string>() == text);
        bool_["minimum_should_match"]!.GetValue<int>().ShouldBe(1);
    }

    [Fact]
    public void The_query_asks_for_ids_only_and_a_stable_order()
    {
        var body = AssetSearchQuery.Build(new AssetFilter(null, null, null, null, null, null, "acme", 20, 10));
        body["_source"]!.GetValue<bool>().ShouldBeFalse();
        body["from"]!.GetValue<int>().ShouldBe(20);
        body["size"]!.GetValue<int>().ShouldBe(10);
        body["sort"]!.AsArray().Last()!["id"]!.GetValue<string>().ShouldBe("asc");
    }

    // ---- a tiny interpreter of the clauses AssetSearchQuery uses ----

    private static bool Matches(JsonNode query, AssetDocument d)
    {
        var (name, body) = query.AsObject().First();
        switch (name)
        {
            case "match_none": return false;
            case "term":
                var (field, value) = body!.AsObject().First();
                return Values(field, d).Contains(value!.GetValue<string>(), StringComparer.Ordinal);
            case "bool":
                var b = body!.AsObject();
                var filters = b["filter"]?.AsArray() ?? [];
                if (!filters.All(f => Matches(f!, d))) return false;
                if (b["should"] is JsonArray should)
                {
                    var need = b["minimum_should_match"]?.GetValue<int>() ?? 1;
                    return should.Count(s => Matches(s!, d)) >= need;
                }
                return true;
            default: throw new NotSupportedException(name);
        }
    }

    private static IEnumerable<string> Values(string field, AssetDocument d) => field switch
    {
        "ownerTenant" => [d.OwnerTenant],
        "state" => [d.State],
        "visibility" => [d.Visibility],
        "allowedTenants" => d.AllowedTenants,
        _ => throw new NotSupportedException(field)
    };
}
