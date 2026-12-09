using Ardalis.Result;
using soft.square.net.WebApi.Contracts.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Archiving.Core.CentralAggregate;
using soft.square.net.WebApi.Modules.Archiving.Infrastructure.Data;
using soft.square.net.WebApi.Modules.Archiving.UseCases;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Central;

namespace soft.square.net.WebApi.Modules.Archiving.IntegrationTests.Data;

/// <summary>The optional legacy manifest import on a real (SQLite) archive database: idempotent, dry-runnable, quota-aware.</summary>
public sealed class LegacyImportTests : IDisposable
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private const string Hash = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    private readonly ArchivingDatabase _db = new();

    public void Dispose() => _db.Dispose();

    private async Task<Result<LegacyImportResult>> ImportAsync(LegacyManifest manifest, bool dryRun = false, bool manager = true)
    {
        await using var context = _db.For("central");
        var tenant = Substitute.For<ITenantContext>();
        tenant.TenantId.Returns("central");
        var scopes = Substitute.For<IAccessScopes>();
        scopes.UserId.Returns("archivist");
        scopes.HasPermissionAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(c => manager && c.Arg<string>() == ArchivingPermissions.CentralManage);
        var caller = new ArchiveCaller(tenant, scopes, Substitute.For<IHttpContextAccessor>());
        var clock = TimeProvider.System;
        var store = new CentralStore(context);
        var guard = new CentralGuard(Options.Create(new ArchivingOptions { Mode = ArchivingModes.Central }), clock);
        return await new ImportLegacyManifestHandler(store, guard, caller, new TermMapper(store, clock), new ActivityLog(store, caller, clock))
            .Handle(new ImportLegacyManifestCommand(manifest, dryRun), Ct);
    }

    private static LegacyItem Item(Guid? id = null, string name = "scan.tif", long size = 10, string? sha = null) =>
        new(id ?? Guid.NewGuid(), name, "image/tiff", size, sha ?? Hash, Licence: "own", Credit: "Archive staff", Language: "ar",
            Texts: [new DepositText("ar", "صورة قديمة", "من الأرشيف الورقي")], Keywords: [new NamedConcept("Cairo", "en")], SourcePath: "/nas/1990/scan.tif");

    private static LegacyManifest Manifest(params LegacyItem[] items) => new("nas-1990", "NAS 1990", "organization", null, items);

    [Fact]
    public async Task ItemsBecomeStoredAssetsInALegacyCollection()
    {
        var item = Item();
        var answer = await ImportAsync(Manifest(item));

        answer.IsSuccess.ShouldBeTrue();
        answer.Value.Imported.ShouldBe(1);
        await using var context = _db.For("central");
        var store = new CentralStore(context);
        var collection = (await store.CollectionOfAsync("legacy:nas-1990", Ct))!;
        collection.Name.ShouldBe("NAS 1990");
        collection.Assets.ShouldBe(1);
        var asset = (await store.AssetAsync(answer.Value.Items[0].AssetId!.Value, Ct))!;
        (asset.State, asset.StorageItemId, asset.Visibility).ShouldBe((AssetState.Stored, item.StorageItemId, ArchiveVisibility.Organization));
        asset.Titles()["ar"].ShouldBe("صورة قديمة");
        asset.KeywordList.Count.ShouldBe(1);
    }

    [Fact]
    public async Task TheSameManifestAgainChangesNothing()
    {
        var manifest = Manifest(Item(), Item(name: "b.tif"));
        (await ImportAsync(manifest)).Value.Imported.ShouldBe(2);

        var again = await ImportAsync(manifest);

        (again.Value.Imported, again.Value.Repeated).ShouldBe((0, 2));
        await using var context = _db.For("central");
        (await new CentralStore(context).CollectionOfAsync("legacy:nas-1990", Ct))!.Assets.ShouldBe(2);
    }

    [Fact]
    public async Task ADryRunReportsAndWritesNothing()
    {
        var answer = await ImportAsync(Manifest(Item(), Item(sha: "short")), dryRun: true);

        (answer.Value.Imported, answer.Value.Refused).ShouldBe((1, 1));
        answer.Value.CollectionId.ShouldBeNull();
        await using var context = _db.For("central");
        (await new CentralStore(context).CollectionOfAsync("legacy:nas-1990", Ct)).ShouldBeNull();
    }

    [Fact]
    public async Task AnItemThatDoesNotFitTheQuotaIsRefusedAndTheOthersGoOn()
    {
        var manifest = Manifest(Item(size: 60), Item(name: "big.tif", size: 60), Item(name: "small.tif", size: 30)) with { QuotaBytes = 100 };
        var answer = await ImportAsync(manifest);

        answer.Value.Items.Select(i => i.State).ShouldBe(["Imported", "Refused", "Imported"]);
    }

    [Fact]
    public async Task OnlyTheCentralManagerMayImport()
    {
        (await ImportAsync(Manifest(Item()), manager: false)).Status.ShouldBe(ResultStatus.Forbidden);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Has Space")]
    [InlineData("under_score")]
    public async Task TheCollectionKeyIsShortAndPlain(string key)
    {
        var answer = await ImportAsync(new LegacyManifest(key, null, null, null, [Item()]));
        answer.Status.ShouldBe(ResultStatus.Invalid);
    }

    [Fact]
    public async Task AnItemListedTwiceIsRefusedOnce()
    {
        var item = Item();
        var answer = await ImportAsync(Manifest(item, item));
        (answer.Value.Imported, answer.Value.Refused).ShouldBe((1, 1));
    }
}
