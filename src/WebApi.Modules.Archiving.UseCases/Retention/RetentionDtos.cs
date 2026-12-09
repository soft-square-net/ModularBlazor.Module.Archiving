using soft.square.net.WebApi.Modules.Archiving.Core.RetentionAggregate;

namespace soft.square.net.WebApi.Modules.Archiving.UseCases.Retention;

public sealed record LegalHoldDto(Guid Id, Guid AssetId, Guid CollectionId, string Case, string Reason, bool InStorage, string PlacedBy, DateTimeOffset PlacedAt,
    bool Active, DateTimeOffset? ReleasedAt, string? ReleasedBy)
{
    public static LegalHoldDto From(LegalHold h) => new(h.Id, h.AssetId, h.CollectionId, h.Case, h.Reason, h.StorageHoldId is not null, h.PlacedBy, h.PlacedAt,
        h.IsActive, h.ReleasedAt, h.ReleasedBy);
}

public sealed record RetentionPolicyDto(Guid CollectionId, int? KeepYears, bool Enabled, string SetBy, DateTimeOffset? SetAt)
{
    public static RetentionPolicyDto From(RetentionPolicy p) => new(p.CollectionId, p.KeepYears, p.Enabled, p.SetBy, p.SetAt);

    public static RetentionPolicyDto Forever(Guid collectionId) => new(collectionId, null, false, "", null);
}

/// <summary>A purge request with what it still needs: the owner's, the central unit's and, where asked for, a workflow's approval.</summary>
public sealed record PurgeRequestDto(Guid Id, Guid AssetId, Guid CollectionId, string OwnerTenantId, string FileName, long Size, string Source, string Reason,
    string State, bool NeedsWorkflow, bool OwnerApproved, bool CentralApproved, bool WorkflowApproved, string RequestedBy, DateTimeOffset RequestedAt,
    string? OwnerApprovedBy, string? CentralApprovedBy, string? RejectedBy, string? RejectedReason, DateTimeOffset? ExecutedAt, string? Failure)
{
    public static PurgeRequestDto From(PurgeRequest r) => new(r.Id, r.AssetId, r.CollectionId, r.OwnerTenantId, r.FileName, r.Size, r.Source, r.Reason,
        r.State.ToString(), r.NeedsWorkflow, r.OwnerApproved, r.CentralApproved, r.WorkflowApproved, r.RequestedBy, r.RequestedAt, r.OwnerApprovedBy,
        r.CentralApprovedBy, r.RejectedBy, r.RejectedReason, r.ExecutedAt, r.Failure);
}

public sealed record PurgePage(IReadOnlyList<PurgeRequestDto> Requests, int Total, int Page, int PageSize);

public sealed record NoticeDto(Guid Id, string Kind, string SourceFileId, int? SourceVersion, string Reason, string State, int Attempts, string? LastError,
    DateTimeOffset CreatedAt, DateTimeOffset? SentAt, int Applied)
{
    public static NoticeDto From(OwnerNotice n) => new(n.Id, n.Kind, n.SourceFileId, n.SourceVersion, n.Reason, n.State.ToString(), n.Attempts, n.LastError,
        n.CreatedAt, n.SentAt, n.Applied);

    /// <summary>The code of <see cref="LastError"/> when the module knows it (<see cref="MessageCodes"/>): the screens translate it.</summary>
    public string? LastErrorCode => MessageCodes.Of(LastError)?.Code;

    /// <summary>What goes into the translated text.</summary>
    public IReadOnlyList<string>? LastErrorArgs => MessageCodes.Of(LastError)?.Args;
}

public sealed record NoticePage(IReadOnlyList<NoticeDto> Notices, int Total, int Page, int PageSize);

/// <summary>What one retention sweep did: purge requests raised by policies, purges carried out, purges that could not finish.</summary>
public sealed record SweepSummary(int Raised, int Purged, int Waiting);
