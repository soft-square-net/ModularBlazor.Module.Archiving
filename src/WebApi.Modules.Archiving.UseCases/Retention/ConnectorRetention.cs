using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Messaging;
using soft.square.net.WebApi.Modules.Archiving.Core.ConnectorAggregate;
using soft.square.net.WebApi.Modules.Archiving.Core.RetentionAggregate;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Connector;

namespace soft.square.net.WebApi.Modules.Archiving.UseCases.Retention;

/// <summary>The archive's copies of Storage's <c>storage.file-withdrawn.v1</c> and <c>storage.file-reinstated.v1</c> data: only what the connector reads (a null version means every version).</summary>
public sealed record StorageWithdrawalData(string TenantId, Guid ItemId, int? Version, string? Reason, DateTimeOffset At);

/// <summary>
/// The publication's side of a takedown: what Storage withdrew (or reinstated) in this publication reaches the central archive as a notice, so the
/// central copy of a file the publication took down is withdrawn too (never deleted). A notice is queued first (one row, in the publication's own
/// database) and sent at once when the centre accepts the service client; whatever the centre does not take now stays pending and is sent by the
/// sweep or by a person's "Send now": a takedown is never lost.
/// </summary>
public sealed class OwnerNotices(IConnectorStore connector, IRetentionStore retention, IRetentionCentral central, ConnectorGuard guard, ILogger<OwnerNotices> log)
{
    /// <summary>A file was withdrawn or reinstated here. Only a file this publication deposited matters to the centre.</summary>
    public async Task OnStorageAsync(string kind, StorageWithdrawalData data, CancellationToken ct)
    {
        if (!guard.Options.IsConnector || guard.CentralTenant is null) return;
        var deposited = (await connector.SentOfFilesAsync([data.ItemId.ToString("D")], ct)).Where(d => d.AssetId is not null || d.State != SentState.Refused).ToList();
        if (deposited.Count == 0 || (data.Version is { } version && deposited.All(d => d.SourceVersion != version))) return;
        var notice = OwnerNotice.Queue(kind, data.ItemId.ToString("D"), data.Version, data.Reason ?? kind, guard.Now);
        retention.Add(notice);
        await retention.SaveAsync(ct);
        if (guard.ServiceClientConfigured) await SendAsync(notice, CentralAuth.Service, ct);
    }

    /// <summary>Sends one notice (saves it). A centre that cannot take it now leaves it pending; one that refuses for good marks it failed.</summary>
    public async Task SendAsync(OwnerNotice notice, CentralAuth auth, CancellationToken ct)
    {
        if (notice.State == NoticeState.Sent) return;
        var answer = await central.NoticeAsync(new NoticeRequest(notice.Kind, notice.SourceFileId, notice.SourceVersion, notice.Reason), auth, ct);
        if (answer.IsSuccess) notice.Delivered(answer.Value.Applied, guard.Now);
        else
        {
            var reason = string.Join(" ", answer.Errors.Concat(answer.ValidationErrors.Select(v => v.ErrorMessage)).DefaultIfEmpty("The central archive did not take the notice."));
            notice.NotTaken(reason, forGood: answer.Status is ResultStatus.Forbidden or ResultStatus.Invalid);
            log.LogWarning("Archiving: the central archive did not take a {Kind} notice for file {File}: {Reason}", notice.Kind, notice.SourceFileId, reason);
        }
        await retention.SaveAsync(ct);
    }

    /// <summary>Sends what is waiting (at most <paramref name="take"/>); returns how many were delivered.</summary>
    public async Task<int> SendPendingAsync(CentralAuth auth, int take, CancellationToken ct)
    {
        if (!guard.Options.IsConnector || !central.Configured) return 0;
        var delivered = 0;
        foreach (var notice in await retention.PendingNoticesAsync(take, ct))
        {
            await SendAsync(notice, auth, ct);
            if (notice.State == NoticeState.Sent) delivered++;
            else if (notice.LastError is not null && auth == CentralAuth.Service && notice.State == NoticeState.Pending) break; // the centre is not taking the service client now
        }
        return delivered;
    }
}

/// <summary>Storage's withdrawal events, as the connector handles them (called by <c>ArchivingEventHandler</c>).</summary>
public sealed class RetentionEventHandler(OwnerNotices notices)
{
    public Task OnFileWithdrawnAsync(StorageWithdrawalData data, CancellationToken ct) => notices.OnStorageAsync(NoticeKinds.Withdrawn, data, ct);

    public Task OnFileReinstatedAsync(StorageWithdrawalData data, CancellationToken ct) => notices.OnStorageAsync(NoticeKinds.Reinstated, data, ct);
}

/// <summary>The notices this publication sent to the centre, newest first (<c>archiving.collection.manage</c>).</summary>
public sealed record ListNoticesQuery(int Page = 1, int PageSize = 50) : IQuery<Result<NoticePage>>;

public sealed class ListNoticesHandler(IRetentionStore retention, ConnectorGuard guard, ConnectorCaller caller, IOptions<ArchivingOptions> options) : IQueryHandler<ListNoticesQuery, Result<NoticePage>>
{
    public async ValueTask<Result<NoticePage>> Handle(ListNoticesQuery query, CancellationToken ct)
    {
        if (guard.NotConnector() is { } notConnector) return notConnector.As<NoticePage>();
        if (!await caller.HoldsAsync(ArchivingPermissions.CollectionManage, ct)) return Result<NoticePage>.Forbidden(ConnectorMessages.Denied);
        var page = Math.Max(1, query.Page);
        var size = Math.Clamp(query.PageSize, 1, Math.Max(1, options.Value.MaxPageSize));
        var (notices, total) = await retention.NoticesAsync((page - 1) * size, size, ct);
        return new NoticePage([.. notices.Select(NoticeDto.From)], total, page, size);
    }
}

/// <summary>Sends the notices that wait (and tries the failed ones again) with the signed-in person's own token (<c>archiving.collection.manage</c>).</summary>
public sealed record SendNoticesCommand : ICommand<Result<NoticePage>>;

public sealed class SendNoticesHandler(IRetentionStore retention, OwnerNotices notices, ConnectorGuard guard, ConnectorCaller caller)
    : ICommandHandler<SendNoticesCommand, Result<NoticePage>>
{
    public async ValueTask<Result<NoticePage>> Handle(SendNoticesCommand command, CancellationToken ct)
    {
        if (guard.Unusable() is { } unusable) return unusable.As<NoticePage>();
        if (!await caller.HoldsAsync(ArchivingPermissions.CollectionManage, ct)) return Result<NoticePage>.Forbidden(ConnectorMessages.Denied);
        var (all, _) = await retention.NoticesAsync(0, 200, ct);
        foreach (var failed in all.Where(n => n.State == NoticeState.Failed)) failed.Retry();
        await retention.SaveAsync(ct);
        await notices.SendPendingAsync(CentralAuth.Caller, 200, ct);
        var (after, total) = await retention.NoticesAsync(0, 50, ct);
        return new NoticePage([.. after.Select(NoticeDto.From)], total, 1, 50);
    }
}

/// <summary>The purge requests about this publication's files in the central archive (<c>archiving.collection.manage</c>), open ones first: the owner's half of the two-step purge.</summary>
public sealed record ListOwnPurgesQuery : IQuery<Result<IReadOnlyList<PurgeRequestDto>>>;

public sealed class ListOwnPurgesHandler(IRetentionCentral central, ConnectorGuard guard, ConnectorCaller caller) : IQueryHandler<ListOwnPurgesQuery, Result<IReadOnlyList<PurgeRequestDto>>>
{
    public async ValueTask<Result<IReadOnlyList<PurgeRequestDto>>> Handle(ListOwnPurgesQuery query, CancellationToken ct)
    {
        if (guard.Unusable() is { } unusable) return unusable.As<IReadOnlyList<PurgeRequestDto>>();
        if (!await caller.HoldsAsync(ArchivingPermissions.CollectionManage, ct)) return Result<IReadOnlyList<PurgeRequestDto>>.Forbidden(ConnectorMessages.Denied);
        return await central.OwnerPurgesAsync(ct);
    }
}

/// <summary>The owner approves or rejects the purge of a file of this publication (<c>archiving.collection.manage</c>); the centre applies it with the signed-in person's token.</summary>
public sealed record DecideOwnPurgeCommand(Guid Id, bool Approve, string? Reason) : ICommand<Result<PurgeRequestDto>>;

public sealed class DecideOwnPurgeHandler(IRetentionCentral central, ConnectorGuard guard, ConnectorCaller caller, ConnectorLogger log, IConnectorStore store)
    : ICommandHandler<DecideOwnPurgeCommand, Result<PurgeRequestDto>>
{
    public async ValueTask<Result<PurgeRequestDto>> Handle(DecideOwnPurgeCommand command, CancellationToken ct)
    {
        if (guard.Unusable() is { } unusable) return unusable.As<PurgeRequestDto>();
        if (!await caller.HoldsAsync(ArchivingPermissions.CollectionManage, ct)) return Result<PurgeRequestDto>.Forbidden(ConnectorMessages.Denied);
        var answer = await central.OwnerDecisionAsync(command.Id, command.Approve, command.Reason, ct);
        if (!answer.IsSuccess) return answer;
        log.Add(command.Approve ? RetentionKinds.PurgeApprovedByOwner : RetentionKinds.PurgeRejected, answer.Value.AssetId, $"{answer.Value.FileName}: {answer.Value.State}");
        await store.SaveAsync(ct);
        return answer;
    }
}
