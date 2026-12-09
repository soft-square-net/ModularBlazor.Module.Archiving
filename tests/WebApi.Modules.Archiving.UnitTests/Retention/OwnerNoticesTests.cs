using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Modules.Archiving.Core.ConnectorAggregate;
using soft.square.net.WebApi.Modules.Archiving.Core.RetentionAggregate;
using soft.square.net.WebApi.Modules.Archiving.UseCases;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Central;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Connector;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Retention;

namespace soft.square.net.WebApi.Modules.Archiving.UnitTests.Retention;

/// <summary>What a publication does when Storage withdraws a file: a notice to the centre, queued first and kept until the centre takes it.</summary>
public class OwnerNoticesTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly IConnectorStore _connector = Substitute.For<IConnectorStore>();
    private readonly IRetentionStore _retention = Substitute.For<IRetentionStore>();
    private readonly IRetentionCentral _central = Substitute.For<IRetentionCentral>();
    private readonly ICentralClient _client = Substitute.For<ICentralClient>();
    private readonly ArchivingOptions _options = new() { CentralTenant = "central", ServiceAuthority = "https://id", ServiceClientId = "archiving", ServiceClientSecret = "s" };
    private readonly Guid _file = Guid.NewGuid();
    private readonly List<OwnerNotice> _added = [];

    public OwnerNoticesTests()
    {
        _central.Configured.Returns(true);
        _client.Configured.Returns(true);
        _retention.When(r => r.Add(Arg.Any<OwnerNotice>())).Do(call => _added.Add(call.Arg<OwnerNotice>()));
    }

    private OwnerNotices Notices => new(_connector, _retention, _central, new ConnectorGuard(Options.Create(_options), _client, new TestClock()), NullLogger<OwnerNotices>.Instance);

    private StorageWithdrawalData Withdrawal(int? version = null) => new("acme", _file, version, "legal", TestClock.Start);

    private void Deposited(int version = 1, SentState state = SentState.Stored)
    {
        var deposit = SentDeposit.Queue(_file.ToString("D"), version, "a.jpg", DepositRules.Manual, null, "u", TestClock.Start);
        if (state == SentState.Stored) deposit.Accepted(Guid.NewGuid(), Guid.NewGuid(), true, "abc", 1, "a.jpg", TestClock.Start);
        _connector.SentOfFilesAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>()).Returns([deposit]);
    }

    [Fact]
    public async Task AFileNeverDepositedIsNoBusinessOfTheCentre()
    {
        _connector.SentOfFilesAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>()).Returns([]);

        await Notices.OnStorageAsync(NoticeKinds.Withdrawn, Withdrawal(), Ct);

        _added.ShouldBeEmpty();
        await _central.DidNotReceive().NoticeAsync(Arg.Any<NoticeRequest>(), Arg.Any<CentralAuth>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AVersionNeverDepositedIsIgnored()
    {
        Deposited(version: 1);
        await Notices.OnStorageAsync(NoticeKinds.Withdrawn, Withdrawal(version: 3), Ct);
        _added.ShouldBeEmpty();
    }

    [Fact]
    public async Task AWithdrawalReachesTheCentreAtOnceWhenTheServiceClientIsAccepted()
    {
        Deposited();
        NoticeRequest? seen = null;
        _central.NoticeAsync(Arg.Do<NoticeRequest>(r => seen = r), CentralAuth.Service, Arg.Any<CancellationToken>()).Returns(new NoticeResult(1, 0));

        await Notices.OnStorageAsync(NoticeKinds.Withdrawn, Withdrawal(), Ct);

        var notice = _added.ShouldHaveSingleItem();
        notice.State.ShouldBe(NoticeState.Sent);
        notice.Applied.ShouldBe(1);
        seen.ShouldNotBeNull();
        seen.Kind.ShouldBe(NoticeKinds.Withdrawn);
        seen.SourceFileId.ShouldBe(_file.ToString("D"));
        seen.Reason.ShouldBe("legal");
    }

    [Fact]
    public async Task ACentreThatCannotTakeItNowLeavesTheNoticePendingNotLost()
    {
        Deposited();
        _central.NoticeAsync(Arg.Any<NoticeRequest>(), Arg.Any<CentralAuth>(), Arg.Any<CancellationToken>()).Returns(Result<NoticeResult>.Unavailable("the service client was not accepted"));

        await Notices.OnStorageAsync(NoticeKinds.Withdrawn, Withdrawal(), Ct);

        var notice = _added.ShouldHaveSingleItem();
        notice.State.ShouldBe(NoticeState.Pending);
        notice.LastError.ShouldContain("not accepted");
        await _retention.Received().SaveAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task WithoutAServiceClientTheNoticeWaitsForAPersonsSendNow()
    {
        _options.ServiceClientSecret = null;
        Deposited();

        await Notices.OnStorageAsync(NoticeKinds.Withdrawn, Withdrawal(), Ct);

        _added.ShouldHaveSingleItem().State.ShouldBe(NoticeState.Pending);
        await _central.DidNotReceive().NoticeAsync(Arg.Any<NoticeRequest>(), Arg.Any<CentralAuth>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ARefusalForGoodFailsTheNotice()
    {
        Deposited();
        _central.NoticeAsync(Arg.Any<NoticeRequest>(), Arg.Any<CentralAuth>(), Arg.Any<CancellationToken>()).Returns(Result<NoticeResult>.Forbidden("no agreement"));

        await Notices.OnStorageAsync(NoticeKinds.Withdrawn, Withdrawal(), Ct);

        _added.ShouldHaveSingleItem().State.ShouldBe(NoticeState.Failed);
    }

    [Fact]
    public async Task AReinstatementTravelsTheSameWay()
    {
        Deposited();
        _central.NoticeAsync(Arg.Any<NoticeRequest>(), Arg.Any<CentralAuth>(), Arg.Any<CancellationToken>()).Returns(new NoticeResult(1, 0));

        await Notices.OnStorageAsync(NoticeKinds.Reinstated, Withdrawal(), Ct);

        await _central.Received(1).NoticeAsync(Arg.Is<NoticeRequest>(r => r.Kind == NoticeKinds.Reinstated), Arg.Any<CentralAuth>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task APublicationWithoutACentralArchiveDoesNothing()
    {
        _options.CentralTenant = null;
        Deposited();
        await Notices.OnStorageAsync(NoticeKinds.Withdrawn, Withdrawal(), Ct);
        _added.ShouldBeEmpty();
    }

    [Fact]
    public async Task SendingThePendingOnesStopsWhenTheCentreIsNotTakingTheServiceClient()
    {
        var one = OwnerNotice.Queue(NoticeKinds.Withdrawn, "f1", null, "legal", TestClock.Start);
        var two = OwnerNotice.Queue(NoticeKinds.Withdrawn, "f2", null, "legal", TestClock.Start);
        _retention.PendingNoticesAsync(Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns([one, two]);
        _central.NoticeAsync(Arg.Any<NoticeRequest>(), CentralAuth.Service, Arg.Any<CancellationToken>()).Returns(Result<NoticeResult>.Unavailable("not accepted"));

        (await Notices.SendPendingAsync(CentralAuth.Service, 10, Ct)).ShouldBe(0);

        await _central.Received(1).NoticeAsync(Arg.Any<NoticeRequest>(), Arg.Any<CentralAuth>(), Arg.Any<CancellationToken>());
        two.Attempts.ShouldBe(0);
    }

    [Fact]
    public async Task APersonsSendNowDeliversWhatWaited()
    {
        var one = OwnerNotice.Queue(NoticeKinds.Withdrawn, "f1", null, "legal", TestClock.Start);
        var two = OwnerNotice.Queue(NoticeKinds.RightsExpired, "f2", null, "licence ended", TestClock.Start);
        _retention.PendingNoticesAsync(Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns([one, two]);
        _central.NoticeAsync(Arg.Any<NoticeRequest>(), CentralAuth.Caller, Arg.Any<CancellationToken>()).Returns(new NoticeResult(1, 0));

        (await Notices.SendPendingAsync(CentralAuth.Caller, 10, Ct)).ShouldBe(2);

        one.State.ShouldBe(NoticeState.Sent);
        two.State.ShouldBe(NoticeState.Sent);
    }
}
