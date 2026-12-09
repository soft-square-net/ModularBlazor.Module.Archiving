using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Archiving.Core.CentralAggregate;
using soft.square.net.WebApi.Modules.Archiving.UseCases;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Central;

namespace soft.square.net.WebApi.Modules.Archiving.UnitTests.Central;

/// <summary>
/// The sync the staff's button and the background worker share: a link's quota reaches the collection, imports finish, and Storage's
/// quota tree owns the quota (its limit is pushed there, its counters are read back).
/// </summary>
public class CentralSyncTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly DateTimeOffset Now = TestClock.Start;
    private const string Hash = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    private readonly ICentralStore _store = Substitute.For<ICentralStore>();
    private readonly IArchiveStorage _storage = Substitute.For<IArchiveStorage>();
    private readonly IAgreementSource _agreements = Substitute.For<IAgreementSource>();
    private readonly Guid _folder = Guid.NewGuid();

    private CentralSync Sync()
    {
        var tenant = Substitute.For<ITenantContext>();
        tenant.Tenant.Returns(new TenantInfo("archive", "archive", TenantStatus.Active, [], "", ""));
        tenant.TenantId.Returns("archive");
        var caller = new ArchiveCaller(tenant, Substitute.For<IAccessScopes>(), Substitute.For<IHttpContextAccessor>());
        var guard = new CentralGuard(Options.Create(new ArchivingOptions { Mode = ArchivingModes.Central }), new TestClock());
        var log = new ActivityLog(_store, caller, new TestClock());
        return new CentralSync(_store, guard, new AgreementResolver(_agreements, caller), new ImportSync(_store, _storage, log, guard), _storage, log);
    }

    private static Agreement Link(long? quota) =>
        new(Guid.NewGuid(), "daily", "archive", "Active", [Agreement.ArchiveDeposit, Agreement.ArchiveRead], "organization", quota, Now, Now, null);

    private Collection Make(long? quota, bool folder = true)
    {
        var c = Collection.Open("daily", "Daily", ArchiveVisibility.Organization, quota, Now);
        if (folder) c.BindFolder(_folder, Now);
        _store.CollectionsAsync(Arg.Any<CancellationToken>()).Returns(new List<Collection> { c });
        return c;
    }

    private ArchiveAsset Importing(Collection c, long size, Guid? importId = null)
    {
        var asset = ArchiveAsset.Deposit(c, "f", 1, new("a.jpg", "image/jpeg", size, Hash, "Own", "Credit", [], [], [], [], "ar", null, null, "publish"),
            ArchiveVisibility.Organization, null, true, "u", Now);
        asset.SetImport(importId ?? Guid.NewGuid(), Now);
        return asset;
    }

    [Fact]
    public async Task AChangedLinkQuotaReachesTheCollectionWithoutAManualSync()
    {
        var collection = Make(quota: 100);
        _agreements.ListAsync(Arg.Any<CancellationToken>()).Returns(new List<Agreement> { Link(500) });
        _storage.CollectionUsageAsync(_folder, Arg.Any<CancellationToken>()).Returns(new CollectionUsage(100, 0, 0));
        _storage.SetCollectionQuotaAsync(_folder, 500, Arg.Any<CancellationToken>()).Returns(Result.Success());

        var result = await Sync().RunAsync(Ct);

        result.CollectionsChanged.ShouldBe(1);
        collection.QuotaBytes.ShouldBe(500);
        await _storage.Received(1).SetCollectionQuotaAsync(_folder, 500, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task TheLimitIsPushedToStorageOnlyWhenItDiffers()
    {
        Make(quota: 100);
        _agreements.ListAsync(Arg.Any<CancellationToken>()).Returns(new List<Agreement> { Link(100) });
        _storage.CollectionUsageAsync(_folder, Arg.Any<CancellationToken>()).Returns(new CollectionUsage(100, 0, 0));

        await Sync().RunAsync(Ct);

        await _storage.DidNotReceive().SetCollectionQuotaAsync(Arg.Any<Guid>(), Arg.Any<long?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task TheUseFollowsStoragesCountersPlusWhatIsStillImporting()
    {
        var collection = Make(quota: 1000);
        collection.Reserve(999, Now); // the old, local count
        var waiting = Importing(collection, 40);
        _store.ImportingAsync(Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(new List<ArchiveAsset> { waiting });
        _agreements.ListAsync(Arg.Any<CancellationToken>()).Returns(new List<Agreement> { Link(1000) });
        _storage.ImportAsync(waiting.ImportId!.Value, Arg.Any<CancellationToken>()).Returns(new ImportState(waiting.ImportId.Value, ImportPhase.Running, null, 0, null, null));
        _storage.CollectionUsageAsync(_folder, Arg.Any<CancellationToken>()).Returns(new CollectionUsage(1000, 300, 10));

        var result = await Sync().RunAsync(Ct);

        result.ImportsWaiting.ShouldBe(1);
        collection.UsedBytes.ShouldBe(350); // 300 held + 10 reserved by Storage + 40 importing
    }

    [Fact]
    public async Task WhenStorageCannotBeReadTheCollectionKeepsItsCount()
    {
        var collection = Make(quota: 1000);
        collection.Reserve(200, Now);
        _agreements.ListAsync(Arg.Any<CancellationToken>()).Returns(new List<Agreement> { Link(1000) });
        _storage.CollectionUsageAsync(_folder, Arg.Any<CancellationToken>()).Returns((CollectionUsage?)null);

        await Sync().RunAsync(Ct);

        collection.UsedBytes.ShouldBe(200);
        await _storage.DidNotReceive().SetCollectionQuotaAsync(Arg.Any<Guid>(), Arg.Any<long?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AFinishedImportBecomesStoredWithoutAnyoneOpeningTheAsset()
    {
        var collection = Make(quota: null);
        var asset = Importing(collection, 10);
        var item = Guid.NewGuid();
        _store.ImportingAsync(Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(new List<ArchiveAsset> { asset });
        _agreements.ListAsync(Arg.Any<CancellationToken>()).Returns(new List<Agreement> { Link(null) });
        _storage.ImportAsync(asset.ImportId!.Value, Arg.Any<CancellationToken>()).Returns(new ImportState(asset.ImportId.Value, ImportPhase.Completed, item, 10, Hash, null));
        _storage.CollectionUsageAsync(_folder, Arg.Any<CancellationToken>()).Returns(new CollectionUsage(null, 10, 0));

        var result = await Sync().RunAsync(Ct);

        result.ImportsStored.ShouldBe(1);
        asset.State.ShouldBe(AssetState.Stored);
        collection.UsedBytes.ShouldBe(10);
    }

    [Fact]
    public void AlignUsedTouchesNothingWhenTheCountAlreadyAgrees()
    {
        var c = Collection.Open("daily", "Daily", ArchiveVisibility.Organization, 10, Now);
        var revision = c.Revision;
        c.AlignUsed(0, Now);
        c.Revision.ShouldBe(revision);
        c.AlignUsed(7, Now);
        (c.UsedBytes, c.Revision).ShouldBe((7L, revision + 1));
    }
}
