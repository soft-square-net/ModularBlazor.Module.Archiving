using soft.square.net.WebApi.Modules.Archiving.Core.ConnectorAggregate;

namespace soft.square.net.WebApi.Modules.Archiving.UnitTests.Connector;

/// <summary>The rules of the connector's aggregates: deposit rules, the sent-deposit queue, and the copies made into posts.</summary>
public class ConnectorRules
{
    private static readonly DateTimeOffset Now = TestClock.Start;

    [Fact]
    public void AFolderRuleNeedsAFolder() =>
        Should.Throw<DomainException>(() => DepositRule.Create(DepositRules.Folder, true, null, null, null, null, null, "u", Now));

    [Fact]
    public void OnlyOnPublishAndFolderAreRules() =>
        Should.Throw<DomainException>(() => DepositRule.Create(DepositRules.Manual, true, null, null, null, null, null, "u", Now));

    [Fact]
    public void ALargestFileMustBePositive() =>
        Should.Throw<DomainException>(() => DepositRule.Create(DepositRules.OnPublish, true, null, null, null, null, 0, "u", Now));

    [Fact]
    public void ADisabledRuleAllowsNothing() =>
        DepositRule.Create(DepositRules.OnPublish, false, null, null, null, null, null, "u", Now).Allows(1, null).ShouldBeFalse();

    [Fact]
    public void ARuleHonoursItsSizeLimitAndLicences()
    {
        var rule = DepositRule.Create(DepositRules.OnPublish, true, null, null, null, ["cc-by", "own"], 1000, "u", Now);
        rule.Allows(1000, "CC-BY").ShouldBeTrue();
        rule.Allows(1001, "cc-by").ShouldBeFalse();
        rule.Allows(10, "other").ShouldBeFalse();
        rule.Allows(10, null).ShouldBeFalse();
    }

    [Fact]
    public void ARuleWithoutLicencesTakesAnyLicence() =>
        DepositRule.Create(DepositRules.OnPublish, true, null, null, null, null, null, "u", Now).Allows(5, null).ShouldBeTrue();

    [Fact]
    public void PostKindsLimitTheRule()
    {
        var all = DepositRule.Create(DepositRules.OnPublish, true, null, null, null, null, null, "u", Now);
        all.AppliesToPost("post.news").ShouldBeTrue();
        var some = DepositRule.Create(DepositRules.OnPublish, true, null, null, ["post.news"], null, null, "u", Now);
        some.AppliesToPost("post.news").ShouldBeTrue();
        some.AppliesToPost("post.gallery").ShouldBeFalse();
        some.AppliesToPost(null).ShouldBeFalse();
    }

    [Fact]
    public void AFolderRuleKeepsItsFolderAndAnOnPublishRuleDropsIt()
    {
        var folder = Guid.NewGuid();
        var rule = DepositRule.Create(DepositRules.Folder, true, folder, "Photos", null, null, null, "u", Now);
        rule.FolderId.ShouldBe(folder);
        rule.Change(DepositRules.OnPublish, true, folder, "Photos", null, null, null, "u", Now);
        rule.FolderId.ShouldBeNull();
        rule.FolderName.ShouldBeNull();
    }

    [Fact]
    public void AQueuedDepositWaitsAndCountsItsAttempts()
    {
        var deposit = SentDeposit.Queue("f-1", 2, "a.jpg", DepositRules.OnPublish, 7, "u", Now);
        deposit.State.ShouldBe(SentState.Pending);
        deposit.Waiting("centre is down", Now);
        deposit.State.ShouldBe(SentState.Pending);
        deposit.Attempts.ShouldBe(1);
        deposit.LastError.ShouldBe("centre is down");
    }

    [Fact]
    public void ADepositNeedsAFileAndAVersion()
    {
        Should.Throw<DomainException>(() => SentDeposit.Queue(" ", 1, "a", DepositRules.Manual, null, "u", Now));
        Should.Throw<DomainException>(() => SentDeposit.Queue("f", 0, "a", DepositRules.Manual, null, "u", Now));
    }

    [Fact]
    public void AnUnknownRuleNameIsKeptAsManual() =>
        SentDeposit.Queue("f", 1, "a", "whatever", null, "u", Now).Rule.ShouldBe(DepositRules.Manual);

    [Fact]
    public void AnAcceptedDepositIsSentThenStoredAndClearsItsError()
    {
        var deposit = SentDeposit.Queue("f", 1, "a.jpg", DepositRules.Manual, null, "u", Now);
        deposit.Waiting("x", Now);
        var asset = Guid.NewGuid();
        deposit.Accepted(asset, Guid.NewGuid(), stored: false, "abc", 10, "a.jpg", Now);
        deposit.State.ShouldBe(SentState.Sent);
        deposit.LastError.ShouldBeNull();
        deposit.MarkStored(Now);
        deposit.State.ShouldBe(SentState.Stored);
        deposit.Requeue(Now);
        deposit.State.ShouldBe(SentState.Stored);
    }

    [Fact]
    public void ARefusedDepositCanBeRequeued()
    {
        var deposit = SentDeposit.Queue("f", 1, "a", DepositRules.Manual, null, "u", Now);
        deposit.Refuse("no agreement", Now);
        deposit.State.ShouldBe(SentState.Refused);
        deposit.Requeue(Now);
        deposit.State.ShouldBe(SentState.Pending);
    }

    [Fact]
    public void ACopyIsFlaggedOnceAndNotAgainAfterItWasReviewed()
    {
        var copy = CentralCopy.Start(Guid.NewGuid(), null, "a.jpg", Guid.NewGuid(), 7, "u", Now);
        copy.Flag("withdrawn", Now).ShouldBeTrue();
        copy.Flag("withdrawn", Now).ShouldBeFalse();
        copy.Dismiss(Now);
        copy.Flagged.ShouldBeFalse();
        copy.Flag("withdrawn", Now).ShouldBeFalse();
        copy.Flagged.ShouldBeFalse();
    }

    [Fact]
    public void ACopyFollowsItsImport()
    {
        var copy = CentralCopy.Start(Guid.NewGuid(), null, "a.jpg", Guid.NewGuid(), null, "u", Now);
        copy.State.ShouldBe(CopyState.Importing);
        copy.ImportStarted(Guid.NewGuid(), Now);
        var item = Guid.NewGuid();
        copy.Imported(item, Now);
        copy.State.ShouldBe(CopyState.Done);
        copy.LocalItemId.ShouldBe(item);
        copy.Failed("late", Now);
        copy.State.ShouldBe(CopyState.Failed);
    }
}
