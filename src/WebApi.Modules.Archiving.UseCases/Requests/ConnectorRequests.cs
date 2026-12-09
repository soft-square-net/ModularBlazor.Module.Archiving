using soft.square.net.WebApi.Contracts.Messaging;
using soft.square.net.WebApi.Contracts.WorkItems;
using soft.square.net.WebApi.Modules.Archiving.Core.RequestAggregate;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Connector;

namespace soft.square.net.WebApi.Modules.Archiving.UseCases.Requests;

/// <summary>The central archive's requests, as a publication reaches them (through the gateway, with the signed-in user's token: the centre authorizes from the agreement).</summary>
public interface IRequestsClient
{
    Task<Result<AccessRequestDto>> CreateAsync(Guid assetId, RequestAccessBody body, CancellationToken ct);

    Task<Result<AccessRequestPage>> ListAsync(string view, int page, int pageSize, CancellationToken ct);

    Task<Result<AccessRequestDto>> OwnerDecideAsync(Guid id, OwnerDecisionBody body, CancellationToken ct);

    Task<Result<AccessRequestDto>> CancelAsync(Guid id, CancellationToken ct);

    Task<Result<AccessRequestDto>> RevokeAsync(Guid id, RevokeBody body, CancellationToken ct);
}

/// <summary>This publication's notices about its requests (its own tenant database).</summary>
public interface IRequestNotices
{
    Task<IReadOnlyList<RequestNotice>> ForAsync(IReadOnlyCollection<Guid> requestIds, CancellationToken ct);

    void Add(RequestNotice notice);

    Task SaveAsync(CancellationToken ct);
}

/// <summary>The My work items about this publication's requests (<c>archiving:access-decided</c>): one per request, for the person who asked.</summary>
public sealed class RequestNoticeItems(IRequestNotices notices, IIntegrationEvents events, TimeProvider clock)
{
    public const string Module = "archiving";
    public const string DecidedType = "access-decided";
    public const string OpenState = "Open";
    public const string DoneState = "Done";

    /// <summary>
    /// Tells the people who asked what the centre decided: a new item for each request now approved, denied or revoked that they were not told
    /// about, a fresh one when a grant was revoked, and an item closed when its grant has run out. Stages changes only; the caller saves.
    /// </summary>
    public async Task SyncAsync(IReadOnlyList<AccessRequestDto> mine, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var decided = mine.Where(r => r.State is "Approved" or "Denied" or "Revoked").ToList();
        if (decided.Count == 0) return;
        var known = (await notices.ForAsync([.. decided.Select(r => r.Id)], ct)).ToDictionary(n => n.Id);
        foreach (var request in decided)
        {
            if (!known.TryGetValue(request.Id, out var notice))
            {
                if (request.State == "Approved" && !request.Active) continue; // an old grant that ran out before anyone looked: nothing to tell
                notice = RequestNotice.Raise(request.Id, request.RequesterUserId, request.FileName, request.State, request.ValidTo, now);
                notices.Add(notice);
                events.PublishWorkItemAssigned(Snapshot(notice), null);
            }
            else if (request.State == "Revoked" && notice.State != "Revoked" && notice.Update(request.State, request.ValidTo, now))
                events.PublishWorkItemAssigned(Snapshot(notice), null);
            else if (notice.Open && request.State == "Approved" && !request.Active && notice.Close(now))
                events.PublishWorkItemStateChanged(Snapshot(notice), OpenState);
        }
    }

    public static WorkItemSnapshot Snapshot(RequestNotice notice)
    {
        var (en, ar) = notice.State switch
        {
            "Approved" => ($"Access granted: {notice.FileName}", $"تمت الموافقة على الوصول: {notice.FileName}"),
            "Revoked" => ($"Access ended: {notice.FileName}", $"انتهى الوصول: {notice.FileName}"),
            _ => ($"Access refused: {notice.FileName}", $"رُفض الوصول: {notice.FileName}")
        };
        return new WorkItemSnapshot(new WorkItemRef(Module, DecidedType, notice.WorkItemId), en, notice.Open ? OpenState : DoneState,
            WorkItemAssignee.User(notice.UserId), notice.ValidTo, null)
        {
            Sequence = notice.Sequence,
            Titles = new Dictionary<string, string> { ["en"] = en, ["ar"] = ar }
        };
    }
}

/// <summary>Ask the central archive for a file's original (<c>archiving.request</c>). The centre decides whether the file may be asked for; a second ask while one waits returns it.</summary>
public sealed record RequestAccessCommand(Guid AssetId, RequestAccessBody Body) : ICommand<Result<AccessRequestDto>>;

public sealed class RequestAccessHandler(IRequestsClient client, ConnectorGuard guard, ConnectorCaller caller) : ICommandHandler<RequestAccessCommand, Result<AccessRequestDto>>
{
    public async ValueTask<Result<AccessRequestDto>> Handle(RequestAccessCommand command, CancellationToken ct)
    {
        if (guard.Unusable() is { } unusable) return unusable.As<AccessRequestDto>();
        if (!await caller.HoldsAsync(ArchivingPermissions.Request, ct)) return Result<AccessRequestDto>.Forbidden(ConnectorMessages.Denied);
        return await client.CreateAsync(command.AssetId, command.Body, ct);
    }
}

/// <summary>
/// What this publication asked for (<c>archiving.request</c>, <c>.browse</c> or <c>.download</c>), the newest first. Reading it also tells the
/// people who asked what was decided (My work), the first time it is seen.
/// </summary>
public sealed record MyRequestsQuery(int Page = 1, int PageSize = 50) : IQuery<Result<AccessRequestPage>>;

public sealed class MyRequestsHandler(IRequestsClient client, RequestNoticeItems items, IRequestNotices notices, ConnectorGuard guard, ConnectorCaller caller)
    : IQueryHandler<MyRequestsQuery, Result<AccessRequestPage>>
{
    public async ValueTask<Result<AccessRequestPage>> Handle(MyRequestsQuery query, CancellationToken ct)
    {
        if (guard.Unusable() is { } unusable) return unusable.As<AccessRequestPage>();
        if (!await caller.HoldsAnyAsync(ct, ArchivingPermissions.Request, ArchivingPermissions.Browse, ArchivingPermissions.Download))
            return Result<AccessRequestPage>.Forbidden(ConnectorMessages.Denied);
        var page = await client.ListAsync(RequestViews.Mine, query.Page, query.PageSize, ct);
        if (!page.IsSuccess) return page;
        await items.SyncAsync(page.Value.Requests, ct);
        await notices.SaveAsync(ct);
        return page;
    }
}

/// <summary>The requests for this publication's own files (<c>archiving.collection.manage</c>): the owner's inbox.</summary>
public sealed record IncomingRequestsQuery(int Page = 1, int PageSize = 50) : IQuery<Result<AccessRequestPage>>;

public sealed class IncomingRequestsHandler(IRequestsClient client, ConnectorGuard guard, ConnectorCaller caller) : IQueryHandler<IncomingRequestsQuery, Result<AccessRequestPage>>
{
    public async ValueTask<Result<AccessRequestPage>> Handle(IncomingRequestsQuery query, CancellationToken ct)
    {
        if (guard.Unusable() is { } unusable) return unusable.As<AccessRequestPage>();
        if (!await caller.HoldsAsync(ArchivingPermissions.CollectionManage, ct)) return Result<AccessRequestPage>.Forbidden(ConnectorMessages.Denied);
        return await client.ListAsync(RequestViews.Incoming, query.Page, query.PageSize, ct);
    }
}

/// <summary>The owner decides a request for one of this publication's files (<c>archiving.collection.manage</c>): the first decision. The centre checks that the file is this publication's.</summary>
public sealed record DecideIncomingCommand(Guid Id, OwnerDecisionBody Body) : ICommand<Result<AccessRequestDto>>;

public sealed class DecideIncomingHandler(IRequestsClient client, ConnectorGuard guard, ConnectorCaller caller) : ICommandHandler<DecideIncomingCommand, Result<AccessRequestDto>>
{
    public async ValueTask<Result<AccessRequestDto>> Handle(DecideIncomingCommand command, CancellationToken ct)
    {
        if (guard.Unusable() is { } unusable) return unusable.As<AccessRequestDto>();
        if (!await caller.HoldsAsync(ArchivingPermissions.CollectionManage, ct)) return Result<AccessRequestDto>.Forbidden(ConnectorMessages.Denied);
        return await client.OwnerDecideAsync(command.Id, command.Body, ct);
    }
}

/// <summary>The owner ends a running grant early (<c>archiving.collection.manage</c>).</summary>
public sealed record RevokeIncomingCommand(Guid Id, RevokeBody Body) : ICommand<Result<AccessRequestDto>>;

public sealed class RevokeIncomingHandler(IRequestsClient client, ConnectorGuard guard, ConnectorCaller caller) : ICommandHandler<RevokeIncomingCommand, Result<AccessRequestDto>>
{
    public async ValueTask<Result<AccessRequestDto>> Handle(RevokeIncomingCommand command, CancellationToken ct)
    {
        if (guard.Unusable() is { } unusable) return unusable.As<AccessRequestDto>();
        if (!await caller.HoldsAsync(ArchivingPermissions.CollectionManage, ct)) return Result<AccessRequestDto>.Forbidden(ConnectorMessages.Denied);
        return await client.RevokeAsync(command.Id, command.Body, ct);
    }
}

/// <summary>The person who asked takes a waiting request back (<c>archiving.request</c>); the centre checks that it is theirs.</summary>
public sealed record CancelMyRequestCommand(Guid Id) : ICommand<Result<AccessRequestDto>>;

public sealed class CancelMyRequestHandler(IRequestsClient client, ConnectorGuard guard, ConnectorCaller caller) : ICommandHandler<CancelMyRequestCommand, Result<AccessRequestDto>>
{
    public async ValueTask<Result<AccessRequestDto>> Handle(CancelMyRequestCommand command, CancellationToken ct)
    {
        if (guard.Unusable() is { } unusable) return unusable.As<AccessRequestDto>();
        if (!await caller.HoldsAsync(ArchivingPermissions.Request, ct)) return Result<AccessRequestDto>.Forbidden(ConnectorMessages.Denied);
        return await client.CancelAsync(command.Id, ct);
    }
}
