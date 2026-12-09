using soft.square.net.WebApi.Modules.Archiving.Core.CentralAggregate;
using soft.square.net.WebApi.Modules.Archiving.Core.RequestAggregate;
using soft.square.net.WebApi.Modules.Archiving.Infrastructure.Data;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Requests;

namespace soft.square.net.WebApi.Modules.Archiving.IntegrationTests.Data;

/// <summary>The request store on a real (SQLite) database: pending and active lookups, filters, the concurrency refusal.</summary>
public sealed class RequestStoreTests : IDisposable
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly DateTimeOffset Now = new(2026, 11, 20, 9, 0, 0, TimeSpan.Zero);
    private const string Hash = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    private readonly ArchivingDatabase _db = new();

    public void Dispose() => _db.Dispose();

    private async Task<Guid> RequestAsync(string requester, string file, Action<AccessRequest>? change = null, bool needsCentral = false)
    {
        await using var context = _db.For("central");
        var central = new CentralStore(context);
        var collection = await central.CollectionOfAsync("owner", Ct);
        if (collection is null)
        {
            collection = Collection.Open("owner", "Owner", ArchiveVisibility.Organization, null, Now);
            central.Add(collection);
        }
        var asset = ArchiveAsset.Deposit(collection, file, 1, new(file, "image/jpeg", 10, Hash, "Agency", null, [], [], [], [], "ar", null, null, "publish"),
            ArchiveVisibility.Organization, null, false, "u1", Now);
        asset.Stored(Guid.NewGuid(), Now);
        central.Add(asset);
        var request = AccessRequest.Open(asset, requester, "u9", null, "why", null, needsCentral, Now);
        change?.Invoke(request);
        new RequestStore(context).Add(request);
        await context.SaveChangesAsync(Ct);
        return request.Id;
    }

    [Fact]
    public async Task APendingRequestIsFoundUntilItIsDecided()
    {
        var id = await RequestAsync("reader", "a.jpg");
        await using (var context = _db.For("central"))
        {
            var store = new RequestStore(context);
            var request = (await store.RequestAsync(id, Ct))!;
            (await store.PendingAsync(request.AssetId, "reader", Ct)).ShouldNotBeNull();
            (await store.PendingAsync(request.AssetId, "other", Ct)).ShouldBeNull();
            request.OwnerDecide(true, "boss", null, 5, 30, 365, Now);
            await store.SaveAsync(Ct);
        }
        await using var again = _db.For("central");
        var s = new RequestStore(again);
        var r = (await s.RequestAsync(id, Ct))!;
        (await s.PendingAsync(r.AssetId, "reader", Ct)).ShouldBeNull();
        (await s.ActiveGrantAsync(r.AssetId, "reader", Now.AddDays(1), Ct))!.Id.ShouldBe(id);
        (await s.ActiveGrantAsync(r.AssetId, "reader", Now.AddDays(6), Ct)).ShouldBeNull();
        (await s.ActiveGrantAsync(r.AssetId, "other", Now.AddDays(1), Ct)).ShouldBeNull();
    }

    [Fact]
    public async Task TheListFiltersByWhoAskedWhoOwnsAndWhatWaitsForTheCentre()
    {
        var a = await RequestAsync("reader", "a.jpg");
        await RequestAsync("reader", "b.jpg", r => r.OwnerDecide(true, "boss", null, null, 30, 365, Now).ShouldBeNull(), needsCentral: true);
        await RequestAsync("other", "c.jpg");
        _ = a;

        await using var context = _db.For("central");
        var store = new RequestStore(context);
        (await store.ListAsync(new(null, null, "reader", null, false, 0, 50), Ct)).Total.ShouldBe(2);
        (await store.ListAsync(new(null, null, null, "owner", false, 0, 50), Ct)).Total.ShouldBe(3);
        (await store.ListAsync(new(null, null, null, "nobody", false, 0, 50), Ct)).Total.ShouldBe(0);
        (await store.ListAsync(new(null, null, null, null, true, 0, 50), Ct)).Total.ShouldBe(1);
        (await store.ListAsync(new(RequestState.Pending, null, null, null, false, 0, 2), Ct)).Requests.Count.ShouldBe(2);
    }

    [Fact]
    public async Task OccurrencesAndAppliedCommandsRoundTrip()
    {
        var id = await RequestAsync("reader", "a.jpg");
        await using (var context = _db.For("central"))
        {
            var store = new RequestStore(context);
            store.Add(new RequestOccurrence { Id = $"{id}:awaiting", TenantId = "central", RequestId = id, Event = "awaiting", RunId = "run-1" });
            store.Add(new RequestCommand { Id = Guid.NewGuid(), TenantId = "central", CommandId = "c1", RequestHash = "hash", Response = "{}", AppliedAt = Now });
            await store.SaveAsync(Ct);
        }
        await using var again = _db.For("central");
        var s = new RequestStore(again);
        (await s.OccurrenceAsync($"{id}:awaiting", Ct))!.RunId.ShouldBe("run-1");
        (await s.AppliedAsync("c1", Ct))!.RequestHash.ShouldBe("hash");
        (await s.AppliedAsync("c2", Ct)).ShouldBeNull();
    }

    [Fact]
    public async Task ASecondWriterOfTheSameRequestIsRefused()
    {
        var id = await RequestAsync("reader", "a.jpg");
        await using var first = _db.For("central");
        await using var second = _db.For("central");
        var a = new RequestStore(first);
        var b = new RequestStore(second);
        var ra = (await a.RequestAsync(id, Ct))!;
        var rb = (await b.RequestAsync(id, Ct))!;

        ra.OwnerDecide(true, "boss", null, null, 30, 365, Now);
        (await a.TrySaveAsync(Ct)).ShouldBeTrue();

        rb.OwnerDecide(false, "other", null, null, 30, 365, Now);
        (await b.TrySaveAsync(Ct)).ShouldBeFalse();
    }
}
