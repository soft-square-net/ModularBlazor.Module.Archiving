using soft.square.net.WebApi.Modules.Archiving.Core.CentralAggregate;
using soft.square.net.WebApi.Modules.Archiving.Core.RetentionAggregate;

namespace soft.square.net.WebApi.Modules.Archiving.UnitTests.Retention;

/// <summary>The rules of takedowns, holds, retention and the two-step purge, on the aggregates alone.</summary>
public class RetentionRules
{
    private static readonly DateTimeOffset Now = TestClock.Start;
    private const string Hash = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    private static ArchiveAsset Asset(bool stored = true)
    {
        var collection = Collection.Open("acme", "Acme", ArchiveVisibility.Organization, null, Now);
        var asset = ArchiveAsset.Deposit(collection, "file-1", 1, new ArchiveAsset.Manifest("a.jpg", "image/jpeg", 10, Hash, "Own", null, [], [], [], [], null, null, null, "publish"),
            ArchiveVisibility.Organization, null, true, "u", Now);
        if (stored) asset.Stored(Guid.NewGuid(), Now);
        return asset;
    }

    private static PurgeRequest Request(string source = PurgeRequest.ByPerson, bool workflow = false) =>
        PurgeRequest.Request(Guid.NewGuid(), Guid.NewGuid(), "acme", "a.jpg", 10, source, "obsolete", workflow, "alice", Now);

    // ---- the asset ---------------------------------------------------------------------------------------------------

    [Fact]
    public void AWithdrawnAssetIsServedAgainWhenReinstated()
    {
        var asset = Asset();
        asset.Withdraw("takedown", Now);
        asset.State.ShouldBe(AssetState.Withdrawn);

        asset.Reinstate(Now);

        asset.State.ShouldBe(AssetState.Stored);
        asset.WithdrawnReason.ShouldBeNull();
    }

    [Fact]
    public void AReinstatedAssetWhoseBytesNeverArrivedImportsAgain()
    {
        var asset = Asset(stored: false);
        asset.Withdraw("takedown", Now);
        asset.Reinstate(Now);
        asset.State.ShouldBe(AssetState.Importing);
    }

    [Fact]
    public void APurgedAssetStaysPurged()
    {
        var asset = Asset();
        asset.MarkPurged(Now);

        asset.Withdraw("late", Now);
        asset.Stored(Guid.NewGuid(), Now);
        asset.Reinstate(Now);

        asset.State.ShouldBe(AssetState.Purged);
    }

    [Fact]
    public void AnAssetStillImportingCannotBePurged() =>
        Should.Throw<DomainException>(() => Asset(stored: false).MarkPurged(Now));

    // ---- withdrawals -------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("owner", true)]
    [InlineData("rights", true)]
    [InlineData("central", false)]
    public void OnlyTheOwnersOrTheRightsWithdrawalsAreTheOwnersToEnd(string origin, bool ownerMayEnd) =>
        WithdrawalOrigins.OwnerMayEnd(origin).ShouldBe(ownerMayEnd);

    [Fact]
    public void AWithdrawalHasAnOriginAndEndsOnce()
    {
        var withdrawal = AssetWithdrawal.Begin(Guid.NewGuid(), Guid.NewGuid(), WithdrawalOrigins.Owner, "legal", "bob", Now);
        withdrawal.IsActive.ShouldBeTrue();

        withdrawal.End("bob", Now.AddDays(1));
        withdrawal.End("carol", Now.AddDays(2));

        withdrawal.IsActive.ShouldBeFalse();
        withdrawal.EndedBy.ShouldBe("bob");
        Should.Throw<DomainException>(() => AssetWithdrawal.Begin(Guid.NewGuid(), Guid.NewGuid(), "nobody", "x", null, Now));
    }

    // ---- legal holds -------------------------------------------------------------------------------------------------

    [Fact]
    public void ALegalHoldNeedsACaseAndAReasonAndIsReleasedOnce()
    {
        Should.Throw<DomainException>(() => LegalHold.Place(Guid.NewGuid(), Guid.NewGuid(), " ", "why", null, "u", Now));
        Should.Throw<DomainException>(() => LegalHold.Place(Guid.NewGuid(), Guid.NewGuid(), "case-1", "", null, "u", Now));

        var hold = LegalHold.Place(Guid.NewGuid(), Guid.NewGuid(), "case-1", "court order", null, "u", Now);
        hold.IsActive.ShouldBeTrue();
        hold.Release("legal", Now.AddDays(3));
        hold.Release("other", Now.AddDays(4));

        hold.IsActive.ShouldBeFalse();
        hold.ReleasedBy.ShouldBe("legal");
    }

    // ---- retention policies ------------------------------------------------------------------------------------------

    [Fact]
    public void NoPolicyAndNoYearsKeepForever()
    {
        var asset = Asset();
        var forever = RetentionPolicy.Create(Guid.NewGuid(), null, true, "m", Now);

        forever.Enabled.ShouldBeFalse();
        forever.DueAt(asset).ShouldBeNull();
        forever.IsDue(asset, Now.AddYears(500)).ShouldBeFalse();
    }

    [Fact]
    public void AFileIsDueNYearsAfterItsLastPublication()
    {
        var asset = Asset();
        var policy = RetentionPolicy.Create(Guid.NewGuid(), 7, true, "m", Now);

        policy.DueAt(asset).ShouldBe(asset.DepositedAt.AddYears(7));
        policy.IsDue(asset, Now.AddYears(7).AddDays(-1)).ShouldBeFalse();
        policy.IsDue(asset, Now.AddYears(7)).ShouldBeTrue();
    }

    [Fact]
    public void ADisabledPolicyNeverFallsDue()
    {
        var asset = Asset();
        var policy = RetentionPolicy.Create(Guid.NewGuid(), 1, false, "m", Now);
        policy.IsDue(asset, Now.AddYears(50)).ShouldBeFalse();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    [InlineData(101)]
    public void ARetentionPeriodIsOneToAHundredYears(int years) =>
        Should.Throw<DomainException>(() => RetentionPolicy.Create(Guid.NewGuid(), years, true, "m", Now));

    // ---- the two-step purge ------------------------------------------------------------------------------------------

    [Fact]
    public void APurgeNeedsTheOwnersAndTheCentralApproval()
    {
        var request = Request();
        request.State.ShouldBe(PurgeState.Requested);

        request.ApproveByOwner("owner-user", Now);
        request.State.ShouldBe(PurgeState.Requested);
        request.FullyApproved.ShouldBeFalse();

        request.ApproveByCentral("bob", Now);
        request.State.ShouldBe(PurgeState.Approved);
        request.FullyApproved.ShouldBeTrue();
    }

    [Fact]
    public void TheOrderOfTheApprovalsDoesNotMatter()
    {
        var request = Request();
        request.ApproveByCentral("bob", Now);
        request.State.ShouldBe(PurgeState.Requested);
        request.ApproveByOwner("owner-user", Now);
        request.State.ShouldBe(PurgeState.Approved);
    }

    [Fact]
    public void ThePersonWhoAskedCannotGiveTheCentralApproval()
    {
        var request = Request();
        Should.Throw<DomainException>(() => request.ApproveByCentral("alice", Now));
    }

    [Fact]
    public void ARetentionRequestCanBeApprovedByAnyonePermitted()
    {
        var request = Request(PurgeRequest.ByRetention);
        request.ApproveByCentral("alice", Now);
        request.CentralApproved.ShouldBeTrue();
    }

    [Fact]
    public void AWorkflowApprovalIsNeededOnlyWhereAskedFor()
    {
        var plain = Request();
        plain.WorkflowApproved.ShouldBeTrue();

        var gated = Request(workflow: true);
        gated.ApproveByOwner("o", Now);
        gated.ApproveByCentral("bob", Now);
        gated.State.ShouldBe(PurgeState.Requested);
        gated.ApproveByWorkflow(Now);
        gated.State.ShouldBe(PurgeState.Approved);
    }

    [Fact]
    public void ARejectedOrCancelledRequestIsClosed()
    {
        var rejected = Request();
        rejected.Reject("owner-user", "keep it", Now);
        rejected.State.ShouldBe(PurgeState.Rejected);
        rejected.IsOpen.ShouldBeFalse();
        Should.Throw<DomainException>(() => rejected.ApproveByCentral("bob", Now));
        Should.Throw<DomainException>(() => rejected.ApproveByOwner("o", Now));

        var cancelled = Request();
        cancelled.Cancel("alice", "changed my mind", Now);
        cancelled.State.ShouldBe(PurgeState.Cancelled);
    }

    [Fact]
    public void AnApprovedRequestCannotBeRejectedAnymore()
    {
        var request = Request();
        request.ApproveByOwner("o", Now);
        request.ApproveByCentral("bob", Now);
        Should.Throw<DomainException>(() => request.Reject("o", "too late", Now));
    }

    [Fact]
    public void AFailedPurgeStaysApprovedWithItsReasonAndCountsTheTries()
    {
        var request = Request();
        request.ApproveByOwner("o", Now);
        request.ApproveByCentral("bob", Now);

        request.TryFailed("Storage was down", Now);
        request.TryFailed("Storage was down", Now);

        request.State.ShouldBe(PurgeState.Approved);
        request.Failure.ShouldBe("Storage was down");
        request.Attempts.ShouldBe(2);
        request.Executed(Now);
        request.State.ShouldBe(PurgeState.Executed);
        request.Failure.ShouldBeNull();
    }

    [Fact]
    public void APurgeRequestSaysWhyAndWhoseFileItIs()
    {
        Should.Throw<DomainException>(() => PurgeRequest.Request(Guid.NewGuid(), Guid.NewGuid(), "acme", "a.jpg", 1, PurgeRequest.ByPerson, " ", false, "u", Now));
        Should.Throw<DomainException>(() => PurgeRequest.Request(Guid.NewGuid(), Guid.NewGuid(), "", "a.jpg", 1, PurgeRequest.ByPerson, "why", false, "u", Now));
    }

    // ---- notices -----------------------------------------------------------------------------------------------------

    [Fact]
    public void ANoticeStaysPendingUntilTheCentreAnswers()
    {
        var notice = OwnerNotice.Queue(NoticeKinds.Withdrawn, "file-1", null, "legal", Now);
        notice.State.ShouldBe(NoticeState.Pending);

        notice.NotTaken("the centre is unreachable", forGood: false);
        notice.State.ShouldBe(NoticeState.Pending);
        notice.Attempts.ShouldBe(1);

        notice.Delivered(2, Now);
        notice.State.ShouldBe(NoticeState.Sent);
        notice.Applied.ShouldBe(2);
        notice.LastError.ShouldBeNull();
    }

    [Fact]
    public void ANoticeRefusedForGoodFailsAndCanBeRetried()
    {
        var notice = OwnerNotice.Queue(NoticeKinds.Reinstated, "file-1", 2, "ok again", Now);
        notice.NotTaken("no agreement", forGood: true);
        notice.State.ShouldBe(NoticeState.Failed);

        notice.Retry();
        notice.State.ShouldBe(NoticeState.Pending);
    }

    [Theory]
    [InlineData("nonsense", "file-1", null)]
    [InlineData(NoticeKinds.Withdrawn, " ", null)]
    [InlineData(NoticeKinds.Withdrawn, "file-1", 0)]
    public void ANoticeNeedsAKnownKindAFileAndAValidVersion(string kind, string file, int? version) =>
        Should.Throw<DomainException>(() => OwnerNotice.Queue(kind, file, version, "x", Now));
}
