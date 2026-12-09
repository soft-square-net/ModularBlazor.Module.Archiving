using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Archiving.Core.CentralAggregate;
using soft.square.net.WebApi.Modules.Archiving.Core.ConnectorAggregate;
using soft.square.net.WebApi.Modules.Archiving.Core.RecordAggregate;
using soft.square.net.WebApi.Modules.Archiving.UseCases;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Central;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Connector;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Records;

namespace soft.square.net.WebApi.Modules.Archiving.UnitTests.Connector;

/// <summary>The backfill job: its state machine, and the steps that walk a publication's live posts into the deposit queue.</summary>
public class BackfillTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly DateTimeOffset Now = TestClock.Start;

    [Fact]
    public void AJobRunsPausesResumesAndCompletes()
    {
        var job = BackfillJob.Start(includeFolders: false, "u", Now);
        job.State.ShouldBe(BackfillState.Running);
        job.FoldersDone.ShouldBeTrue(); // nothing to walk without the option
        job.Advance(10, 3, 5, 5, 4, 1, 0, 0, Now);
        job.CursorPostId.ShouldBe(10);
        job.Pause(Now);
        Should.Throw<DomainException>(() => job.Advance(11, 1, 0, 0, 0, 0, 0, 0, Now)); // paused: no step
        job.Resume(Now);
        job.Complete(Now);
        job.FinishedAt.ShouldBe(Now);
        job.IsActive.ShouldBeFalse();
        Should.Throw<DomainException>(() => job.Cancel(Now));
    }

    [Fact]
    public void TheCursorNeverMovesBack()
    {
        var job = BackfillJob.Start(false, "u", Now);
        job.Advance(20, 1, 0, 0, 0, 0, 0, 0, Now);
        job.Advance(15, 1, 0, 0, 0, 0, 0, 0, Now);
        job.CursorPostId.ShouldBe(20);
        job.Posts.ShouldBe(2);
    }

    [Fact]
    public void ATenantTheCentralTenantSettingNamesIsTheCentralArchive()
    {
        var options = new ArchivingOptions { CentralTenant = "archive" };
        options.IsCentralFor("archive").ShouldBeTrue();
        options.IsCentralFor("ARCHIVE").ShouldBeTrue();
        options.IsCentralFor("daily").ShouldBeFalse();
        options.IsCentralFor(null).ShouldBeFalse();
        new ArchivingOptions { Mode = ArchivingModes.Central }.IsCentralFor("daily").ShouldBeTrue();
        new ArchivingOptions().IsCentralFor("daily").ShouldBeFalse();
    }

    [Fact]
    public void TheConnectorGuardAsksTheTenant()
    {
        var central = Substitute.For<ICentralClient>();
        var tenant = Substitute.For<ITenantContext>();
        var options = Options.Create(new ArchivingOptions { CentralTenant = "archive" });
        tenant.TenantId.Returns("archive");
        new ConnectorGuard(options, central, TimeProvider.System, tenant).IsConnector.ShouldBeFalse();
        tenant.TenantId.Returns("daily");
        new ConnectorGuard(options, central, TimeProvider.System, tenant).IsConnector.ShouldBeTrue();
        new CentralGuard(options, TimeProvider.System, tenant).IsCentral.ShouldBeFalse();
    }

    // ---- the runner ----------------------------------------------------------------------------------------------------

    private readonly IConnectorStore _store = Substitute.For<IConnectorStore>();
    private readonly IArchiveStore _archive = Substitute.For<IArchiveStore>();
    private readonly IOwnStorage _storage = Substitute.For<IOwnStorage>();
    private readonly IMediaReader _media = Substitute.For<IMediaReader>();
    private readonly ICentralClient _central = Substitute.For<ICentralClient>();
    private readonly ArchivingOptions _options = new() { CentralTenant = "central", BackfillPostsPerStep = 2, BackfillFilesPerStep = 50 };
    private readonly List<SentDeposit> _added = [];

    private BackfillRunner Runner()
    {
        _central.Configured.Returns(true);
        _store.RulesAsync(Arg.Any<CancellationToken>()).Returns([]);
        _store.When(s => s.Add(Arg.Any<SentDeposit>())).Do(c => _added.Add(c.Arg<SentDeposit>()));
        _store.SentAsync(Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(c => _added.FirstOrDefault(d => d.SourceFileId == c.ArgAt<string>(0) && d.SourceVersion == c.ArgAt<int>(1)));
        var guard = new ConnectorGuard(Options.Create(_options), _central, new TestClock());
        var caller = new ConnectorCaller(Substitute.For<ITenantContext>(), Substitute.For<IAccessScopes>(), Substitute.For<IHttpContextAccessor>());
        var deposits = new DepositService(_store, _storage, _media, _central, guard, caller);
        var rules = new RuleDeposits(_store, _storage, _media, deposits, guard, Options.Create(_options), NullLogger<RuleDeposits>.Instance);
        return new BackfillRunner(_store, _archive, _storage, deposits, rules, guard, Options.Create(_options), NullLogger<BackfillRunner>.Instance);
    }

    private static ArchiveRecord Record(int postId) => ArchiveRecord.Start(postId, "p-" + postId, Now);

    private Guid File(int version = 1, long size = 100)
    {
        var id = Guid.NewGuid();
        _storage.ItemAsync(id, Arg.Any<CentralAuth>(), Arg.Any<CancellationToken>()).Returns(Result.Success(new OwnFile(id, "f.jpg", "image/jpeg", size, version, null, false, true, false, [])));
        _storage.ExportTicketAsync(id, Arg.Any<int>(), "central", Arg.Any<CentralAuth>(), Arg.Any<CancellationToken>())
            .Returns(Result.Success(new OwnTicket("t", "abc", size, "f.jpg", "image/jpeg", version)));
        return id;
    }

    [Fact]
    public async Task AStepQueuesAndSendsTheFilesOfTheNextPostsAndMovesTheCursor()
    {
        var runner = Runner();
        var (a, b) = (File(), File());
        _archive.LiveRecordsAfterAsync(0, 2, Arg.Any<CancellationToken>()).Returns([Record(5), Record(9)]);
        _storage.PinnedByPostAsync(5, Arg.Any<CancellationToken>()).Returns([new PinnedFile(a, null)]);
        _storage.PinnedByPostAsync(9, Arg.Any<CancellationToken>()).Returns([new PinnedFile(b, 1)]);
        _central.DepositAsync(Arg.Any<DepositRequest>(), Arg.Any<CentralAuth>(), Arg.Any<CancellationToken>())
            .Returns(_ => Result.Success(new DepositResult(Guid.NewGuid(), Guid.NewGuid(), AssetState.Importing, false)));
        var job = BackfillJob.Start(false, "u", Now);

        await runner.StepAsync(job, CentralAuth.Caller, Ct);

        job.CursorPostId.ShouldBe(9);
        (job.Posts, job.Files, job.Queued, job.Sent).ShouldBe((2, 2, 2, 2));
        _added.Count.ShouldBe(2);
        _added.ShouldAllBe(d => d.Rule == DepositRules.Backfill && d.State == SentState.Sent);
        await _store.Received(1).SaveAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AFileVersionAlreadyQueuedIsNotQueuedOrSentAgain()
    {
        var runner = Runner();
        var a = File();
        var done = SentDeposit.Queue(a.ToString("D"), 1, "f.jpg", DepositRules.OnPublish, 5, "u", Now);
        done.Accepted(Guid.NewGuid(), Guid.NewGuid(), stored: true, "abc", 100, "f.jpg", Now);
        _added.Add(done);
        _archive.LiveRecordsAfterAsync(0, 2, Arg.Any<CancellationToken>()).Returns([Record(5)]);
        _storage.PinnedByPostAsync(5, Arg.Any<CancellationToken>()).Returns([new PinnedFile(a, null)]);
        var job = BackfillJob.Start(false, "u", Now);

        await runner.StepAsync(job, CentralAuth.Caller, Ct);

        job.Skipped.ShouldBe(1);
        job.Queued.ShouldBe(0);
        _added.Count.ShouldBe(1);
        await _central.DidNotReceive().DepositAsync(Arg.Any<DepositRequest>(), Arg.Any<CentralAuth>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task WhenStorageCannotSayWhatAPostPinsTheCursorStaysBeforeIt()
    {
        var runner = Runner();
        _archive.LiveRecordsAfterAsync(0, 2, Arg.Any<CancellationToken>()).Returns([Record(5)]);
        _storage.PinnedByPostAsync(5, Arg.Any<CancellationToken>()).Returns((IReadOnlyList<PinnedFile>?)null);
        var job = BackfillJob.Start(false, "u", Now);

        await runner.StepAsync(job, CentralAuth.Caller, Ct);

        job.CursorPostId.ShouldBe(0);
        job.LastError.ShouldNotBeNull();
        job.State.ShouldBe(BackfillState.Running);
    }

    [Fact]
    public async Task AnUnreachableCentreLeavesTheFilesWaitingAndIsAskedOnlyOnce()
    {
        var runner = Runner();
        var (a, b) = (File(), File());
        _archive.LiveRecordsAfterAsync(0, 2, Arg.Any<CancellationToken>()).Returns([Record(5)]);
        _storage.PinnedByPostAsync(5, Arg.Any<CancellationToken>()).Returns([new PinnedFile(a, null), new PinnedFile(b, null)]);
        _central.DepositAsync(Arg.Any<DepositRequest>(), Arg.Any<CentralAuth>(), Arg.Any<CancellationToken>()).Returns(Result<DepositResult>.Unavailable("down"));
        var job = BackfillJob.Start(false, "u", Now);

        await runner.StepAsync(job, CentralAuth.Caller, Ct);

        (job.Queued, job.Sent, job.Waiting).ShouldBe((2, 0, 2));
        await _central.Received(1).DepositAsync(Arg.Any<DepositRequest>(), Arg.Any<CentralAuth>(), Arg.Any<CancellationToken>());
        job.CursorPostId.ShouldBe(5); // the files are queued: "Send now" or the next run sends them
    }

    [Fact]
    public async Task WithNoPostsLeftTheJobCompletes()
    {
        var runner = Runner();
        _archive.LiveRecordsAfterAsync(7, 2, Arg.Any<CancellationToken>()).Returns([]);
        var job = BackfillJob.Start(false, "u", Now);
        job.Advance(7, 1, 0, 0, 0, 0, 0, 0, Now);

        await runner.StepAsync(job, CentralAuth.Caller, Ct);

        job.State.ShouldBe(BackfillState.Completed);
    }

    [Fact]
    public async Task TheFolderRulesAreWalkedOnceAfterThePosts()
    {
        var runner = Runner();
        var folder = Guid.NewGuid();
        var f = File();
        var rule = DepositRule.Create(DepositRules.Folder, true, folder, "Photos", null, null, null, "u", Now);
        _store.RulesAsync(Arg.Any<CancellationToken>()).Returns([rule]);
        _archive.LiveRecordsAfterAsync(Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns([]);
        _storage.FilesInAsync(folder, Arg.Any<int>(), Arg.Any<CentralAuth>(), Arg.Any<CancellationToken>())
            .Returns(Result.Success<IReadOnlyList<OwnFile>>([new OwnFile(f, "f.jpg", "image/jpeg", 100, 1, folder, false, true, false, [folder])]));
        _central.DepositAsync(Arg.Any<DepositRequest>(), Arg.Any<CentralAuth>(), Arg.Any<CancellationToken>())
            .Returns(_ => Result.Success(new DepositResult(Guid.NewGuid(), Guid.NewGuid(), AssetState.Stored, false)));
        var job = BackfillJob.Start(includeFolders: true, "u", Now);

        await runner.StepAsync(job, CentralAuth.Caller, Ct); // walks the folders
        job.FoldersDone.ShouldBeTrue();
        job.Sent.ShouldBe(1);
        job.State.ShouldBe(BackfillState.Running);

        await runner.StepAsync(job, CentralAuth.Caller, Ct); // then completes
        job.State.ShouldBe(BackfillState.Completed);
        await _central.Received(1).DepositAsync(Arg.Any<DepositRequest>(), Arg.Any<CentralAuth>(), Arg.Any<CancellationToken>());
    }
}
