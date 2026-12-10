using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Archiving.Core.CentralAggregate;
using soft.square.net.WebApi.Modules.Archiving.Core.ConnectorAggregate;
using soft.square.net.WebApi.Modules.Archiving.UseCases;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Central;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Connector;

namespace soft.square.net.WebApi.Modules.Archiving.UnitTests.Connector;

/// <summary>A folder rule reacts to Storage's file-created (the first upload) and file-versioned (a new version) the same way.</summary>
public class FolderRuleEventTests
{
    private static readonly DateTimeOffset Now = TestClock.Start;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly IConnectorStore _store = Substitute.For<IConnectorStore>();
    private readonly IOwnStorage _storage = Substitute.For<IOwnStorage>();
    private readonly IMediaReader _media = Substitute.For<IMediaReader>();
    private readonly ICentralClient _central = Substitute.For<ICentralClient>();
    private readonly List<SentDeposit> _added = [];
    private readonly Guid _folder = Guid.NewGuid();

    private RuleDeposits Rules(long? maxBytes = null)
    {
        _central.Configured.Returns(true);
        _store.RulesAsync(Arg.Any<CancellationToken>()).Returns([DepositRule.Create(DepositRules.Folder, true, _folder, "Photos", null, null, maxBytes, "u", Now)]);
        _store.When(s => s.Add(Arg.Any<SentDeposit>())).Do(c => _added.Add(c.Arg<SentDeposit>()));
        _store.SentAsync(Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(c => _added.FirstOrDefault(d => d.SourceFileId == c.ArgAt<string>(0) && d.SourceVersion == c.ArgAt<int>(1)));
        _central.DepositAsync(Arg.Any<DepositRequest>(), Arg.Any<CentralAuth>(), Arg.Any<CancellationToken>())
            .Returns(_ => Result.Success(new DepositResult(Guid.NewGuid(), Guid.NewGuid(), AssetState.Importing, false)));
        var options = Options.Create(new ArchivingOptions { CentralTenant = "central", ServiceAuthority = "https://id.test", ServiceClientId = "svc", ServiceClientSecret = "s" });
        var guard = new ConnectorGuard(options, _central, new TestClock());
        var caller = new ConnectorCaller(Substitute.For<ITenantContext>(), Substitute.For<IAccessScopes>(), Substitute.For<IHttpContextAccessor>());
        var deposits = new DepositService(_store, _storage, _media, _central, guard, caller);
        return new RuleDeposits(_store, _storage, _media, deposits, guard, options, NullLogger<RuleDeposits>.Instance);
    }

    private Guid File(int version, bool inFolder = true, long size = 100)
    {
        var id = Guid.NewGuid();
        _storage.ItemAsync(id, Arg.Any<CentralAuth>(), Arg.Any<CancellationToken>())
            .Returns(Result.Success(new OwnFile(id, "f.jpg", "image/jpeg", size, version, null, false, true, false, inFolder ? [_folder] : [Guid.NewGuid()])));
        _storage.ExportTicketAsync(id, Arg.Any<int>(), "central", Arg.Any<CentralAuth>(), Arg.Any<CancellationToken>())
            .Returns(Result.Success(new OwnTicket("t", "abc", size, "f.jpg", "image/jpeg", version)));
        return id;
    }

    private static StorageFileData Data(string change, Guid id, int version) => new(change, id, "File", "f.jpg", null, version, "ana", Now, null);

    [Fact]
    public void TheManifestSubscribesToBothEvents()
    {
        ArchivingEvents.Subscriptions.ShouldContain(ArchivingEvents.FileCreated);
        ArchivingEvents.Subscriptions.ShouldContain(ArchivingEvents.FileVersioned);
    }

    [Fact]
    public async Task AFirstUploadIntoTheRulesFolderIsDeposited()
    {
        var rules = Rules();
        var id = File(1);

        await rules.OnFileAddedAsync(Data("created", id, 1), Ct);

        var deposit = _added.Single();
        (deposit.SourceFileId, deposit.SourceVersion, deposit.Rule, deposit.State).ShouldBe((id.ToString("D"), 1, DepositRules.Folder, SentState.Sent));
    }

    [Fact]
    public async Task ANewVersionIsDepositedAsBefore()
    {
        var rules = Rules();
        var id = File(2);

        await rules.OnFileAddedAsync(Data("versioned", id, 2), Ct);

        _added.Single().SourceVersion.ShouldBe(2);
    }

    [Fact]
    public async Task TheSameFileVersionIsOneDepositWhicheverEventSaysIt()
    {
        var rules = Rules();
        var id = File(1);

        await rules.OnFileAddedAsync(Data("created", id, 1), Ct);
        await rules.OnFileAddedAsync(Data("versioned", id, 1), Ct);

        _added.Count.ShouldBe(1);
        await _central.Received(1).DepositAsync(Arg.Any<DepositRequest>(), Arg.Any<CentralAuth>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AFileOutsideTheFolderIsNotDeposited()
    {
        var rules = Rules();
        var id = File(1, inFolder: false);

        await rules.OnFileAddedAsync(Data("created", id, 1), Ct);

        _added.ShouldBeEmpty();
        await _central.DidNotReceive().DepositAsync(Arg.Any<DepositRequest>(), Arg.Any<CentralAuth>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ARuleFilterStillAppliesToAFirstUpload()
    {
        var rules = Rules(maxBytes: 50);
        var id = File(1, size: 100);

        await rules.OnFileAddedAsync(Data("created", id, 1), Ct);

        _added.ShouldBeEmpty();
    }

    [Fact]
    public async Task AFolderIsNeverDeposited()
    {
        var rules = Rules();

        await rules.OnFileAddedAsync(new StorageFileData("created", Guid.NewGuid(), "Folder", "Photos", null, null, "ana", Now, null), Ct);

        _added.ShouldBeEmpty();
    }
}
