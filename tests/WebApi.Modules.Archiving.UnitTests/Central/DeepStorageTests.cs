using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Archiving.Core.CentralAggregate;
using soft.square.net.WebApi.Modules.Archiving.UseCases;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Central;

namespace soft.square.net.WebApi.Modules.Archiving.UnitTests.Central;

/// <summary>Restores of deep-tier files and the storage cost report, as the archive passes them on from Storage.</summary>
public class DeepStorageTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly DateTimeOffset Now = TestClock.Start;
    private const string Hash = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    private readonly ICentralStore _store = Substitute.For<ICentralStore>();
    private readonly IDeepStorage _storage = Substitute.For<IDeepStorage>();
    private readonly IAccessScopes _scopes = Substitute.For<IAccessScopes>();
    private readonly List<ActivityEntry> _log = [];

    public DeepStorageTests() => _store.When(s => s.Add(Arg.Any<ActivityEntry>())).Do(call => _log.Add(call.Arg<ActivityEntry>()));

    private CentralGuard Guard(bool central = true) =>
        new(Options.Create(new ArchivingOptions { Mode = central ? ArchivingModes.Central : ArchivingModes.Connector }), new TestClock());

    private ArchiveCaller Caller(params string[] permissions)
    {
        var tenant = Substitute.For<ITenantContext>();
        tenant.Tenant.Returns(new TenantInfo("central", "central", TenantStatus.Active, [], "", ""));
        tenant.TenantId.Returns("central");
        foreach (var p in new[] { ArchivingPermissions.CentralRestore, ArchivingPermissions.CentralManage })
            _scopes.HasPermissionAsync(p, Arg.Any<CancellationToken>()).Returns(permissions.Contains(p));
        return new ArchiveCaller(tenant, _scopes, Substitute.For<IHttpContextAccessor>());
    }

    private ArchiveAsset Asset(bool stored = true)
    {
        var collection = Collection.Open("acme", "Acme", ArchiveVisibility.Organization, null, Now);
        var asset = ArchiveAsset.Deposit(collection, "f", 1,
            new("a.jpg", "image/jpeg", 1, Hash, "Own", "Credit", [new("ar", "عنوان", null)], [], [], [], "ar", null, null, "publish"),
            ArchiveVisibility.Organization, null, true, "u", Now);
        if (stored) asset.Stored(Guid.NewGuid(), Now);
        _store.AssetAsync(asset.Id, Arg.Any<CancellationToken>()).Returns(asset);
        return asset;
    }

    private static DeepRestore Restore(Guid item) => new(Guid.NewGuid(), item, null, null, 1, "Requested", "Standard", 7, 100, "svc", Now, null, null, null, 0.05m, "USD", true);

    [Fact]
    public async Task ARestoreIsAskedFromStorageForTheStoredFileAndLogged()
    {
        var asset = Asset();
        _storage.RequestRestoreAsync(asset.StorageItemId!.Value, 5, "Bulk", "audit", Arg.Any<CancellationToken>()).Returns(Restore(asset.StorageItemId.Value));

        var result = await new RestoreAssetHandler(_store, Guard(), Caller(ArchivingPermissions.CentralRestore), _storage, new ActivityLog(_store, Caller(ArchivingPermissions.CentralRestore), new TestClock()))
            .Handle(new RestoreAssetCommand(asset.Id, 5, "Bulk", "audit"), Ct);

        result.IsSuccess.ShouldBeTrue();
        (result.Value.AssetId, result.Value.FileName).ShouldBe((asset.Id, "a.jpg"));
        _log.Single().Kind.ShouldBe(ActivityKinds.RestoreRequested);
    }

    [Fact]
    public async Task ARestoreNeedsItsOwnRightAndAStoredFileInTheCentralArchive()
    {
        var asset = Asset();
        var noRight = Caller(ArchivingPermissions.CentralManage);
        var handler = new RestoreAssetHandler(_store, Guard(), noRight, _storage, new ActivityLog(_store, noRight, new TestClock()));
        (await handler.Handle(new RestoreAssetCommand(asset.Id, null, null, null), Ct)).Status.ShouldBe(ResultStatus.Forbidden);

        var allowed = Caller(ArchivingPermissions.CentralRestore);
        var importing = Asset(stored: false);
        var again = new RestoreAssetHandler(_store, Guard(), allowed, _storage, new ActivityLog(_store, allowed, new TestClock()));
        (await again.Handle(new RestoreAssetCommand(importing.Id, null, null, null), Ct)).Status.ShouldBe(ResultStatus.Conflict);
        (await again.Handle(new RestoreAssetCommand(Guid.NewGuid(), null, null, null), Ct)).Status.ShouldBe(ResultStatus.NotFound);
        (await new RestoreAssetHandler(_store, Guard(central: false), allowed, _storage, new ActivityLog(_store, allowed, new TestClock()))
            .Handle(new RestoreAssetCommand(asset.Id, null, null, null), Ct)).Status.ShouldBe(ResultStatus.NotFound);
        await _storage.DidNotReceive().RequestRestoreAsync(Arg.Any<Guid>(), Arg.Any<int?>(), Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task StoragesRefusalIsPassedOn()
    {
        var asset = Asset();
        _storage.RequestRestoreAsync(Arg.Any<Guid>(), Arg.Any<int?>(), Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(Result<DeepRestore>.Conflict("It can be read at once: no restore is needed."));
        var caller = Caller(ArchivingPermissions.CentralRestore);

        var result = await new RestoreAssetHandler(_store, Guard(), caller, _storage, new ActivityLog(_store, caller, new TestClock()))
            .Handle(new RestoreAssetCommand(asset.Id, null, null, null), Ct);

        result.Status.ShouldBe(ResultStatus.Conflict);
        _log.ShouldBeEmpty();
    }

    [Fact]
    public async Task TheListNamesTheAssetOfEachRestore()
    {
        var asset = Asset();
        var known = Restore(asset.StorageItemId!.Value);
        var foreign = Restore(Guid.NewGuid());
        _storage.RestoresAsync(true, Arg.Any<CancellationToken>()).Returns(Result<IReadOnlyList<DeepRestore>>.Success([known, foreign]));
        _store.AssetsOfStorageItemsAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>()).Returns([asset]);

        var result = await new GetRestoresHandler(_store, Guard(), Caller(ArchivingPermissions.CentralRestore), _storage).Handle(new GetRestoresQuery(true), Ct);

        result.Value[0].AssetId.ShouldBe(asset.Id);
        result.Value[0].FileName.ShouldBe("a.jpg");
        result.Value[1].AssetId.ShouldBeNull();
    }

    [Fact]
    public async Task TheCostReportChecksItsInputsAndEitherRightMayRead()
    {
        var report = new StorageCostReport("2026-11", "tenant", "USD", true, "Placeholder prices.", 30, 30, 1.5m, [], [], []);
        _storage.CostReportAsync("2026-11", "tenant", Arg.Any<CancellationToken>()).Returns(report);

        foreach (var permission in new[] { ArchivingPermissions.CentralRestore, ArchivingPermissions.CentralManage })
            (await new GetStorageCostsHandler(Guard(), Caller(permission), _storage).Handle(new GetStorageCostsQuery("2026-11", null), Ct)).Value.ShouldBe(report);

        var handler = new GetStorageCostsHandler(Guard(), Caller(ArchivingPermissions.CentralRestore), _storage);
        (await handler.Handle(new GetStorageCostsQuery("november", null), Ct)).Status.ShouldBe(ResultStatus.Invalid);
        (await handler.Handle(new GetStorageCostsQuery("2026-11", "country"), Ct)).Status.ShouldBe(ResultStatus.Invalid);
        (await new GetStorageCostsHandler(Guard(), Caller(), _storage).Handle(new GetStorageCostsQuery("2026-11", null), Ct)).Status.ShouldBe(ResultStatus.Forbidden);
    }

    [Fact]
    public async Task ACancelGoesToStorageForWhoHoldsTheRight()
    {
        var id = Guid.NewGuid();
        _storage.CancelRestoreAsync(id, Arg.Any<CancellationToken>()).Returns(Result.Success());

        (await new CancelRestoreHandler(Guard(), Caller(ArchivingPermissions.CentralRestore), _storage).Handle(new CancelRestoreCommand(id), Ct)).IsSuccess.ShouldBeTrue();
        (await new CancelRestoreHandler(Guard(), Caller(), _storage).Handle(new CancelRestoreCommand(id), Ct)).Status.ShouldBe(ResultStatus.Forbidden);
    }
}
