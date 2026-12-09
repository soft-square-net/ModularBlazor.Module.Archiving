using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Archiving.Core.CentralAggregate;
using soft.square.net.WebApi.Modules.Archiving.Core.ConnectorAggregate;
using soft.square.net.WebApi.Modules.Archiving.UseCases;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Central;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Connector;

namespace soft.square.net.WebApi.Modules.Archiving.UnitTests.Connector;

/// <summary>Sending one deposit: what is read from the publication, what the centre answers, and the state each outcome leaves.</summary>
public class DepositServiceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly IConnectorStore _store = Substitute.For<IConnectorStore>();
    private readonly IOwnStorage _storage = Substitute.For<IOwnStorage>();
    private readonly IMediaReader _media = Substitute.For<IMediaReader>();
    private readonly ICentralClient _central = Substitute.For<ICentralClient>();
    private readonly ArchivingOptions _options = new() { CentralTenant = "central" };
    private readonly TestClock _clock = new();
    private readonly Guid _file = Guid.NewGuid();

    public DepositServiceTests()
    {
        _central.Configured.Returns(true);
    }

    private DepositService Service
    {
        get
        {
            var guard = new ConnectorGuard(Options.Create(_options), _central, _clock);
            var caller = new ConnectorCaller(Substitute.For<ITenantContext>(), Substitute.For<IAccessScopes>(), Substitute.For<IHttpContextAccessor>());
            return new DepositService(_store, _storage, _media, _central, guard, caller);
        }
    }

    private OwnFile File(bool clean = true, bool folder = false, int version = 1) =>
        new(_file, "a.jpg", "image/jpeg", 100, version, null, folder, clean, false, []);

    private SentDeposit Pending(int version = 1) => SentDeposit.Queue(_file.ToString("D"), version, "a.jpg", DepositRules.OnPublish, 7, "u", TestClock.Start);

    private void Healthy()
    {
        _storage.ItemAsync(_file, Arg.Any<CentralAuth>(), Arg.Any<CancellationToken>()).Returns(Result.Success(File()));
        _media.ReadAsync(_file, Arg.Any<CentralAuth>(), Arg.Any<CancellationToken>()).Returns(new FileMeta("cc-by", "Holder", null, [], []));
        _storage.ExportTicketAsync(_file, 1, "central", Arg.Any<CentralAuth>(), Arg.Any<CancellationToken>())
            .Returns(Result.Success(new OwnTicket("t", "abc", 100, "a.jpg", "image/jpeg", 1)));
    }

    [Fact]
    public async Task AHealthyDepositIsSentWithTheMediaTextsAndTheTicket()
    {
        Healthy();
        var asset = Guid.NewGuid();
        DepositRequest? seen = null;
        _central.DepositAsync(Arg.Do<DepositRequest>(r => seen = r), Arg.Any<CentralAuth>(), Arg.Any<CancellationToken>())
            .Returns(Result.Success(new DepositResult(asset, Guid.NewGuid(), AssetState.Importing, false)));

        var deposit = await Service.SendAsync(Pending(), CentralAuth.Caller, DepositOverrides.None, Ct);

        deposit.State.ShouldBe(SentState.Sent);
        deposit.AssetId.ShouldBe(asset);
        seen.ShouldNotBeNull();
        seen.Ticket.ShouldBe("t");
        seen.Licence.ShouldBe("cc-by");
        seen.DepositRule.ShouldBe(DepositRules.OnPublish);
    }

    [Fact]
    public async Task AnOverrideBeatsTheMediaLicence()
    {
        Healthy();
        DepositRequest? seen = null;
        _central.DepositAsync(Arg.Do<DepositRequest>(r => seen = r), Arg.Any<CentralAuth>(), Arg.Any<CancellationToken>())
            .Returns(Result.Success(new DepositResult(Guid.NewGuid(), Guid.NewGuid(), AssetState.Stored, false)));

        var deposit = await Service.SendAsync(Pending(), CentralAuth.Caller, new DepositOverrides(Licence: "own"), Ct);

        seen!.Licence.ShouldBe("own");
        deposit.State.ShouldBe(SentState.Stored);
    }

    [Fact]
    public async Task WithoutACentralTenantTheDepositWaits()
    {
        _options.CentralTenant = null;
        var deposit = await Service.SendAsync(Pending(), CentralAuth.Caller, DepositOverrides.None, Ct);
        deposit.State.ShouldBe(SentState.Pending);
        deposit.LastError.ShouldBe(ConnectorMessages.NotConfigured);
        await _central.DidNotReceiveWithAnyArgs().DepositAsync(default!, default, default);
    }

    [Fact]
    public async Task AFileStillBeingScannedWaits()
    {
        _storage.ItemAsync(_file, Arg.Any<CentralAuth>(), Arg.Any<CancellationToken>()).Returns(Result.Success(File(clean: false)));
        var deposit = await Service.SendAsync(Pending(), CentralAuth.Caller, DepositOverrides.None, Ct);
        deposit.State.ShouldBe(SentState.Pending);
        deposit.LastError.ShouldBe(ConnectorMessages.NotReady);
    }

    [Fact]
    public async Task AFolderIsRefused()
    {
        _storage.ItemAsync(_file, Arg.Any<CentralAuth>(), Arg.Any<CancellationToken>()).Returns(Result.Success(File(folder: true)));
        (await Service.SendAsync(Pending(), CentralAuth.Caller, DepositOverrides.None, Ct)).State.ShouldBe(SentState.Refused);
    }

    [Fact]
    public async Task AVersionThatDoesNotExistIsRefused()
    {
        _storage.ItemAsync(_file, Arg.Any<CentralAuth>(), Arg.Any<CancellationToken>()).Returns(Result.Success(File(version: 1)));
        (await Service.SendAsync(Pending(version: 3), CentralAuth.Caller, DepositOverrides.None, Ct)).State.ShouldBe(SentState.Refused);
    }

    [Fact]
    public async Task TheCentreSayingForbiddenRefusesAndSayingUnavailableWaits()
    {
        Healthy();
        _central.DepositAsync(default!, default, default).ReturnsForAnyArgs(Result<DepositResult>.Forbidden("no agreement"));
        (await Service.SendAsync(Pending(), CentralAuth.Caller, DepositOverrides.None, Ct)).State.ShouldBe(SentState.Refused);

        _central.DepositAsync(default!, default, default).ReturnsForAnyArgs(Result<DepositResult>.Unavailable("down"));
        var again = await Service.SendAsync(Pending(), CentralAuth.Caller, DepositOverrides.None, Ct);
        again.State.ShouldBe(SentState.Pending);
        again.LastError.ShouldBe("down");
    }

    [Fact]
    public async Task ASentDepositIsNotSentAgain()
    {
        var deposit = Pending();
        deposit.Accepted(Guid.NewGuid(), Guid.NewGuid(), true, "abc", 1, "a.jpg", TestClock.Start);
        await Service.SendAsync(deposit, CentralAuth.Caller, DepositOverrides.None, Ct);
        await _storage.DidNotReceiveWithAnyArgs().ItemAsync(default, default, default);
    }

    [Fact]
    public async Task QueueingTheSameFileVersionTwiceKeepsOneRow()
    {
        var first = await Service.QueueAsync(_file, 1, "a.jpg", DepositRules.Manual, null, "u", Ct);
        first.IsNew.ShouldBeTrue();
        _store.SentAsync(_file.ToString("D"), 1, Arg.Any<CancellationToken>()).Returns(first.Deposit);
        var second = await Service.QueueAsync(_file, 1, "a.jpg", DepositRules.Manual, null, "u", Ct);
        second.IsNew.ShouldBeFalse();
        second.Deposit.ShouldBeSameAs(first.Deposit);
        _store.Received(1).Add(Arg.Any<SentDeposit>());
    }
}
