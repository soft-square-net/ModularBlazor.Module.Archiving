using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Messaging;
using soft.square.net.WebApi.Modules.Archiving.Core.CentralAggregate;
using soft.square.net.WebApi.Modules.Archiving.Core.RetentionAggregate;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Central;

namespace soft.square.net.WebApi.Modules.Archiving.UseCases.Retention;

/// <summary>What the retention use cases say.</summary>
public static class RetentionMessages
{
    public const string NoSuchHold = "The archive has no such hold.";
    public const string NoSuchPurge = "The archive has no such purge request.";
    public const string Held = "A legal hold keeps this file: release it first.";
    public const string NotPurgeable = "Only a stored or withdrawn file can be purged.";
    public const string AlreadyOpen = "This file already has a purge request waiting.";
    public const string NoCollection = "The publication has no collection in the central archive.";
    public const string Closed = "This purge request is closed.";
}

/// <summary>Who may do what in the purge flow: the central approval needs the purge right together with the right to manage the archive (never while acting as someone else).</summary>
public static class PurgeRights
{
    public static async Task<bool> CanPurgeAsync(ArchiveCaller caller, CancellationToken ct) =>
        await caller.HoldsAsync(ArchivingPermissions.Purge, ct) && await caller.HoldsAsync(ArchivingPermissions.CentralManage, ct);
}

// ---- legal holds ---------------------------------------------------------------------------------------------------

/// <summary>Places a legal hold on a file (<c>archiving.legal-hold</c>): the archive records it and Storage keeps the bytes (owner archiving, a legal hold). A held file cannot be purged.</summary>
public sealed record PlaceLegalHoldCommand(Guid AssetId, string Case, string Reason) : ICommand<Result<LegalHoldDto>>;

public sealed class PlaceLegalHoldHandler(ICentralStore store, IRetentionStore retention, IRetentionStorage storage, CentralGuard guard, ArchiveCaller caller, ActivityLog log)
    : ICommandHandler<PlaceLegalHoldCommand, Result<LegalHoldDto>>
{
    public async ValueTask<Result<LegalHoldDto>> Handle(PlaceLegalHoldCommand command, CancellationToken ct)
    {
        if (guard.NotCentral() is { } notCentral) return notCentral.As<LegalHoldDto>();
        if (!await caller.HoldsAsync(ArchivingPermissions.LegalHold, ct)) return Result<LegalHoldDto>.Forbidden(CentralMessages.Denied);
        var asset = await store.AssetAsync(command.AssetId, ct);
        if (asset is null) return Result<LegalHoldDto>.NotFound(CentralMessages.NoSuchAsset);
        if (asset.State == AssetState.Purged) return Result<LegalHoldDto>.Conflict("The file was purged: there is nothing left to hold.");
        var caseName = command.Case?.Trim() ?? "";
        if (caseName.Length == 0) return Result<LegalHoldDto>.Invalid(new ValidationError("Name the case the hold belongs to."));
        if ((await retention.ActiveHoldsOfAsync(asset.Id, ct)).FirstOrDefault(h => string.Equals(h.Case, caseName, StringComparison.OrdinalIgnoreCase)) is { } same)
            return LegalHoldDto.From(same);

        Guid? inStorage = null;
        if (asset.StorageItemId is { } item)
        {
            var placed = await storage.PlaceLegalHoldAsync(item, "legal:" + caseName, command.Reason, ct);
            if (!placed.IsSuccess) return placed.As<LegalHoldDto>();
            inStorage = placed.Value;
        }
        LegalHold hold;
        try { hold = LegalHold.Place(asset.Id, asset.CollectionId, caseName, command.Reason ?? "", inStorage, caller.UserId ?? "unknown", guard.Now); }
        catch (DomainException e) { return Result<LegalHoldDto>.Invalid(new ValidationError(e.Message)); }
        retention.Add(hold);
        // A purge waiting for approvals is pointless now: the hold is what the people deciding must hear about.
        if (await retention.OpenPurgeOfAsync(asset.Id, ct) is { State: PurgeState.Requested } waiting)
            waiting.Cancel(caller.UserId ?? "system", "A legal hold was placed: " + caseName, guard.Now);
        log.Add(RetentionKinds.HoldPlaced, asset.CollectionId, asset.Id, $"{caseName}: {hold.Reason}");
        await store.SaveAsync(ct);
        return LegalHoldDto.From(hold);
    }
}

/// <summary>Releases a legal hold (<c>archiving.legal-hold</c>, never while acting as someone else): in Storage first, then in the archive.</summary>
public sealed record ReleaseLegalHoldCommand(Guid Id) : ICommand<Result<LegalHoldDto>>;

public sealed class ReleaseLegalHoldHandler(ICentralStore store, IRetentionStore retention, IRetentionStorage storage, CentralGuard guard, ArchiveCaller caller, ActivityLog log)
    : ICommandHandler<ReleaseLegalHoldCommand, Result<LegalHoldDto>>
{
    public async ValueTask<Result<LegalHoldDto>> Handle(ReleaseLegalHoldCommand command, CancellationToken ct)
    {
        if (guard.NotCentral() is { } notCentral) return notCentral.As<LegalHoldDto>();
        if (!await caller.HoldsAsync(ArchivingPermissions.LegalHold, ct)) return Result<LegalHoldDto>.Forbidden(CentralMessages.Denied);
        var hold = await retention.HoldAsync(command.Id, ct);
        if (hold is null) return Result<LegalHoldDto>.NotFound(RetentionMessages.NoSuchHold);
        if (!hold.IsActive) return LegalHoldDto.From(hold);
        if (hold.StorageHoldId is { } inStorage)
        {
            var released = await storage.ReleaseHoldAsync(inStorage, ct);
            if (!released.IsSuccess) return released.As<LegalHoldDto>();
        }
        hold.Release(caller.UserId ?? "unknown", guard.Now);
        log.Add(RetentionKinds.HoldReleased, hold.CollectionId, hold.AssetId, hold.Case);
        await store.SaveAsync(ct);
        return LegalHoldDto.From(hold);
    }
}

/// <summary>The holds (<c>archiving.legal-hold</c>, <c>archiving.central.curate</c> or <c>.manage</c>): of one file or all, the ones in force by default.</summary>
public sealed record ListLegalHoldsQuery(Guid? AssetId, bool ActiveOnly = true) : IQuery<Result<IReadOnlyList<LegalHoldDto>>>;

public sealed class ListLegalHoldsHandler(IRetentionStore retention, CentralGuard guard, ArchiveCaller caller) : IQueryHandler<ListLegalHoldsQuery, Result<IReadOnlyList<LegalHoldDto>>>
{
    public async ValueTask<Result<IReadOnlyList<LegalHoldDto>>> Handle(ListLegalHoldsQuery query, CancellationToken ct)
    {
        if (guard.NotCentral() is { } notCentral) return notCentral.As<IReadOnlyList<LegalHoldDto>>();
        if (!await caller.HoldsAnyAsync(ct, ArchivingPermissions.LegalHold, ArchivingPermissions.CentralCurate, ArchivingPermissions.CentralManage))
            return Result<IReadOnlyList<LegalHoldDto>>.Forbidden(CentralMessages.Denied);
        return Result<IReadOnlyList<LegalHoldDto>>.Success([.. (await retention.HoldsAsync(query.AssetId, query.ActiveOnly, 500, ct)).Select(LegalHoldDto.From)]);
    }
}

// ---- retention policies --------------------------------------------------------------------------------------------

/// <summary>The retention policy of every collection (keep forever when none): <c>archiving.central.manage</c> or <c>.curate</c>.</summary>
public sealed record ListRetentionPoliciesQuery : IQuery<Result<IReadOnlyList<RetentionPolicyDto>>>;

public sealed class ListRetentionPoliciesHandler(ICentralStore store, IRetentionStore retention, CentralGuard guard, ArchiveCaller caller)
    : IQueryHandler<ListRetentionPoliciesQuery, Result<IReadOnlyList<RetentionPolicyDto>>>
{
    public async ValueTask<Result<IReadOnlyList<RetentionPolicyDto>>> Handle(ListRetentionPoliciesQuery query, CancellationToken ct)
    {
        if (guard.NotCentral() is { } notCentral) return notCentral.As<IReadOnlyList<RetentionPolicyDto>>();
        if (!await caller.HoldsAnyAsync(ct, ArchivingPermissions.CentralCurate, ArchivingPermissions.CentralManage))
            return Result<IReadOnlyList<RetentionPolicyDto>>.Forbidden(CentralMessages.Denied);
        var policies = (await retention.PoliciesAsync(ct)).ToDictionary(p => p.CollectionId);
        return Result<IReadOnlyList<RetentionPolicyDto>>.Success([.. (await store.CollectionsAsync(ct))
            .Select(c => policies.TryGetValue(c.Id, out var p) ? RetentionPolicyDto.From(p) : RetentionPolicyDto.Forever(c.Id))]);
    }
}

/// <summary>Sets a collection's policy (<c>archiving.central.manage</c>): keep N years after the last publication, or forever (null years). A policy only raises purge requests; it never purges.</summary>
public sealed record SetRetentionPolicyCommand(Guid CollectionId, int? KeepYears, bool Enabled = true) : ICommand<Result<RetentionPolicyDto>>;

public sealed class SetRetentionPolicyHandler(ICentralStore store, IRetentionStore retention, CentralGuard guard, ArchiveCaller caller, ActivityLog log)
    : ICommandHandler<SetRetentionPolicyCommand, Result<RetentionPolicyDto>>
{
    public async ValueTask<Result<RetentionPolicyDto>> Handle(SetRetentionPolicyCommand command, CancellationToken ct)
    {
        if (guard.NotCentral() is { } notCentral) return notCentral.As<RetentionPolicyDto>();
        if (!await caller.HoldsAsync(ArchivingPermissions.CentralManage, ct)) return Result<RetentionPolicyDto>.Forbidden(CentralMessages.Denied);
        var collection = await store.CollectionAsync(command.CollectionId, ct);
        if (collection is null) return Result<RetentionPolicyDto>.NotFound(CentralMessages.NoSuchCollection);
        var policy = await retention.PolicyOfAsync(collection.Id, ct);
        try
        {
            if (policy is null)
            {
                policy = RetentionPolicy.Create(collection.Id, command.KeepYears, command.Enabled, caller.UserId ?? "unknown", guard.Now);
                retention.Add(policy);
            }
            else policy.Change(command.KeepYears, command.Enabled, caller.UserId ?? "unknown", guard.Now);
        }
        catch (DomainException e) { return Result<RetentionPolicyDto>.Invalid(new ValidationError(e.Message)); }
        log.Add(RetentionKinds.PolicySet, collection.Id, null, policy.KeepYears is { } y ? $"keep {y} year(s), {(policy.Enabled ? "on" : "off")}" : "keep forever");
        await store.SaveAsync(ct);
        return RetentionPolicyDto.From(policy);
    }
}

// ---- purge requests ------------------------------------------------------------------------------------------------

/// <summary>Asks to purge a file (<c>archiving.central.manage</c> and <c>archiving.purge</c>): step one of two. Nothing is deleted until the owner and another person with the right approve.</summary>
public sealed record RequestPurgeCommand(Guid AssetId, string Reason) : ICommand<Result<PurgeRequestDto>>;

public sealed class RequestPurgeHandler(ICentralStore store, IRetentionStore retention, CentralGuard guard, ArchiveCaller caller, ActivityLog log, IIntegrationEvents events)
    : ICommandHandler<RequestPurgeCommand, Result<PurgeRequestDto>>
{
    public async ValueTask<Result<PurgeRequestDto>> Handle(RequestPurgeCommand command, CancellationToken ct)
    {
        if (guard.NotCentral() is { } notCentral) return notCentral.As<PurgeRequestDto>();
        if (!await PurgeRights.CanPurgeAsync(caller, ct)) return Result<PurgeRequestDto>.Forbidden(CentralMessages.Denied);
        var asset = await store.AssetAsync(command.AssetId, ct);
        if (asset is null) return Result<PurgeRequestDto>.NotFound(CentralMessages.NoSuchAsset);
        if (asset.State is not (AssetState.Stored or AssetState.Withdrawn)) return Result<PurgeRequestDto>.Conflict(RetentionMessages.NotPurgeable);
        if ((await retention.ActiveHoldsOfAsync(asset.Id, ct)).Count > 0) return Result<PurgeRequestDto>.Conflict(RetentionMessages.Held);
        if (await retention.OpenPurgeOfAsync(asset.Id, ct) is not null) return Result<PurgeRequestDto>.Conflict(RetentionMessages.AlreadyOpen);
        PurgeRequest request;
        try
        {
            request = PurgeRequest.Request(asset.Id, asset.CollectionId, asset.SourceTenantId, asset.FileName, asset.Size, PurgeRequest.ByPerson, command.Reason ?? "",
                guard.Options.PurgeNeedsWorkflow, caller.UserId ?? "unknown", guard.Now);
        }
        catch (DomainException e) { return Result<PurgeRequestDto>.Invalid(new ValidationError(e.Message)); }
        retention.Add(request);
        log.Add(RetentionKinds.PurgeRequested, asset.CollectionId, asset.Id, request.Reason);
        events.Publish(RetentionEventTypes.PurgeRequested, new PurgeRequestedData(request.Id, asset.Id, asset.CollectionId, asset.SourceTenantId, asset.FileName,
            request.Source, request.Reason, request.NeedsWorkflow), $"asset:{asset.Id:N}");
        await store.SaveAsync(ct);
        return PurgeRequestDto.From(request);
    }
}

/// <summary>The purge requests (<c>archiving.central.curate</c> or <c>.manage</c>), open ones first.</summary>
public sealed record ListPurgesQuery(string? State = null, Guid? AssetId = null, int Page = 1, int PageSize = 50) : IQuery<Result<PurgePage>>;

public sealed class ListPurgesHandler(IRetentionStore retention, CentralGuard guard, ArchiveCaller caller, IOptions<ArchivingOptions> options) : IQueryHandler<ListPurgesQuery, Result<PurgePage>>
{
    public async ValueTask<Result<PurgePage>> Handle(ListPurgesQuery query, CancellationToken ct)
    {
        if (guard.NotCentral() is { } notCentral) return notCentral.As<PurgePage>();
        if (!await caller.HoldsAnyAsync(ct, ArchivingPermissions.CentralCurate, ArchivingPermissions.CentralManage)) return Result<PurgePage>.Forbidden(CentralMessages.Denied);
        PurgeState? state = null;
        if (!string.IsNullOrWhiteSpace(query.State))
        {
            if (!Enum.TryParse<PurgeState>(query.State, ignoreCase: true, out var parsed)) return Result<PurgePage>.Invalid(new ValidationError("State is Requested, Approved, Executed, Rejected or Cancelled."));
            state = parsed;
        }
        var page = Math.Max(1, query.Page);
        var size = Math.Clamp(query.PageSize, 1, Math.Max(1, options.Value.MaxPageSize));
        var (requests, total) = await retention.PurgesAsync(new PurgeFilter(state, null, query.AssetId, (page - 1) * size, size), ct);
        return new PurgePage([.. requests.Select(PurgeRequestDto.From)], total, page, size);
    }
}

/// <summary>The central unit approves a purge (<c>archiving.central.manage</c> and <c>archiving.purge</c>, never while acting as someone else): step two, its half. When the owner's approval is in too, the file is purged at once.</summary>
public sealed record ApprovePurgeCommand(Guid Id) : ICommand<Result<PurgeRequestDto>>;

public sealed class ApprovePurgeHandler(ICentralStore store, IRetentionStore retention, PurgeExecutor executor, CentralGuard guard, ArchiveCaller caller, ActivityLog log)
    : ICommandHandler<ApprovePurgeCommand, Result<PurgeRequestDto>>
{
    public async ValueTask<Result<PurgeRequestDto>> Handle(ApprovePurgeCommand command, CancellationToken ct)
    {
        if (guard.NotCentral() is { } notCentral) return notCentral.As<PurgeRequestDto>();
        if (!await PurgeRights.CanPurgeAsync(caller, ct)) return Result<PurgeRequestDto>.Forbidden(CentralMessages.Denied);
        var request = await retention.PurgeAsync(command.Id, ct);
        if (request is null) return Result<PurgeRequestDto>.NotFound(RetentionMessages.NoSuchPurge);
        if ((await retention.ActiveHoldsOfAsync(request.AssetId, ct)).Count > 0) return Result<PurgeRequestDto>.Conflict(RetentionMessages.Held);
        try { request.ApproveByCentral(caller.UserId ?? "unknown", guard.Now); }
        catch (DomainException e) { return Result<PurgeRequestDto>.Conflict(e.Message); }
        log.Add(RetentionKinds.PurgeApprovedByCentral, request.CollectionId, request.AssetId, request.FileName);
        await executor.ExecuteAsync(request, ct);
        await store.SaveAsync(ct);
        return PurgeRequestDto.From(request);
    }
}

/// <summary>A workflow (Elsa) approves the purge where the deployment asks for it (<c>archiving.purge</c>; <c>Archiving:PurgeNeedsWorkflow</c>).</summary>
public sealed record ApprovePurgeByWorkflowCommand(Guid Id) : ICommand<Result<PurgeRequestDto>>;

public sealed class ApprovePurgeByWorkflowHandler(ICentralStore store, IRetentionStore retention, PurgeExecutor executor, CentralGuard guard, ArchiveCaller caller, ActivityLog log)
    : ICommandHandler<ApprovePurgeByWorkflowCommand, Result<PurgeRequestDto>>
{
    public async ValueTask<Result<PurgeRequestDto>> Handle(ApprovePurgeByWorkflowCommand command, CancellationToken ct)
    {
        if (guard.NotCentral() is { } notCentral) return notCentral.As<PurgeRequestDto>();
        if (!await caller.HoldsAsync(ArchivingPermissions.Purge, ct)) return Result<PurgeRequestDto>.Forbidden(CentralMessages.Denied);
        var request = await retention.PurgeAsync(command.Id, ct);
        if (request is null) return Result<PurgeRequestDto>.NotFound(RetentionMessages.NoSuchPurge);
        if (!request.NeedsWorkflow) return Result<PurgeRequestDto>.Conflict("This request does not wait for a workflow.");
        try { request.ApproveByWorkflow(guard.Now); }
        catch (DomainException e) { return Result<PurgeRequestDto>.Conflict(e.Message); }
        log.Add(RetentionKinds.PurgeApprovedByWorkflow, request.CollectionId, request.AssetId, request.FileName);
        await executor.ExecuteAsync(request, ct);
        await store.SaveAsync(ct);
        return PurgeRequestDto.From(request);
    }
}

/// <summary>The central unit rejects a purge request, or the person who asked for it cancels it (<c>archiving.central.manage</c> and <c>archiving.purge</c>).</summary>
public sealed record RejectPurgeCommand(Guid Id, string Reason) : ICommand<Result<PurgeRequestDto>>;

public sealed class RejectPurgeHandler(ICentralStore store, IRetentionStore retention, CentralGuard guard, ArchiveCaller caller, ActivityLog log)
    : ICommandHandler<RejectPurgeCommand, Result<PurgeRequestDto>>
{
    public async ValueTask<Result<PurgeRequestDto>> Handle(RejectPurgeCommand command, CancellationToken ct)
    {
        if (guard.NotCentral() is { } notCentral) return notCentral.As<PurgeRequestDto>();
        if (!await PurgeRights.CanPurgeAsync(caller, ct)) return Result<PurgeRequestDto>.Forbidden(CentralMessages.Denied);
        var request = await retention.PurgeAsync(command.Id, ct);
        if (request is null) return Result<PurgeRequestDto>.NotFound(RetentionMessages.NoSuchPurge);
        try
        {
            if (string.Equals(request.RequestedBy, caller.UserId, StringComparison.Ordinal) && request.State == PurgeState.Requested)
                request.Cancel(caller.UserId ?? "unknown", command.Reason, guard.Now);
            else request.Reject(caller.UserId ?? "unknown", command.Reason, guard.Now);
        }
        catch (DomainException e) { return Result<PurgeRequestDto>.Conflict(e.Message); }
        log.Add(request.State == PurgeState.Cancelled ? RetentionKinds.PurgeCancelled : RetentionKinds.PurgeRejected, request.CollectionId, request.AssetId, command.Reason);
        await store.SaveAsync(ct);
        return PurgeRequestDto.From(request);
    }
}

/// <summary>Runs the retention sweep now (<c>archiving.central.manage</c>): purge requests for the files whose time is up, and the approved purges that did not finish.</summary>
public sealed record RunRetentionSweepCommand : ICommand<Result<SweepSummary>>;

public sealed class RunRetentionSweepHandler(RetentionSweep sweep, CentralGuard guard, ArchiveCaller caller) : ICommandHandler<RunRetentionSweepCommand, Result<SweepSummary>>
{
    public async ValueTask<Result<SweepSummary>> Handle(RunRetentionSweepCommand command, CancellationToken ct)
    {
        if (guard.NotCentral() is { } notCentral) return notCentral.As<SweepSummary>();
        if (!await caller.HoldsAsync(ArchivingPermissions.CentralManage, ct)) return Result<SweepSummary>.Forbidden(CentralMessages.Denied);
        return await sweep.RunAsync(ct);
    }
}

/// <summary>Ends a withdrawal the central unit made (<c>archiving.central.manage</c>): the file is served again. An owner's takedown is the owner's to end.</summary>
public sealed record ReinstateAssetCommand(Guid Id) : ICommand<Result<AssetDetail>>;

public sealed class ReinstateAssetHandler(ICentralStore store, IRetentionStore retention, WithdrawalService withdrawals, CentralGuard guard, ArchiveCaller caller)
    : ICommandHandler<ReinstateAssetCommand, Result<AssetDetail>>
{
    public async ValueTask<Result<AssetDetail>> Handle(ReinstateAssetCommand command, CancellationToken ct)
    {
        if (guard.NotCentral() is { } notCentral) return notCentral.As<AssetDetail>();
        if (!await caller.HoldsAsync(ArchivingPermissions.CentralManage, ct)) return Result<AssetDetail>.Forbidden(CentralMessages.Denied);
        var asset = await store.AssetAsync(command.Id, ct);
        if (asset is null) return Result<AssetDetail>.NotFound(CentralMessages.NoSuchAsset);
        if (asset.State != AssetState.Withdrawn) return Result<AssetDetail>.Conflict("Only a withdrawn file can be reinstated.");
        var active = await retention.ActiveWithdrawalsAsync([asset.Id], ct);
        if (active.Any(w => WithdrawalOrigins.OwnerMayEnd(w.Origin)))
            return Result<AssetDetail>.Conflict("The owner took this file down (or its rights ended): only the owner can reinstate it.");
        await withdrawals.ReinstateAsync(asset, byOwner: false, caller.UserId, ct);
        await store.SaveAsync(ct);
        return AssetDetail.From(asset, asset.State == AssetState.Stored);
    }
}

// ---- the owner's side, called by the publication (cross-tenant) -----------------------------------------------------------

/// <summary>
/// A publication tells the centre what happened to a file it deposited (<c>POST /central/notices</c>; an Active agreement with
/// <c>archive.deposit</c> is the authorization): a withdrawal (a takedown) withdraws the central copies of that file (one version, or
/// all), a reinstatement ends what the owner began, an expired licence withdraws as the rights. Never a delete.
/// </summary>
public sealed record ReceiveNoticeCommand(NoticeRequest Notice) : ICommand<Result<NoticeResult>>;

public sealed class ReceiveNoticeHandler(ICentralStore store, IRetentionStore retention, WithdrawalService withdrawals, AgreementResolver agreements, CentralGuard guard,
    ArchiveCaller caller) : ICommandHandler<ReceiveNoticeCommand, Result<NoticeResult>>
{
    public async ValueTask<Result<NoticeResult>> Handle(ReceiveNoticeCommand command, CancellationToken ct)
    {
        if (guard.NotCentral() is { } notCentral) return notCentral.As<NoticeResult>();
        if (!caller.IsCrossTenant) return Result<NoticeResult>.Forbidden("Notices come from the publications, from their own tenant.");
        var notice = command.Notice;
        if (!NoticeKinds.IsKnown(notice.Kind)) return Result<NoticeResult>.Invalid(new ValidationError("A notice is withdrawn, reinstated or rights-expired."));
        if (string.IsNullOrWhiteSpace(notice.SourceFileId)) return Result<NoticeResult>.Invalid(new ValidationError("A notice names the file."));
        if (notice.SourceVersion is < 1) return Result<NoticeResult>.Invalid(new ValidationError("A version starts at 1."));
        var agreement = await agreements.ForAsync(caller.CallerTenant, Agreement.ArchiveDeposit, ct);
        if (!agreement.IsSuccess) return agreement.As<NoticeResult>();
        var collection = await store.CollectionOfAsync(caller.CallerTenant, ct);
        if (collection is null) return new NoticeResult(0, 0);

        var assets = await retention.AssetsOfSourceFileAsync(collection.Id, notice.SourceFileId.Trim(), notice.SourceVersion, ct);
        int applied = 0, ignored = 0;
        foreach (var asset in assets)
        {
            var changed = notice.Kind == NoticeKinds.Reinstated
                ? await withdrawals.ReinstateAsync(asset, byOwner: true, caller.UserId, ct)
                : withdrawals.Withdraw(asset, notice.Kind == NoticeKinds.RightsExpired ? WithdrawalOrigins.Rights : WithdrawalOrigins.Owner,
                    string.IsNullOrWhiteSpace(notice.Reason) ? notice.Kind : notice.Reason, caller.UserId);
            if (changed) applied++;
            else ignored++;
        }
        if (applied > 0) await store.SaveAsync(ct);
        return new NoticeResult(applied, ignored);
    }
}

/// <summary>The purge requests about a publication's own files (cross-tenant: <c>archive.deposit</c>), open ones first. The publication's connector shows them to its collection managers.</summary>
public sealed record ListOwnerPurgesQuery : IQuery<Result<IReadOnlyList<PurgeRequestDto>>>;

public sealed class ListOwnerPurgesHandler(IRetentionStore retention, AgreementResolver agreements, CentralGuard guard, ArchiveCaller caller)
    : IQueryHandler<ListOwnerPurgesQuery, Result<IReadOnlyList<PurgeRequestDto>>>
{
    public async ValueTask<Result<IReadOnlyList<PurgeRequestDto>>> Handle(ListOwnerPurgesQuery query, CancellationToken ct)
    {
        if (guard.NotCentral() is { } notCentral) return notCentral.As<IReadOnlyList<PurgeRequestDto>>();
        if (!caller.IsCrossTenant) return Result<IReadOnlyList<PurgeRequestDto>>.Forbidden("Owners answer from their own publication.");
        var agreement = await agreements.ForAsync(caller.CallerTenant, Agreement.ArchiveDeposit, ct);
        if (!agreement.IsSuccess) return agreement.As<IReadOnlyList<PurgeRequestDto>>();
        var (requests, _) = await retention.PurgesAsync(new PurgeFilter(null, caller.CallerTenant, null, 0, 200), ct);
        return Result<IReadOnlyList<PurgeRequestDto>>.Success([.. requests.OrderByDescending(r => r.IsOpen).ThenByDescending(r => r.RequestedAt).Select(PurgeRequestDto.From)]);
    }
}

/// <summary>The owner approves or rejects a purge of its file (cross-tenant; the publication's connector checks <c>archiving.collection.manage</c> first).</summary>
public sealed record OwnerDecidePurgeCommand(Guid Id, bool Approve, string? Reason) : ICommand<Result<PurgeRequestDto>>;

public sealed class OwnerDecidePurgeHandler(ICentralStore store, IRetentionStore retention, PurgeExecutor executor, AgreementResolver agreements, CentralGuard guard,
    ArchiveCaller caller, ActivityLog log) : ICommandHandler<OwnerDecidePurgeCommand, Result<PurgeRequestDto>>
{
    public async ValueTask<Result<PurgeRequestDto>> Handle(OwnerDecidePurgeCommand command, CancellationToken ct)
    {
        if (guard.NotCentral() is { } notCentral) return notCentral.As<PurgeRequestDto>();
        if (!caller.IsCrossTenant) return Result<PurgeRequestDto>.Forbidden("Owners answer from their own publication.");
        var agreement = await agreements.ForAsync(caller.CallerTenant, Agreement.ArchiveDeposit, ct);
        if (!agreement.IsSuccess) return agreement.As<PurgeRequestDto>();
        var request = await retention.PurgeAsync(command.Id, ct);
        // Another publication's request is "no such request": a publication learns nothing about the others' files.
        if (request is null || !string.Equals(request.OwnerTenantId, caller.CallerTenant, StringComparison.OrdinalIgnoreCase))
            return Result<PurgeRequestDto>.NotFound(RetentionMessages.NoSuchPurge);
        var now = guard.Now;
        try
        {
            if (command.Approve)
            {
                if ((await retention.ActiveHoldsOfAsync(request.AssetId, ct)).Count > 0) return Result<PurgeRequestDto>.Conflict(RetentionMessages.Held);
                request.ApproveByOwner(caller.UserId ?? "unknown", now);
                log.Add(RetentionKinds.PurgeApprovedByOwner, request.CollectionId, request.AssetId, request.FileName, agreement.Value.Id);
                await executor.ExecuteAsync(request, ct);
            }
            else
            {
                request.Reject(caller.UserId ?? "unknown", string.IsNullOrWhiteSpace(command.Reason) ? "The owner does not agree." : command.Reason, now);
                log.Add(RetentionKinds.PurgeRejected, request.CollectionId, request.AssetId, "owner: " + request.RejectedReason, agreement.Value.Id);
            }
        }
        catch (DomainException e) { return Result<PurgeRequestDto>.Conflict(e.Message); }
        await store.SaveAsync(ct);
        return PurgeRequestDto.From(request);
    }
}
