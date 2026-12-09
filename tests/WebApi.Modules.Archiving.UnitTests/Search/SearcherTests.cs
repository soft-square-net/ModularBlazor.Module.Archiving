using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using soft.square.net.WebApi.Modules.Archiving.Core.CentralAggregate;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Central;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Search;

namespace soft.square.net.WebApi.Modules.Archiving.UnitTests.Search;

/// <summary>The catalogue search over an index: the database decides, the index only ranks; and SQL is the fallback.</summary>
public sealed class SearcherTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly DateTimeOffset Now = TestClock.Start;
    private const string Hash = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    private readonly ICentralStore _store = Substitute.For<ICentralStore>();
    private readonly IAssetIndex _index = Substitute.For<IAssetIndex>();
    private readonly IAssetReader _reader = Substitute.For<IAssetReader>();

    private AssetSearcher Searcher => new(_store, _index, _reader, NullLogger<AssetSearcher>.Instance);

    private static ArchiveAsset Asset(string owner, ArchiveVisibility visibility, AssetState state = AssetState.Stored)
    {
        var collection = Collection.Open(owner, owner, ArchiveVisibility.Organization, null, Now);
        var asset = ArchiveAsset.Deposit(collection, Guid.NewGuid().ToString("N"), 1, new("a.jpg", "image/jpeg", 1, Hash, "Own", null, [new("ar", "صورة", null)], [], [], [], "ar", null, null, "publish"),
            visibility, null, true, "u", Now);
        if (state == AssetState.Stored) asset.Stored(Guid.NewGuid(), Now);
        if (state == AssetState.Withdrawn) asset.Withdraw("x", Now);
        return asset;
    }

    private static AssetFilter For(string? viewer, string? text = "x1", int skip = 0, int take = 20) => new(text, null, null, null, null, null, viewer, skip, take);

    [Fact]
    public async Task An_index_hit_the_database_would_hide_is_dropped_even_when_the_index_is_wrong()
    {
        var open = Asset("globex", ArchiveVisibility.Organization);
        var narrowed = Asset("globex", ArchiveVisibility.Organization);
        narrowed.Narrow(ArchiveVisibility.Owner, null, Now);   // narrowed in SQL; the index has not heard yet
        var withdrawn = Asset("globex", ArchiveVisibility.Organization, AssetState.Withdrawn);
        var own = Asset("acme", ArchiveVisibility.Owner);
        var ids = new[] { narrowed.Id, open.Id, withdrawn.Id, Guid.NewGuid(), own.Id };
        _index.Enabled.Returns(true);
        _index.SearchAsync(Arg.Any<JsonObject>(), Arg.Any<CancellationToken>()).Returns(new AssetHits(ids, 5));
        _reader.AssetsAsync(Arg.Any<IEnumerable<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(new[] { open, narrowed, withdrawn, own }.ToDictionary(a => a.Id));

        var (assets, _) = await Searcher.SearchAsync(For("acme"), Ct);

        assets.Select(a => a.Id).ShouldBe([open.Id, own.Id]);   // in the index's order; nothing else
        await _store.DidNotReceive().SearchAssetsAsync(Arg.Any<AssetFilter>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Staff_see_what_the_index_found()
    {
        var withdrawn = Asset("globex", ArchiveVisibility.Owner, AssetState.Withdrawn);
        _index.Enabled.Returns(true);
        _index.SearchAsync(Arg.Any<JsonObject>(), Arg.Any<CancellationToken>()).Returns(new AssetHits([withdrawn.Id], 1));
        _reader.AssetsAsync(Arg.Any<IEnumerable<Guid>>(), Arg.Any<CancellationToken>()).Returns(new Dictionary<Guid, ArchiveAsset> { [withdrawn.Id] = withdrawn });

        (await Searcher.SearchAsync(For(null), Ct)).Assets.Count.ShouldBe(1);
    }

    [Fact]
    public async Task The_query_sent_to_the_index_carries_the_trim_of_the_viewer()
    {
        JsonObject? sent = null;
        _index.Enabled.Returns(true);
        _index.SearchAsync(Arg.Do<JsonObject>(b => sent = b), Arg.Any<CancellationToken>()).Returns(new AssetHits([], 0));

        await Searcher.SearchAsync(For("Initech"), Ct);

        sent.ShouldNotBeNull();
        sent["query"]!["bool"]!["filter"]!.ToJsonString().ShouldContain("\"ownerTenant\":\"initech\"");
    }

    [Theory]
    [InlineData(false, 0, 20)]      // no index configured
    [InlineData(true, 9990, 20)]    // deeper than the index's window
    public async Task Without_an_index_or_past_its_window_the_catalogue_is_searched_in_SQL(bool enabled, int skip, int take)
    {
        _index.Enabled.Returns(enabled);
        _store.SearchAssetsAsync(Arg.Any<AssetFilter>(), Arg.Any<CancellationToken>()).Returns(([], 0));

        await Searcher.SearchAsync(For("acme", skip: skip, take: take), Ct);

        await _store.Received(1).SearchAssetsAsync(Arg.Any<AssetFilter>(), Arg.Any<CancellationToken>());
        await _index.DidNotReceive().SearchAsync(Arg.Any<JsonObject>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_cluster_that_is_down_or_has_no_index_yet_falls_back_to_SQL()
    {
        _index.Enabled.Returns(true);
        _store.SearchAssetsAsync(Arg.Any<AssetFilter>(), Arg.Any<CancellationToken>()).Returns(([], 0));

        _index.SearchAsync(Arg.Any<JsonObject>(), Arg.Any<CancellationToken>()).Returns<AssetHits?>(_ => throw new AssetIndexUnavailableException("down"));
        await Searcher.SearchAsync(For("acme"), Ct);
        _index.SearchAsync(Arg.Any<JsonObject>(), Arg.Any<CancellationToken>()).Returns((AssetHits?)null);
        await Searcher.SearchAsync(For("acme"), Ct);

        await _store.Received(2).SearchAssetsAsync(Arg.Any<AssetFilter>(), Arg.Any<CancellationToken>());
    }
}
