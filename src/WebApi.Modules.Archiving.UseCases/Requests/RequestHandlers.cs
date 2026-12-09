using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Modules.Archiving.Core.CentralAggregate;
using soft.square.net.WebApi.Modules.Archiving.Core.RequestAggregate;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Central;

namespace soft.square.net.WebApi.Modules.Archiving.UseCases.Requests;

/// <summary>Messages the request endpoints share.</summary>
public static class RequestMessages
{
    public const string NoSuchRequest = "The central archive has no such request.";
    public const string NeedsReason = "Say why the original is needed (at least 3 characters).";
    public const string OwnFile = "This publication owns the file: it needs no request.";
    public const string AlreadyOpen = "The original is already open to this publication.";
    public const string NotYours = "Only the publication that asked, or owns the file, or the central unit's staff may see this request.";
}

/// <summary>Who may decide a request at the central step: <c>archiving.central.approve</c> or <c>archiving.central.manage</c>.</summary>
public static class RequestRights
{
    public static Task<bool> CanDecideCentrallyAsync(ArchiveCaller caller, CancellationToken ct) =>
        caller.HoldsAnyAsync(ct, ArchivingPermissions.CentralApprove, ArchivingPermissions.CentralManage);

    public static Task<bool> IsStaffAsync(ArchiveCaller caller, CancellationToken ct) =>
        caller.HoldsAnyAsync(ct, ArchivingPermissions.CentralApprove, ArchivingPermissions.CentralManage, ArchivingPermissions.CentralCurate);

    /// <summary>The request, when this caller may see it: the publication that asked, the one that owns the file, or the staff.</summary>
    public static async Task<bool> MaySeeAsync(AccessRequest request, ArchiveCaller caller, CancellationToken ct) =>
        caller.IsCrossTenant
            ? string.Equals(request.RequesterTenantId, caller.CallerTenant, StringComparison.OrdinalIgnoreCase)
              || string.Equals(request.OwnerTenantId, caller.CallerTenant, StringComparison.OrdinalIgnoreCase)
            : await IsStaffAsync(caller, ct);
}

/// <summary>
/// A publication asks for the original of a file it may see but not download (<c>POST /central/assets/{id}/requests</c>, cross-tenant,
/// <c>archive.read</c>; the connector has checked <c>archiving.request</c> for the user). Refused for a file the publication owns, one it
/// can download already, or a file it may not see (that is "no such file"). A second ask while one waits returns the one that waits.
/// </summary>
public sealed record CreateAccessRequestCommand(Guid AssetId, string Reason, int? Days) : ICommand<Result<AccessRequestDto>>;

public sealed class CreateAccessRequestHandler(ICentralStore store, IRequestStore requests, RequestFlow flow, CentralGuard guard, ArchiveCaller caller,
    AgreementResolver agreements, AccessGrants grants) : ICommandHandler<CreateAccessRequestCommand, Result<AccessRequestDto>>
{
    public async ValueTask<Result<AccessRequestDto>> Handle(CreateAccessRequestCommand command, CancellationToken ct)
    {
        if (guard.NotCentral() is { } notCentral) return notCentral.As<AccessRequestDto>();
        var viewer = await Viewer.ResolveAsync(caller, agreements, ct);
        if (!viewer.IsSuccess) return viewer.As<AccessRequestDto>();
        if (viewer.Value.Tenant is not { } tenant) return Result<AccessRequestDto>.Forbidden("Staff read files in the archive's own Explorer; requests come from the publications.");
        if (caller.UserId is not { Length: > 0 } user) return Result<AccessRequestDto>.Unauthorized();

        var reason = command.Reason?.Trim() ?? "";
        if (reason.Length < 3) return Result<AccessRequestDto>.Invalid(new ValidationError(RequestMessages.NeedsReason));
        if (command.Days is { } days && (days < 1 || days > guard.Options.MaxAccessDays))
            return Result<AccessRequestDto>.Invalid(new ValidationError($"Days must be between 1 and {guard.Options.MaxAccessDays}."));

        var asset = await store.AssetAsync(command.AssetId, ct);
        if (asset is null || !AssetAccess.CanSee(asset, tenant, hasReadLink: true)) return Result<AccessRequestDto>.NotFound(CentralMessages.NoSuchAsset);
        if (AssetAccess.Owns(asset, tenant)) return Result<AccessRequestDto>.Conflict(RequestMessages.OwnFile);
        if (asset.State != AssetState.Stored) return Result<AccessRequestDto>.Conflict("The file is not available.");
        if (AssetAccess.CanDownload(asset, tenant, hasReadLink: true, await grants.HasAsync(asset, tenant, ct)))
            return Result<AccessRequestDto>.Conflict(RequestMessages.AlreadyOpen);

        if (await requests.PendingAsync(asset.Id, tenant, ct) is { } waiting) return AccessRequestDto.From(waiting, flow.Now);
        var request = flow.Open(asset, caller.Who(viewer.Value.AgreementId), reason, command.Days);
        if (!await requests.TrySaveAsync(ct))
            return await requests.PendingAsync(asset.Id, tenant, ct) is { } raced ? AccessRequestDto.From(raced, flow.Now) : Result<AccessRequestDto>.Conflict("Try again.");
        return AccessRequestDto.From(request, flow.Now);
    }
}

/// <summary>
/// The requests, newest first. A publication reads <c>mine</c> (what it asked) or <c>incoming</c> (asked for the files it owns); the central
/// unit's staff read <c>all</c> or <c>central</c> (the owner said yes, the central decision is due).
/// </summary>
public sealed record ListAccessRequestsQuery(string? View, RequestState? State, int Page = 1, int PageSize = 50) : IQuery<Result<AccessRequestPage>>;

public sealed class ListAccessRequestsHandler(IRequestStore requests, CentralGuard guard, ArchiveCaller caller, AgreementResolver agreements, IOptions<ArchivingOptions> options)
    : IQueryHandler<ListAccessRequestsQuery, Result<AccessRequestPage>>
{
    public async ValueTask<Result<AccessRequestPage>> Handle(ListAccessRequestsQuery query, CancellationToken ct)
    {
        if (guard.NotCentral() is { } notCentral) return notCentral.As<AccessRequestPage>();
        var viewer = await Viewer.ResolveAsync(caller, agreements, ct);
        if (!viewer.IsSuccess) return viewer.As<AccessRequestPage>();

        var view = query.View?.Trim().ToLowerInvariant();
        string? requester = null, owner = null;
        var awaitingCentral = false;
        if (viewer.Value.Tenant is { } tenant)
        {
            if (view == RequestViews.Incoming) owner = tenant;
            else if (string.IsNullOrEmpty(view) || view == RequestViews.Mine) requester = tenant;
            else return Result<AccessRequestPage>.Invalid(new ValidationError("A publication reads the views 'mine' and 'incoming'."));
        }
        else
        {
            if (view == RequestViews.Central) awaitingCentral = true;
            else if (!string.IsNullOrEmpty(view) && view != RequestViews.All) return Result<AccessRequestPage>.Invalid(new ValidationError("The staff read the views 'all' and 'central'."));
        }

        var page = Math.Max(1, query.Page);
        var size = Math.Clamp(query.PageSize, 1, Math.Max(1, options.Value.MaxPageSize));
        var (found, total) = await requests.ListAsync(new RequestFilter(query.State, null, requester, owner, awaitingCentral, (page - 1) * size, size), ct);
        return new AccessRequestPage([.. found.Select(r => AccessRequestDto.From(r, guard.Now))], total, page, size);
    }
}

/// <summary>One request, for the publication that asked, the one that owns the file, or the central unit's staff.</summary>
public sealed record GetAccessRequestQuery(Guid Id) : IQuery<Result<AccessRequestDto>>;

public sealed class GetAccessRequestHandler(IRequestStore requests, CentralGuard guard, ArchiveCaller caller, AgreementResolver agreements)
    : IQueryHandler<GetAccessRequestQuery, Result<AccessRequestDto>>
{
    public async ValueTask<Result<AccessRequestDto>> Handle(GetAccessRequestQuery query, CancellationToken ct)
    {
        if (guard.NotCentral() is { } notCentral) return notCentral.As<AccessRequestDto>();
        var viewer = await Viewer.ResolveAsync(caller, agreements, ct);
        if (!viewer.IsSuccess) return viewer.As<AccessRequestDto>();
        var request = await requests.RequestAsync(query.Id, ct);
        if (request is null || !await RequestRights.MaySeeAsync(request, caller, ct)) return Result<AccessRequestDto>.NotFound(RequestMessages.NoSuchRequest);
        return AccessRequestDto.From(request, guard.Now);
    }
}

/// <summary>
/// The owner decides (<c>POST /central/requests/{id}/owner-decision</c>, cross-tenant, <c>archive.read</c>): the first of the two decisions.
/// The centre trusts the publication's statement that the user holds <c>archiving.collection.manage</c> there (its connector checked it); it
/// checks that the caller is the file's owner.
/// </summary>
public sealed record OwnerDecideCommand(Guid Id, bool Approve, string? Note, int? Days) : ICommand<Result<AccessRequestDto>>;

public sealed class OwnerDecideHandler(IRequestStore requests, RequestFlow flow, CentralGuard guard, ArchiveCaller caller, AgreementResolver agreements)
    : ICommandHandler<OwnerDecideCommand, Result<AccessRequestDto>>
{
    public async ValueTask<Result<AccessRequestDto>> Handle(OwnerDecideCommand command, CancellationToken ct)
    {
        if (guard.NotCentral() is { } notCentral) return notCentral.As<AccessRequestDto>();
        var viewer = await Viewer.ResolveAsync(caller, agreements, ct);
        if (!viewer.IsSuccess) return viewer.As<AccessRequestDto>();
        if (viewer.Value.Tenant is not { } tenant) return Result<AccessRequestDto>.Forbidden("The owner decides, from the publication that deposited the file.");
        var request = await requests.RequestAsync(command.Id, ct);
        if (request is null || !string.Equals(request.OwnerTenantId, tenant, StringComparison.OrdinalIgnoreCase)) return Result<AccessRequestDto>.NotFound(RequestMessages.NoSuchRequest);
        if (command.Days is { } days && (days < 1 || days > guard.Options.MaxAccessDays))
            return Result<AccessRequestDto>.Invalid(new ValidationError($"Days must be between 1 and {guard.Options.MaxAccessDays}."));

        var error = flow.OwnerDecide(request, command.Approve, caller.Who(viewer.Value.AgreementId), command.Note, command.Days);
        if (error is not null) return Result<AccessRequestDto>.Conflict(error);
        if (!await requests.TrySaveAsync(ct)) return Result<AccessRequestDto>.Conflict("The request changed meanwhile; look again.");
        return AccessRequestDto.From(request, guard.Now);
    }
}

/// <summary>The central unit decides, after the owner's yes (<c>archiving.central.approve</c> or <c>.manage</c>). With Elsa a workflow asks the same people; either way the first answer wins.</summary>
public sealed record CentralDecideCommand(Guid Id, bool Approve, string? Note) : ICommand<Result<AccessRequestDto>>;

public sealed class CentralDecideHandler(IRequestStore requests, RequestFlow flow, CentralGuard guard, ArchiveCaller caller)
    : ICommandHandler<CentralDecideCommand, Result<AccessRequestDto>>
{
    public async ValueTask<Result<AccessRequestDto>> Handle(CentralDecideCommand command, CancellationToken ct)
    {
        if (guard.NotCentral() is { } notCentral) return notCentral.As<AccessRequestDto>();
        if (caller.IsCrossTenant || !await RequestRights.CanDecideCentrallyAsync(caller, ct)) return Result<AccessRequestDto>.Forbidden(CentralMessages.Denied);
        var request = await requests.RequestAsync(command.Id, ct);
        if (request is null) return Result<AccessRequestDto>.NotFound(RequestMessages.NoSuchRequest);

        var error = flow.CentralDecide(request, command.Approve, caller.Who(), command.Note, byWorkflow: false);
        if (error is not null) return Result<AccessRequestDto>.Conflict(error);
        if (!await requests.TrySaveAsync(ct)) return Result<AccessRequestDto>.Conflict("The request changed meanwhile; look again.");
        return AccessRequestDto.From(request, guard.Now);
    }
}

/// <summary>The requester takes a waiting request back (<c>POST /central/requests/{id}/cancel</c>, cross-tenant): the user who asked.</summary>
public sealed record CancelAccessRequestCommand(Guid Id) : ICommand<Result<AccessRequestDto>>;

public sealed class CancelAccessRequestHandler(IRequestStore requests, RequestFlow flow, CentralGuard guard, ArchiveCaller caller, AgreementResolver agreements)
    : ICommandHandler<CancelAccessRequestCommand, Result<AccessRequestDto>>
{
    public async ValueTask<Result<AccessRequestDto>> Handle(CancelAccessRequestCommand command, CancellationToken ct)
    {
        if (guard.NotCentral() is { } notCentral) return notCentral.As<AccessRequestDto>();
        var viewer = await Viewer.ResolveAsync(caller, agreements, ct);
        if (!viewer.IsSuccess) return viewer.As<AccessRequestDto>();
        if (viewer.Value.Tenant is not { } tenant) return Result<AccessRequestDto>.Forbidden("Requests are taken back by the publication that asked.");
        var request = await requests.RequestAsync(command.Id, ct);
        if (request is null || !string.Equals(request.RequesterTenantId, tenant, StringComparison.OrdinalIgnoreCase)) return Result<AccessRequestDto>.NotFound(RequestMessages.NoSuchRequest);
        if (!string.Equals(request.RequesterUserId, caller.UserId, StringComparison.Ordinal)) return Result<AccessRequestDto>.Forbidden("Only the person who asked takes a request back.");

        var error = flow.Cancel(request, caller.Who(viewer.Value.AgreementId));
        if (error is not null) return Result<AccessRequestDto>.Conflict(error);
        if (!await requests.TrySaveAsync(ct)) return Result<AccessRequestDto>.Conflict("The request changed meanwhile; look again.");
        return AccessRequestDto.From(request, guard.Now);
    }
}

/// <summary>Ends a running grant early: the file's owner (cross-tenant) or the central unit's staff (<c>archiving.central.manage</c>). The file stays; nobody loses a copy they already made.</summary>
public sealed record RevokeAccessRequestCommand(Guid Id, string? Reason) : ICommand<Result<AccessRequestDto>>;

public sealed class RevokeAccessRequestHandler(IRequestStore requests, RequestFlow flow, CentralGuard guard, ArchiveCaller caller, AgreementResolver agreements)
    : ICommandHandler<RevokeAccessRequestCommand, Result<AccessRequestDto>>
{
    public async ValueTask<Result<AccessRequestDto>> Handle(RevokeAccessRequestCommand command, CancellationToken ct)
    {
        if (guard.NotCentral() is { } notCentral) return notCentral.As<AccessRequestDto>();
        var viewer = await Viewer.ResolveAsync(caller, agreements, ct);
        if (!viewer.IsSuccess) return viewer.As<AccessRequestDto>();
        var request = await requests.RequestAsync(command.Id, ct);
        if (request is null) return Result<AccessRequestDto>.NotFound(RequestMessages.NoSuchRequest);
        if (viewer.Value.Tenant is { } tenant)
        {
            if (!string.Equals(request.OwnerTenantId, tenant, StringComparison.OrdinalIgnoreCase)) return Result<AccessRequestDto>.NotFound(RequestMessages.NoSuchRequest);
        }
        else if (!await caller.HoldsAsync(ArchivingPermissions.CentralManage, ct)) return Result<AccessRequestDto>.Forbidden(CentralMessages.Denied);

        var error = flow.Revoke(request, caller.Who(viewer.Value.AgreementId), command.Reason);
        if (error is not null) return Result<AccessRequestDto>.Conflict(error);
        if (!await requests.TrySaveAsync(ct)) return Result<AccessRequestDto>.Conflict("The request changed meanwhile; look again.");
        return AccessRequestDto.From(request, guard.Now);
    }
}
