using Ardalis.Result;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Messaging;
using soft.square.net.WebApi.Contracts.Security;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Archiving.Core.CentralAggregate;
using soft.square.net.WebApi.Modules.Archiving.Core.RetentionAggregate;
using soft.square.net.WebApi.Modules.Archiving.Infrastructure.Data;
using soft.square.net.WebApi.Modules.Archiving.IntegrationTests.Data;
using soft.square.net.WebApi.Modules.Archiving.UseCases;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Central;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Retention;

namespace soft.square.net.WebApi.Modules.Archiving.IntegrationTests.Retention;

/// <summary>
/// Takedowns, holds, retention policies and the two-step purge, through the use cases on a real (SQLite) database, with Storage and the
/// agreements replaced. One archive tenant ("central"), one publication ("acme") that deposited files.
/// </summary>
public sealed class RetentionFlowTests : IDisposable
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly DateTimeOffset Start = new(2026, 11, 20, 9, 0, 0, TimeSpan.Zero);
    private const string Hash = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    private readonly ArchivingDatabase _db = new();
    private readonly StillClock _clock = new(Start);
    private readonly IRetentionStorage _storage = Substitute.For<IRetentionStorage>();
    private readonly IIntegrationEvents _events = Substitute.For<IIntegrationEvents>();
    private readonly IAgreementSource _agreements = Substitute.For<IAgreementSource>();
    private readonly ArchivingOptions _options = new() { Mode = ArchivingModes.Central, MaxPurgesPerSweep = 10 };

    public RetentionFlowTests()
    {
        _storage.PlaceLegalHoldAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(_ => Result.Success(Guid.NewGuid()));
        _storage.ReleaseHoldAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Result.Success());
        _storage.PurgeAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Result.Success());
        _agreements.ListAsync(Arg.Any<CancellationToken>()).Returns(new List<Agreement>
        {
            new(Guid.NewGuid(), "acme", "central", "Active", [Agreement.ArchiveDeposit, Agreement.ArchiveRead], "organization", null, Start, Start, null),
            new(Guid.NewGuid(), "other", "central", "Active", [Agreement.ArchiveDeposit, Agreement.ArchiveRead], "organization", null, Start, Start, null)
        });
    }

    public void Dispose() => _db.Dispose();

    private sealed class StillClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    /// <summary>One request: a person of the archive tenant holding these permissions, or a user of <paramref name="publication"/> calling across tenants.</summary>
    private sealed class Scope : IDisposable
    {
        public ArchivingDbContext Db { get; }
        public ArchiveCaller Caller { get; }
        public CentralGuard Guard { get; }
        public ICentralStore Central { get; }
        public IRetentionStore Retention { get; }
        public ActivityLog Log { get; }
        public WithdrawalService Withdrawals { get; }
        public PurgeExecutor Executor { get; }
        public AgreementResolver Agreements { get; }

        public Scope(RetentionFlowTests t, string user, string[] permissions, string? publication = null)
        {
            Db = t._db.For("central");
            var tenant = Substitute.For<ITenantContext>();
            tenant.TenantId.Returns("central");
            tenant.IsCrossTenant.Returns(publication is not null);
            tenant.CallerTenantId.Returns(publication);
            var scopes = Substitute.For<IAccessScopes>();
            scopes.UserId.Returns(user);
            scopes.HasPermissionAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(call => permissions.Contains(call.Arg<string>()));
            Caller = new ArchiveCaller(tenant, scopes, Substitute.For<IHttpContextAccessor>());
            Guard = new CentralGuard(Options.Create(t._options), t._clock);
            Central = new CentralStore(Db);
            Retention = new RetentionStore(Db);
            Log = new ActivityLog(Central, Caller, t._clock);
            Withdrawals = new WithdrawalService(Retention, Log, t._events, t._clock);
            Executor = new PurgeExecutor(Central, Retention, t._storage, Log, t._events, t._clock);
            Agreements = new AgreementResolver(t._agreements, Caller);
        }

        public RetentionSweep Sweep(RetentionFlowTests t) => new(Central, Retention, Executor, Log, t._events, Options.Create(t._options), t._clock);

        public void Dispose() => Db.Dispose();
    }

    private static readonly string[] Staff = [ArchivingPermissions.CentralManage, ArchivingPermissions.CentralCurate, ArchivingPermissions.Purge];
    private static readonly string[] Legal = [ArchivingPermissions.LegalHold];

    private async Task<(Guid CollectionId, Guid AssetId)> SeedAsync(string source = "acme", string file = "file-1", int version = 1, bool stored = true, long size = 10,
        DateTimeOffset? at = null)
    {
        await using var context = _db.For("central");
        var store = new CentralStore(context);
        var collection = await store.CollectionOfAsync(source, Ct);
        if (collection is null)
        {
            collection = Collection.Open(source, source, ArchiveVisibility.Organization, null, Start);
            store.Add(collection);
        }
        var asset = ArchiveAsset.Deposit(collection, file, version, new ArchiveAsset.Manifest(file + ".jpg", "image/jpeg", size, Hash, "Own", null, [], [], [], [], null, null, null, "publish"),
            ArchiveVisibility.Organization, null, true, "u", at ?? Start);
        collection.Reserve(size, Start);
        if (stored) asset.Stored(Guid.NewGuid(), Start);
        store.Add(asset);
        await store.SaveAsync(Ct);
        return (collection.Id, asset.Id);
    }

    private async Task<ArchiveAsset> AssetAsync(Guid id)
    {
        await using var context = _db.For("central");
        return (await new CentralStore(context).AssetAsync(id, Ct))!;
    }

    // ---- takedowns: the owner tells the centre ------------------------------------------------------------------------

    private async Task<Result<NoticeResult>> NoticeAsync(string kind, string file, int? version = null, string publication = "acme", string reason = "legal")
    {
        using var s = new Scope(this, "owner-bot", [], publication);
        return await new ReceiveNoticeHandler(s.Central, s.Retention, s.Withdrawals, s.Agreements, s.Guard, s.Caller)
            .Handle(new ReceiveNoticeCommand(new NoticeRequest(kind, file, version, reason)), Ct);
    }

    [Fact]
    public async Task AnOwnersWithdrawalWithdrawsEveryVersionOfTheFileAndKeepsIt()
    {
        var (_, v1) = await SeedAsync(version: 1);
        var (_, v2) = await SeedAsync(version: 2);
        var (_, other) = await SeedAsync(file: "file-2");

        var answer = await NoticeAsync(NoticeKinds.Withdrawn, "file-1");

        answer.IsSuccess.ShouldBeTrue();
        answer.Value.Applied.ShouldBe(2);
        (await AssetAsync(v1)).State.ShouldBe(AssetState.Withdrawn);
        (await AssetAsync(v2)).State.ShouldBe(AssetState.Withdrawn);
        (await AssetAsync(other)).State.ShouldBe(AssetState.Stored);
        (await AssetAsync(v1)).WithdrawnReason.ShouldBe("legal");
        _events.Received(2).Publish(RetentionEventTypes.AssetWithdrawn, Arg.Any<object>(), Arg.Any<string>());
    }

    [Fact]
    public async Task AWithdrawalOfOneVersionLeavesTheOthers()
    {
        var (_, v1) = await SeedAsync(version: 1);
        var (_, v2) = await SeedAsync(version: 2);

        (await NoticeAsync(NoticeKinds.Withdrawn, "file-1", version: 2)).Value.Applied.ShouldBe(1);

        (await AssetAsync(v1)).State.ShouldBe(AssetState.Stored);
        (await AssetAsync(v2)).State.ShouldBe(AssetState.Withdrawn);
    }

    [Fact]
    public async Task ANoticeTwiceChangesNothingTheSecondTime()
    {
        await SeedAsync();
        (await NoticeAsync(NoticeKinds.Withdrawn, "file-1")).Value.Applied.ShouldBe(1);
        var again = await NoticeAsync(NoticeKinds.Withdrawn, "file-1", reason: "second reason");
        again.Value.Applied.ShouldBe(0);
        again.Value.Ignored.ShouldBe(1);
    }

    [Fact]
    public async Task TheOwnerReinstatesWhatTheOwnerWithdrew()
    {
        var (_, id) = await SeedAsync();
        await NoticeAsync(NoticeKinds.Withdrawn, "file-1");

        (await NoticeAsync(NoticeKinds.Reinstated, "file-1")).Value.Applied.ShouldBe(1);

        (await AssetAsync(id)).State.ShouldBe(AssetState.Stored);
    }

    [Fact]
    public async Task TheOwnerCannotReinstateWhatTheCentralUnitWithdrew()
    {
        var (_, id) = await SeedAsync();
        using (var s = new Scope(this, "alice", Staff))
        {
            (await new WithdrawAssetHandler(s.Central, s.Guard, s.Caller, s.Log).Handle(new WithdrawAssetCommand(id, "editorial"), Ct)).IsSuccess.ShouldBeTrue();
        }

        var answer = await NoticeAsync(NoticeKinds.Reinstated, "file-1");

        answer.Value.Applied.ShouldBe(0);
        (await AssetAsync(id)).State.ShouldBe(AssetState.Withdrawn);
    }

    [Fact]
    public async Task TheCentralUnitCanReinstateItsOwnWithdrawalButNotTheOwners()
    {
        var (_, central) = await SeedAsync(file: "c");
        var (_, owner) = await SeedAsync(file: "o");
        using (var s = new Scope(this, "alice", Staff))
            await new WithdrawAssetHandler(s.Central, s.Guard, s.Caller, s.Log).Handle(new WithdrawAssetCommand(central, "editorial"), Ct);
        await NoticeAsync(NoticeKinds.RightsExpired, "o", reason: "licence ended");

        using var staff = new Scope(this, "alice", Staff);
        var handler = new ReinstateAssetHandler(staff.Central, staff.Retention, staff.Withdrawals, staff.Guard, staff.Caller);

        (await handler.Handle(new ReinstateAssetCommand(central), Ct)).IsSuccess.ShouldBeTrue();
        (await handler.Handle(new ReinstateAssetCommand(owner), Ct)).Status.ShouldBe(ResultStatus.Conflict);
        (await AssetAsync(central)).State.ShouldBe(AssetState.Stored);
        (await AssetAsync(owner)).State.ShouldBe(AssetState.Withdrawn);
    }

    [Fact]
    public async Task APublicationOnlyChangesItsOwnFiles()
    {
        var (_, mine) = await SeedAsync("acme", "file-1");
        var (_, theirs) = await SeedAsync("other", "file-1");

        await NoticeAsync(NoticeKinds.Withdrawn, "file-1", publication: "acme");

        (await AssetAsync(mine)).State.ShouldBe(AssetState.Withdrawn);
        (await AssetAsync(theirs)).State.ShouldBe(AssetState.Stored);
    }

    [Fact]
    public async Task ANoticeNeedsAnActiveAgreementAndAKnownKind()
    {
        await SeedAsync();
        (await NoticeAsync(NoticeKinds.Withdrawn, "file-1", publication: "stranger")).Status.ShouldBe(ResultStatus.Forbidden);
        (await NoticeAsync("explode", "file-1")).Status.ShouldBe(ResultStatus.Invalid);
    }

    // ---- legal holds --------------------------------------------------------------------------------------------------

    [Fact]
    public async Task ALegalHoldIsPlacedInStorageAndInTheArchive()
    {
        var (_, id) = await SeedAsync();
        using var s = new Scope(this, "legal-officer", Legal);

        var hold = await new PlaceLegalHoldHandler(s.Central, s.Retention, _storage, s.Guard, s.Caller, s.Log)
            .Handle(new PlaceLegalHoldCommand(id, "case-12", "court order"), Ct);

        hold.IsSuccess.ShouldBeTrue();
        hold.Value.InStorage.ShouldBeTrue();
        await _storage.Received(1).PlaceLegalHoldAsync(Arg.Any<Guid>(), "legal:case-12", "court order", Arg.Any<CancellationToken>());
        (await s.Retention.ActiveHoldsOfAsync(id, Ct)).Count.ShouldBe(1);
    }

    [Fact]
    public async Task APlacingNeedsTheLegalHoldRight()
    {
        var (_, id) = await SeedAsync();
        using var s = new Scope(this, "alice", Staff);
        (await new PlaceLegalHoldHandler(s.Central, s.Retention, _storage, s.Guard, s.Caller, s.Log).Handle(new PlaceLegalHoldCommand(id, "c", "r"), Ct))
            .Status.ShouldBe(ResultStatus.Forbidden);
    }

    [Fact]
    public async Task TheSameCaseTwiceIsOneHold()
    {
        var (_, id) = await SeedAsync();
        using var s = new Scope(this, "legal-officer", Legal);
        var handler = new PlaceLegalHoldHandler(s.Central, s.Retention, _storage, s.Guard, s.Caller, s.Log);

        var first = await handler.Handle(new PlaceLegalHoldCommand(id, "case-12", "court order"), Ct);
        var second = await handler.Handle(new PlaceLegalHoldCommand(id, "CASE-12", "court order"), Ct);

        second.Value.Id.ShouldBe(first.Value.Id);
        await _storage.Received(1).PlaceLegalHoldAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AHoldStorageRefusesIsNotRecorded()
    {
        var (_, id) = await SeedAsync();
        _storage.PlaceLegalHoldAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Result<Guid>.Unavailable("down"));
        using var s = new Scope(this, "legal-officer", Legal);

        var hold = await new PlaceLegalHoldHandler(s.Central, s.Retention, _storage, s.Guard, s.Caller, s.Log).Handle(new PlaceLegalHoldCommand(id, "c", "r"), Ct);

        hold.Status.ShouldBe(ResultStatus.Unavailable);
        (await s.Retention.ActiveHoldsOfAsync(id, Ct)).ShouldBeEmpty();
    }

    [Fact]
    public async Task ReleasingAHoldReleasesItInStorageToo()
    {
        var (_, id) = await SeedAsync();
        Guid holdId;
        using (var s = new Scope(this, "legal-officer", Legal))
            holdId = (await new PlaceLegalHoldHandler(s.Central, s.Retention, _storage, s.Guard, s.Caller, s.Log).Handle(new PlaceLegalHoldCommand(id, "c", "r"), Ct)).Value.Id;

        using var release = new Scope(this, "legal-officer", Legal);
        var released = await new ReleaseLegalHoldHandler(release.Central, release.Retention, _storage, release.Guard, release.Caller, release.Log)
            .Handle(new ReleaseLegalHoldCommand(holdId), Ct);

        released.Value.Active.ShouldBeFalse();
        await _storage.Received(1).ReleaseHoldAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
        (await release.Retention.ActiveHoldsOfAsync(id, Ct)).ShouldBeEmpty();
    }

    // ---- the two-step purge -------------------------------------------------------------------------------------------

    private async Task<PurgeRequestDto> RequestAsync(Guid assetId, string by = "alice", string reason = "obsolete")
    {
        using var s = new Scope(this, by, Staff);
        var asked = await new RequestPurgeHandler(s.Central, s.Retention, s.Guard, s.Caller, s.Log, _events).Handle(new RequestPurgeCommand(assetId, reason), Ct);
        asked.IsSuccess.ShouldBeTrue(string.Join(" ", asked.Errors));
        return asked.Value;
    }

    private async Task<Result<PurgeRequestDto>> CentralApproveAsync(Guid id, string by = "bob", string[]? permissions = null)
    {
        using var s = new Scope(this, by, permissions ?? Staff);
        return await new ApprovePurgeHandler(s.Central, s.Retention, s.Executor, s.Guard, s.Caller, s.Log).Handle(new ApprovePurgeCommand(id), Ct);
    }

    private async Task<Result<PurgeRequestDto>> OwnerDecideAsync(Guid id, bool approve, string publication = "acme", string? reason = null)
    {
        using var s = new Scope(this, "owner-user", [], publication);
        return await new OwnerDecidePurgeHandler(s.Central, s.Retention, s.Executor, s.Agreements, s.Guard, s.Caller, s.Log).Handle(new OwnerDecidePurgeCommand(id, approve, reason), Ct);
    }

    [Fact]
    public async Task NothingIsDeletedUntilBothApprovalsAreIn()
    {
        var (_, assetId) = await SeedAsync();
        var request = await RequestAsync(assetId);

        (await CentralApproveAsync(request.Id)).Value.State.ShouldBe("Requested");
        await _storage.DidNotReceive().PurgeAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
        (await AssetAsync(assetId)).State.ShouldBe(AssetState.Stored);

        var done = await OwnerDecideAsync(request.Id, approve: true);

        done.Value.State.ShouldBe("Executed");
        await _storage.Received(1).PurgeAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
        (await AssetAsync(assetId)).State.ShouldBe(AssetState.Purged);
        _events.Received(1).Publish(RetentionEventTypes.AssetPurged, Arg.Any<object>(), Arg.Any<string>());
    }

    [Fact]
    public async Task APurgeGivesItsBytesBackToTheCollectionsQuota()
    {
        var (collectionId, assetId) = await SeedAsync(size: 250);
        await using (var before = _db.For("central")) (await new CentralStore(before).CollectionAsync(collectionId, Ct))!.UsedBytes.ShouldBe(250);

        var request = await RequestAsync(assetId);
        await OwnerDecideAsync(request.Id, true);
        await CentralApproveAsync(request.Id);

        await using var after = _db.For("central");
        var collection = (await new CentralStore(after).CollectionAsync(collectionId, Ct))!;
        collection.UsedBytes.ShouldBe(0);
        collection.Assets.ShouldBe(0);
    }

    [Fact]
    public async Task ThePersonWhoAskedCannotApproveForTheCentre()
    {
        var (_, assetId) = await SeedAsync();
        var request = await RequestAsync(assetId, by: "alice");

        (await CentralApproveAsync(request.Id, by: "alice")).Status.ShouldBe(ResultStatus.Conflict);
    }

    [Fact]
    public async Task TheCentralApprovalNeedsThePurgeRightWithTheManageRight()
    {
        var (_, assetId) = await SeedAsync();
        var request = await RequestAsync(assetId);

        (await CentralApproveAsync(request.Id, permissions: [ArchivingPermissions.CentralManage])).Status.ShouldBe(ResultStatus.Forbidden);
        (await CentralApproveAsync(request.Id, permissions: [ArchivingPermissions.Purge])).Status.ShouldBe(ResultStatus.Forbidden);
    }

    [Fact]
    public async Task OnlyTheOwnerOfTheFileAnswersForIt()
    {
        var (_, assetId) = await SeedAsync("acme");
        var request = await RequestAsync(assetId);

        (await OwnerDecideAsync(request.Id, true, publication: "other")).Status.ShouldBe(ResultStatus.NotFound);
        (await OwnerDecideAsync(request.Id, true, publication: "stranger")).Status.ShouldBe(ResultStatus.Forbidden);
        await _storage.DidNotReceive().PurgeAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task TheOwnersRefusalEndsTheRequest()
    {
        var (_, assetId) = await SeedAsync();
        var request = await RequestAsync(assetId);

        var refused = await OwnerDecideAsync(request.Id, approve: false, reason: "we still use it");

        refused.Value.State.ShouldBe("Rejected");
        refused.Value.RejectedReason.ShouldBe("we still use it");
        (await CentralApproveAsync(request.Id)).Status.ShouldBe(ResultStatus.Conflict);
        (await AssetAsync(assetId)).State.ShouldBe(AssetState.Stored);
    }

    [Fact]
    public async Task AnOwnerSeesOnlyItsOwnRequests()
    {
        var (_, mine) = await SeedAsync("acme", "a");
        var (_, theirs) = await SeedAsync("other", "b");
        await RequestAsync(mine);
        await RequestAsync(theirs);

        using var s = new Scope(this, "owner-user", [], "acme");
        var list = await new ListOwnerPurgesHandler(s.Retention, s.Agreements, s.Guard, s.Caller).Handle(new ListOwnerPurgesQuery(), Ct);

        list.Value.Count.ShouldBe(1);
        list.Value[0].AssetId.ShouldBe(mine);
    }

    [Fact]
    public async Task AFileOnLegalHoldCannotBeAskedToPurge()
    {
        var (_, assetId) = await SeedAsync();
        using (var s = new Scope(this, "legal-officer", Legal))
            await new PlaceLegalHoldHandler(s.Central, s.Retention, _storage, s.Guard, s.Caller, s.Log).Handle(new PlaceLegalHoldCommand(assetId, "case-1", "order"), Ct);

        using var staff = new Scope(this, "alice", Staff);
        (await new RequestPurgeHandler(staff.Central, staff.Retention, staff.Guard, staff.Caller, staff.Log, _events).Handle(new RequestPurgeCommand(assetId, "obsolete"), Ct))
            .Status.ShouldBe(ResultStatus.Conflict);
    }

    [Fact]
    public async Task ALegalHoldPlacedAfterTheRequestCancelsItAndBlocksTheApprovals()
    {
        var (_, assetId) = await SeedAsync();
        var request = await RequestAsync(assetId);
        using (var s = new Scope(this, "legal-officer", Legal))
            await new PlaceLegalHoldHandler(s.Central, s.Retention, _storage, s.Guard, s.Caller, s.Log).Handle(new PlaceLegalHoldCommand(assetId, "case-1", "order"), Ct);

        (await OwnerDecideAsync(request.Id, true)).Status.ShouldBe(ResultStatus.Conflict);
        (await CentralApproveAsync(request.Id)).Status.ShouldBe(ResultStatus.Conflict);
        await _storage.DidNotReceive().PurgeAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
        using var after = new Scope(this, "alice", Staff);
        (await after.Retention.PurgeAsync(request.Id, Ct))!.State.ShouldBe(PurgeState.Cancelled);
    }

    [Fact]
    public async Task AFileOnlyOneRequestAtATime()
    {
        var (_, assetId) = await SeedAsync();
        await RequestAsync(assetId);

        using var s = new Scope(this, "alice", Staff);
        (await new RequestPurgeHandler(s.Central, s.Retention, s.Guard, s.Caller, s.Log, _events).Handle(new RequestPurgeCommand(assetId, "again"), Ct))
            .Status.ShouldBe(ResultStatus.Conflict);
    }

    [Fact]
    public async Task AFileStillImportingCannotBeAskedToPurge()
    {
        var (_, assetId) = await SeedAsync(stored: false);
        using var s = new Scope(this, "alice", Staff);
        (await new RequestPurgeHandler(s.Central, s.Retention, s.Guard, s.Caller, s.Log, _events).Handle(new RequestPurgeCommand(assetId, "x"), Ct))
            .Status.ShouldBe(ResultStatus.Conflict);
    }

    [Fact]
    public async Task AStorageFailureLeavesTheRequestApprovedAndTheSweepFinishesIt()
    {
        var (_, assetId) = await SeedAsync();
        var request = await RequestAsync(assetId);
        _storage.PurgeAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Result.Unavailable("Storage is down"));
        await OwnerDecideAsync(request.Id, true);
        var approved = await CentralApproveAsync(request.Id);

        approved.Value.State.ShouldBe("Approved");
        approved.Value.Failure.ShouldBe("Storage is down");
        (await AssetAsync(assetId)).State.ShouldBe(AssetState.Stored);

        _storage.PurgeAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Result.Success());
        using var s = new Scope(this, "system", []);
        var done = await s.Sweep(this).RunAsync(Ct);

        done.Purged.ShouldBe(1);
        (await AssetAsync(assetId)).State.ShouldBe(AssetState.Purged);
    }

    [Fact]
    public async Task AWorkflowApprovalIsRequiredWhereTheDeploymentAsksForOne()
    {
        _options.PurgeNeedsWorkflow = true;
        var (_, assetId) = await SeedAsync();
        var request = await RequestAsync(assetId);
        request.NeedsWorkflow.ShouldBeTrue();
        await OwnerDecideAsync(request.Id, true);
        (await CentralApproveAsync(request.Id)).Value.State.ShouldBe("Requested");

        using var s = new Scope(this, "elsa", [ArchivingPermissions.Purge]);
        var done = await new ApprovePurgeByWorkflowHandler(s.Central, s.Retention, s.Executor, s.Guard, s.Caller, s.Log).Handle(new ApprovePurgeByWorkflowCommand(request.Id), Ct);

        done.Value.State.ShouldBe("Executed");
    }

    // ---- retention ----------------------------------------------------------------------------------------------------

    private async Task SetPolicyAsync(Guid collectionId, int? years, bool enabled = true)
    {
        using var s = new Scope(this, "manager", Staff);
        (await new SetRetentionPolicyHandler(s.Central, s.Retention, s.Guard, s.Caller, s.Log).Handle(new SetRetentionPolicyCommand(collectionId, years, enabled), Ct)).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task ThePolicyRaisesARequestForAFilePastItsTimeButNeverPurgesIt()
    {
        var (collectionId, old) = await SeedAsync(file: "old", at: Start.AddYears(-8));
        var (_, fresh) = await SeedAsync(file: "fresh", at: Start.AddYears(-2));
        await SetPolicyAsync(collectionId, 7);

        using var s = new Scope(this, "system", []);
        var done = await s.Sweep(this).RunAsync(Ct);

        done.Raised.ShouldBe(1);
        done.Purged.ShouldBe(0);
        using var check = new Scope(this, "alice", Staff);
        var (requests, _) = await check.Retention.PurgesAsync(new PurgeFilter(null, null, null, 0, 10), Ct);
        requests.Count.ShouldBe(1);
        requests[0].AssetId.ShouldBe(old);
        requests[0].Source.ShouldBe(PurgeRequest.ByRetention);
        requests[0].State.ShouldBe(PurgeState.Requested);
        (await AssetAsync(old)).State.ShouldBe(AssetState.Stored);
        (await AssetAsync(fresh)).State.ShouldBe(AssetState.Stored);
        _events.Received(1).Publish(RetentionEventTypes.RetentionDue, Arg.Any<object>(), Arg.Any<string>());
    }

    [Fact]
    public async Task TheSweepRunTwiceRaisesOneRequest()
    {
        var (collectionId, _) = await SeedAsync(at: Start.AddYears(-9));
        await SetPolicyAsync(collectionId, 5);

        using (var first = new Scope(this, "system", [])) (await first.Sweep(this).RunAsync(Ct)).Raised.ShouldBe(1);
        using (var second = new Scope(this, "system", [])) (await second.Sweep(this).RunAsync(Ct)).Raised.ShouldBe(0);
    }

    [Fact]
    public async Task AHeldFileIsNotRaisedForPurge()
    {
        var (collectionId, assetId) = await SeedAsync(at: Start.AddYears(-9));
        await SetPolicyAsync(collectionId, 5);
        using (var s = new Scope(this, "legal-officer", Legal))
            await new PlaceLegalHoldHandler(s.Central, s.Retention, _storage, s.Guard, s.Caller, s.Log).Handle(new PlaceLegalHoldCommand(assetId, "case-1", "order"), Ct);

        using var sweep = new Scope(this, "system", []);
        (await sweep.Sweep(this).RunAsync(Ct)).Raised.ShouldBe(0);
    }

    [Fact]
    public async Task KeepForeverRaisesNothingAndAPolicyCanBeSwitchedOff()
    {
        var (collectionId, _) = await SeedAsync(at: Start.AddYears(-30));
        using (var none = new Scope(this, "system", [])) (await none.Sweep(this).RunAsync(Ct)).Raised.ShouldBe(0);

        await SetPolicyAsync(collectionId, 5, enabled: false);
        using (var off = new Scope(this, "system", [])) (await off.Sweep(this).RunAsync(Ct)).Raised.ShouldBe(0);

        await SetPolicyAsync(collectionId, null);
        using var forever = new Scope(this, "system", []);
        (await forever.Sweep(this).RunAsync(Ct)).Raised.ShouldBe(0);
    }

    [Fact]
    public async Task AWithdrawnFileIsStillSubjectToRetention()
    {
        var (collectionId, assetId) = await SeedAsync(at: Start.AddYears(-9));
        await NoticeAsync(NoticeKinds.Withdrawn, "file-1");
        await SetPolicyAsync(collectionId, 5);

        using var s = new Scope(this, "system", []);
        (await s.Sweep(this).RunAsync(Ct)).Raised.ShouldBe(1);
        (await AssetAsync(assetId)).State.ShouldBe(AssetState.Withdrawn);
    }

    [Fact]
    public async Task ThePolicyHandlerRefusesAnImpossiblePeriodAndNeedsTheManageRight()
    {
        var (collectionId, _) = await SeedAsync();
        using var s = new Scope(this, "manager", Staff);
        var handler = new SetRetentionPolicyHandler(s.Central, s.Retention, s.Guard, s.Caller, s.Log);
        (await handler.Handle(new SetRetentionPolicyCommand(collectionId, 0), Ct)).Status.ShouldBe(ResultStatus.Invalid);
        (await handler.Handle(new SetRetentionPolicyCommand(Guid.NewGuid(), 5), Ct)).Status.ShouldBe(ResultStatus.NotFound);

        using var curator = new Scope(this, "curator", [ArchivingPermissions.CentralCurate]);
        (await new SetRetentionPolicyHandler(curator.Central, curator.Retention, curator.Guard, curator.Caller, curator.Log)
            .Handle(new SetRetentionPolicyCommand(collectionId, 5), Ct)).Status.ShouldBe(ResultStatus.Forbidden);
    }

    // ---- notices on the publication's side ---------------------------------------------------------------------------

    [Fact]
    public async Task ANoticeIsQueuedInThePublicationsOwnDatabaseAndKeptUntilDelivered()
    {
        await using var context = _db.For("acme");
        var store = new RetentionStore(context);
        store.Add(OwnerNotice.Queue(NoticeKinds.Withdrawn, "file-1", null, "legal", Start));
        await store.SaveAsync(Ct);

        (await store.PendingNoticesAsync(10, Ct)).Count.ShouldBe(1);
        var notice = (await store.PendingNoticesAsync(10, Ct))[0];
        notice.NotTaken("unreachable", forGood: false);
        await store.SaveAsync(Ct);
        (await store.PendingNoticesAsync(10, Ct)).Count.ShouldBe(1);

        notice.Delivered(1, Start);
        await store.SaveAsync(Ct);
        (await store.PendingNoticesAsync(10, Ct)).ShouldBeEmpty();
        (await store.NoticesAsync(0, 10, Ct)).Total.ShouldBe(1);
    }
}
