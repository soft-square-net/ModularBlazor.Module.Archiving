using soft.square.net.WebApi.Modules.Archiving.Core.CentralAggregate;
using soft.square.net.WebApi.Modules.Archiving.Core.RequestAggregate;

namespace soft.square.net.WebApi.Modules.Archiving.UnitTests.Requests;

/// <summary>The access request's rules: two decisions in order, a timed grant, and what ends it.</summary>
public sealed class AccessRequestRules
{
    private static readonly DateTimeOffset Now = TestClock.Start;
    private const string Hash = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    private static ArchiveAsset Asset()
    {
        var collection = Collection.Open("owner", "Owner", ArchiveVisibility.Organization, null, Now);
        var asset = ArchiveAsset.Deposit(collection, "f1", 1, new("a.jpg", "image/jpeg", 10, Hash, "Agency", null, [], [], [], [], "ar", null, null, "publish"),
            ArchiveVisibility.Organization, null, originalsOpen: false, "u1", Now);
        asset.Stored(Guid.NewGuid(), Now);
        return asset;
    }

    private static AccessRequest Open(bool requireCentral = true, int? days = null) =>
        AccessRequest.Open(Asset(), "reader", "u9", null, "  For the weekend edition  ", days, requireCentral, Now);

    [Fact]
    public void ANewRequestWaitsForTheOwnerFirst()
    {
        var request = Open();
        request.State.ShouldBe(RequestState.Pending);
        request.AwaitsOwner.ShouldBeTrue();
        request.AwaitsCentral.ShouldBeFalse();
        request.Reason.ShouldBe("For the weekend edition");
        request.OwnerTenantId.ShouldBe("owner");
        request.RequesterTenantId.ShouldBe("reader");
        request.IsActive(Now).ShouldBeFalse();
    }

    [Fact]
    public void TheOwnersYesGoesToTheCentralUnitAndGrantsNothingYet()
    {
        var request = Open();
        request.OwnerDecide(true, "boss", "ok", 10, 30, 365, Now).ShouldBeNull();
        request.State.ShouldBe(RequestState.Pending);
        request.AwaitsCentral.ShouldBeTrue();
        request.GrantedDays.ShouldBe(10);
        request.ValidTo.ShouldBeNull();
        request.IsActive(Now).ShouldBeFalse();
    }

    [Fact]
    public void TheCentralYesStartsATimedGrant()
    {
        var request = Open();
        request.OwnerDecide(true, "boss", null, 10, 30, 365, Now);
        var later = Now.AddHours(2);

        request.CentralDecide(true, "archivist", "fine", later).ShouldBeNull();

        request.State.ShouldBe(RequestState.Approved);
        request.ValidFrom.ShouldBe(later);
        request.ValidTo.ShouldBe(later.AddDays(10));
        request.IsActive(later.AddDays(9)).ShouldBeTrue();
        request.IsActive(later.AddDays(10)).ShouldBeFalse();
        request.IsExpired(later.AddDays(10)).ShouldBeTrue();
    }

    [Fact]
    public void WithoutTheCentralStepTheOwnersYesGrants()
    {
        var request = Open(requireCentral: false);
        request.CentralStep.ShouldBe(StepState.NotNeeded);
        request.OwnerDecide(true, "boss", null, null, 30, 365, Now).ShouldBeNull();
        request.State.ShouldBe(RequestState.Approved);
        request.ValidTo.ShouldBe(Now.AddDays(30));
    }

    [Theory]
    [InlineData(null, null, 30, 30)]
    [InlineData(null, 7, 30, 7)]
    [InlineData(3, 7, 30, 3)]
    [InlineData(900, null, 30, 365)]
    public void TheDaysAreTheOwnersChoiceElseTheAskedThenTheDefaultWithinTheLimit(int? owner, int? asked, int fallback, int expected)
    {
        var request = Open(requireCentral: false, days: asked);
        request.OwnerDecide(true, "boss", null, owner, fallback, 365, Now);
        request.GrantedDays.ShouldBe(expected);
    }

    [Fact]
    public void ANoFromEitherEndsIt()
    {
        var owner = Open();
        owner.OwnerDecide(false, "boss", "no", null, 30, 365, Now).ShouldBeNull();
        owner.State.ShouldBe(RequestState.Denied);
        owner.OwnerStep.ShouldBe(StepState.Denied);

        var central = Open();
        central.OwnerDecide(true, "boss", null, null, 30, 365, Now);
        central.CentralDecide(false, "archivist", "licence", Now).ShouldBeNull();
        central.State.ShouldBe(RequestState.Denied);
        central.ValidTo.ShouldBeNull();
        central.CentralNote.ShouldBe("licence");
    }

    [Fact]
    public void TheCentralUnitCannotDecideBeforeTheOwnerNorTwice()
    {
        var request = Open();
        request.CentralDecide(true, "archivist", null, Now).ShouldNotBeNull();
        request.OwnerDecide(true, "boss", null, null, 30, 365, Now);
        request.CentralDecide(true, "archivist", null, Now).ShouldBeNull();
        request.CentralDecide(false, "other", null, Now).ShouldNotBeNull();
        request.OwnerDecide(false, "boss", null, null, 30, 365, Now).ShouldNotBeNull();
    }

    [Fact]
    public void EveryChangeRaisesTheVersion()
    {
        var request = Open();
        var version = request.Version;
        request.OwnerDecide(true, "boss", null, null, 30, 365, Now);
        request.Version.ShouldBeGreaterThan(version);
        version = request.Version;
        request.CentralDecide(true, "archivist", null, Now);
        request.Version.ShouldBeGreaterThan(version);
    }

    [Fact]
    public void OnlyAWaitingRequestIsCancelled()
    {
        var request = Open();
        request.Cancel("u9", Now).ShouldBeNull();
        request.State.ShouldBe(RequestState.Cancelled);
        request.Cancel("u9", Now).ShouldNotBeNull();
        request.OwnerDecide(true, "boss", null, null, 30, 365, Now).ShouldNotBeNull();
    }

    [Fact]
    public void OnlyRunningAccessIsRevokedAndItStopsAtOnce()
    {
        var request = Open(requireCentral: false);
        request.Revoke("boss", "mistake", Now).ShouldNotBeNull();
        request.OwnerDecide(true, "boss", null, 10, 30, 365, Now);
        var later = Now.AddDays(1);

        request.Revoke("boss", "mistake", later).ShouldBeNull();

        request.State.ShouldBe(RequestState.Revoked);
        request.IsActive(later).ShouldBeFalse();
        request.EndReason.ShouldBe("mistake");
        request.Revoke("boss", null, later).ShouldNotBeNull();
    }

    [Fact]
    public void AGrantOpensTheOriginalButNeverWidensWhoSeesTheFile()
    {
        var asset = Asset();
        AssetAccess.CanDownload(asset, "reader", true).ShouldBeFalse();
        AssetAccess.CanDownload(asset, "reader", true, granted: true).ShouldBeTrue();
        // Without the read link (a revoked agreement) a grant opens nothing.
        AssetAccess.CanDownload(asset, "reader", false, granted: true).ShouldBeFalse();

        var hidden = ArchiveAsset.Deposit(Collection.Open("owner", "Owner", ArchiveVisibility.Owner, null, Now), "f2", 1,
            new("b.jpg", "image/jpeg", 10, Hash, "Purchased", null, [], [], [], [], "ar", null, null, "publish"), ArchiveVisibility.Owner, null, false, "u1", Now);
        hidden.Stored(Guid.NewGuid(), Now);
        AssetAccess.CanDownload(hidden, "reader", true, granted: true).ShouldBeFalse();

        asset.Withdraw("takedown", Now);
        AssetAccess.CanDownload(asset, "reader", true, granted: true).ShouldBeFalse();
    }
}
