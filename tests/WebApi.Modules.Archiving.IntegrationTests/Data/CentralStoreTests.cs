using Microsoft.EntityFrameworkCore;
using soft.square.net.WebApi.Modules.Archiving.Core.CentralAggregate;
using soft.square.net.WebApi.Modules.Archiving.Infrastructure.Data;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Central;

namespace soft.square.net.WebApi.Modules.Archiving.IntegrationTests.Data;

/// <summary>The Central store on a real (SQLite) database: deposit idempotency, visibility trimming, mappings.</summary>
public sealed class CentralStoreTests : IDisposable
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly DateTimeOffset Now = new(2026, 11, 20, 9, 0, 0, TimeSpan.Zero);
    private const string Hash = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    private readonly ArchivingDatabase _db = new();

    public void Dispose() => _db.Dispose();

    private static ArchiveAsset.Manifest Manifest(string name, string hash = Hash) =>
        new(name, "image/jpeg", 10, hash, "Own", null, [new("ar", name, null)], [], [], [], "ar", null, null, "publish");

    private async Task<(Guid CollectionId, Guid AssetId)> SeedAsync(string source, string file, ArchiveVisibility visibility, bool stored = true,
        string[]? allowed = null)
    {
        await using var context = _db.For("central");
        var store = new CentralStore(context);
        var collection = await store.CollectionOfAsync(source, Ct);
        if (collection is null)
        {
            collection = Collection.Open(source, source, ArchiveVisibility.Organization, null, Now);
            store.Add(collection);
        }
        var asset = ArchiveAsset.Deposit(collection, file, 1, Manifest(file), visibility, allowed, true, "u", Now);
        if (stored) asset.Stored(Guid.NewGuid(), Now);
        store.Add(asset);
        await store.SaveAsync(Ct);
        return (collection.Id, asset.Id);
    }

    private async Task<IReadOnlyList<string>> VisibleToAsync(string? viewer)
    {
        await using var context = _db.For("central");
        var (assets, _) = await new CentralStore(context).SearchAssetsAsync(new(null, null, null, null, null, null, viewer, 0, 100), Ct);
        return assets.Select(a => a.FileName).Order().ToList();
    }

    [Fact]
    public async Task Same_source_file_version_and_hash_is_one_asset()
    {
        var (collectionId, _) = await SeedAsync("acme", "a.jpg", ArchiveVisibility.Organization);

        await using var context = _db.For("central");
        var store = new CentralStore(context);
        (await store.AssetByKeyAsync(collectionId, "a.jpg", 1, Hash, Ct)).ShouldNotBeNull();
        (await store.AssetByKeyAsync(collectionId, "a.jpg", 2, Hash, Ct)).ShouldBeNull();

        var collection = (await store.CollectionAsync(collectionId, Ct))!;
        store.Add(ArchiveAsset.Deposit(collection, "a.jpg", 1, Manifest("a.jpg"), ArchiveVisibility.Organization, null, true, "u", Now));
        (await store.TrySaveAsync(Ct)).ShouldBeFalse(); // the unique idempotency key refuses the second one
    }

    [Fact]
    public async Task Viewers_get_their_own_files_and_the_organization_wide_stored_ones()
    {
        await SeedAsync("acme", "acme-open.jpg", ArchiveVisibility.Organization);
        await SeedAsync("acme", "acme-private.jpg", ArchiveVisibility.Owner);
        await SeedAsync("acme", "acme-importing.jpg", ArchiveVisibility.Organization, stored: false);
        await SeedAsync("acme", "acme-friends.jpg", ArchiveVisibility.Publications, allowed: ["friend"]);
        await SeedAsync("beta", "beta-open.jpg", ArchiveVisibility.Organization);

        (await VisibleToAsync("beta")).ShouldBe(["acme-open.jpg", "beta-open.jpg"]);
        (await VisibleToAsync("friend")).ShouldBe(["acme-friends.jpg", "acme-open.jpg", "beta-open.jpg"]);
        (await VisibleToAsync("acme")).ShouldBe(["acme-friends.jpg", "acme-importing.jpg", "acme-open.jpg", "acme-private.jpg", "beta-open.jpg"]);
        (await VisibleToAsync(null)).Count.ShouldBe(5); // the central unit's staff see everything
    }

    [Fact]
    public async Task Browsing_lists_only_the_collections_with_something_the_viewer_may_see()
    {
        await SeedAsync("acme", "acme-open.jpg", ArchiveVisibility.Organization);
        await SeedAsync("acme", "acme-open-2.jpg", ArchiveVisibility.Organization);
        await SeedAsync("gamma", "gamma-private.jpg", ArchiveVisibility.Owner);
        await SeedAsync("delta", "delta-friends.jpg", ArchiveVisibility.Publications, allowed: ["beta"]);

        await using var context = _db.For("central");
        var seen = await new CentralStore(context).VisibleCollectionsAsync("beta", Ct);
        seen.Select(c => (c.Collection.SourceTenantId, c.Visible)).Order().ShouldBe([("acme", 2), ("delta", 1)]);
        (await new CentralStore(context).VisibleCollectionsAsync("gamma", Ct)).Select(c => (c.Collection.SourceTenantId, c.Visible)).Order().ShouldBe([("acme", 2), ("gamma", 1)]);
    }

    [Fact]
    public async Task Mappings_are_found_by_same_as_then_by_name()
    {
        await using (var context = _db.For("central"))
        {
            var store = new CentralStore(context);
            store.Add(TermMapping.Create(new(MappingKinds.Keyword, "Cairo", "en", ["https://www.wikidata.org/wiki/Q85"]), "acme", Now));
            await store.SaveAsync(Ct);
        }

        await using var read = _db.For("central");
        var found = new CentralStore(read);
        (await found.FindMappingAsync(MappingKinds.Keyword, ["https://www.wikidata.org/wiki/Q85"], TermMapping.NameKeyOf("Kairo"), "de", Ct)).ShouldNotBeNull();
        (await found.FindMappingAsync(MappingKinds.Keyword, [], TermMapping.NameKeyOf("cairo"), "en", Ct)).ShouldNotBeNull();
        (await found.FindMappingAsync(MappingKinds.Keyword, [], TermMapping.NameKeyOf("Giza"), "en", Ct)).ShouldBeNull();
    }
}
