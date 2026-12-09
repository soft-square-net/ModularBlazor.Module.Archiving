using soft.square.net.WebApi.Modules.Archiving.Core.RequestAggregate;

namespace soft.square.net.WebApi.Modules.Archiving.UseCases.Requests;

/// <summary>
/// An access request as the API shows it. <see cref="Active"/> is true while the grant runs; <see cref="Expired"/> once its time
/// is over (the request stays as the record of it). <see cref="Version"/> is what a workflow's decision is bound to.
/// </summary>
public sealed record AccessRequestDto(Guid Id, Guid AssetId, Guid CollectionId, string FileName, string OwnerTenantId, string RequesterTenantId,
    string RequesterUserId, string? ActingUserId, string Reason, int? RequestedDays, string State, string OwnerStep, string CentralStep, string? OwnerBy,
    DateTimeOffset? OwnerAt, string? OwnerNote, string? CentralBy, DateTimeOffset? CentralAt, string? CentralNote, int? GrantedDays, DateTimeOffset? ValidFrom,
    DateTimeOffset? ValidTo, bool Active, bool Expired, DateTimeOffset CreatedAt, DateTimeOffset? DecidedAt, string? EndedBy, string? EndReason, long Version)
{
    public static AccessRequestDto From(AccessRequest r, DateTimeOffset now) => new(r.Id, r.AssetId, r.CollectionId, r.FileName, r.OwnerTenantId,
        r.RequesterTenantId, r.RequesterUserId, r.ActingUserId, r.Reason, r.RequestedDays, r.State.ToString(), r.OwnerStep.ToString(), r.CentralStep.ToString(),
        r.OwnerBy, r.OwnerAt, r.OwnerNote, r.CentralBy, r.CentralAt, r.CentralNote, r.GrantedDays, r.ValidFrom, r.ValidTo, r.IsActive(now), r.IsExpired(now),
        r.CreatedAt, r.DecidedAt, r.EndedBy, r.EndReason, r.Version);
}

public sealed record AccessRequestPage(IReadOnlyList<AccessRequestDto> Requests, int Total, int Page, int PageSize);

/// <summary>What a publication sends to ask for a file's original: why, and for how many days (empty: the archive's default).</summary>
public sealed record RequestAccessBody(string Reason, int? Days = null);

/// <summary>The owner's answer: yes or no, a note, and how many days the access may run (empty: what was asked, else the default).</summary>
public sealed record OwnerDecisionBody(bool Approve, string? Note = null, int? Days = null);

/// <summary>The central unit's answer, after the owner's yes.</summary>
public sealed record CentralDecisionBody(bool Approve, string? Note = null);

/// <summary>Why a running grant is ended.</summary>
public sealed record RevokeBody(string? Reason = null);

/// <summary>The words of the views of <c>GET /central/requests</c>.</summary>
public static class RequestViews
{
    /// <summary>A publication: the requests it made.</summary>
    public const string Mine = "mine";

    /// <summary>A publication: the requests for the files it owns.</summary>
    public const string Incoming = "incoming";

    /// <summary>The central unit's staff: every request.</summary>
    public const string All = "all";

    /// <summary>The central unit's staff: the requests that wait for its decision.</summary>
    public const string Central = "central";
}
