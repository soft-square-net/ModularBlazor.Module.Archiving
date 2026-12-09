using soft.square.net.WebApi.Modules.Archiving.Core.CentralAggregate;
using soft.square.net.WebApi.Modules.Archiving.Core.RetentionAggregate;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Connector;

namespace soft.square.net.WebApi.Modules.Archiving.UseCases.Retention;

public sealed record PurgeFilter(PurgeState? State, string? OwnerTenantId, Guid? AssetId, int Skip, int Take);

/// <summary>
/// The data of takedowns, holds, retention and purges (A8), on the request's database: the archive tenant's (holds, policies, purge
/// requests, withdrawals) and, in a publication, its queue of notices to the centre. Written apart from the central and connector stores so
/// that each phase keeps its own port.
/// </summary>
public interface IRetentionStore
{
    /// <summary>The central files of this source file in the owner's collection (<paramref name="version"/> null: every version).</summary>
    Task<IReadOnlyList<ArchiveAsset>> AssetsOfSourceFileAsync(Guid collectionId, string sourceFileId, int? version, CancellationToken ct);

    /// <summary>The files of a collection that a policy may purge (stored or withdrawn), oldest deposit first.</summary>
    Task<IReadOnlyList<ArchiveAsset>> KeepableAssetsAsync(Guid collectionId, DateTimeOffset depositedBefore, int take, CancellationToken ct);

    /// <summary>The withdrawals still in force for these files.</summary>
    Task<IReadOnlyList<AssetWithdrawal>> ActiveWithdrawalsAsync(IReadOnlyCollection<Guid> assetIds, CancellationToken ct);

    Task<LegalHold?> HoldAsync(Guid id, CancellationToken ct);

    Task<IReadOnlyList<LegalHold>> HoldsAsync(Guid? assetId, bool activeOnly, int take, CancellationToken ct);

    /// <summary>The holds in force on a file (a file may have several, for several cases).</summary>
    Task<IReadOnlyList<LegalHold>> ActiveHoldsOfAsync(Guid assetId, CancellationToken ct);

    Task<RetentionPolicy?> PolicyOfAsync(Guid collectionId, CancellationToken ct);

    Task<IReadOnlyList<RetentionPolicy>> PoliciesAsync(CancellationToken ct);

    Task<PurgeRequest?> PurgeAsync(Guid id, CancellationToken ct);

    /// <summary>The request about this file that is still open (waiting for approvals, or approved and not yet done).</summary>
    Task<PurgeRequest?> OpenPurgeOfAsync(Guid assetId, CancellationToken ct);

    Task<(IReadOnlyList<PurgeRequest> Requests, int Total)> PurgesAsync(PurgeFilter filter, CancellationToken ct);

    /// <summary>Approved requests whose purge has not finished, oldest first.</summary>
    Task<IReadOnlyList<PurgeRequest>> ApprovedPurgesAsync(int take, CancellationToken ct);

    // The publication's queue of notices to the centre.
    Task<IReadOnlyList<OwnerNotice>> PendingNoticesAsync(int take, CancellationToken ct);

    Task<(IReadOnlyList<OwnerNotice> Notices, int Total)> NoticesAsync(int skip, int take, CancellationToken ct);

    Task<OwnerNotice?> NoticeAsync(Guid id, CancellationToken ct);

    void Add<T>(T entity) where T : class;

    Task SaveAsync(CancellationToken ct);
}

/// <summary>What the central archive asks of its own tenant's Storage for holds and purges (through the gateway, with the archive's service client).</summary>
public interface IRetentionStorage
{
    /// <summary>A legal hold on every version of the file (<c>POST /api/storage/items/{id}/holds</c>, owner <c>archiving</c>): Storage then refuses to delete, purge or prune it.</summary>
    Task<Result<Guid>> PlaceLegalHoldAsync(Guid itemId, string reference, string reason, CancellationToken ct);

    /// <summary>Releases the hold (<c>DELETE /api/storage/holds/{id}</c>; a legal one needs <c>storage.legal-holds</c>). A hold Storage no longer has is released.</summary>
    Task<Result> ReleaseHoldAsync(Guid holdId, CancellationToken ct);

    /// <summary>Deletes the file's bytes for good (<c>POST /api/storage/items/delete</c> with <c>permanent</c>); Storage refuses while any hold keeps it. A file Storage no longer has counts as purged.</summary>
    Task<Result> PurgeAsync(Guid itemId, CancellationToken ct);
}

/// <summary>What a publication tells the centre about a file it deposited (<c>POST /central/notices</c>).</summary>
public sealed record NoticeRequest(string Kind, string SourceFileId, int? SourceVersion, string Reason);

/// <summary>How many central files a notice changed.</summary>
public sealed record NoticeResult(int Applied, int Ignored);

/// <summary>The publication's calls to the centre for takedowns and purges (cross-tenant, through the gateway).</summary>
public interface IRetentionCentral
{
    bool Configured { get; }

    Task<Result<NoticeResult>> NoticeAsync(NoticeRequest request, CentralAuth auth, CancellationToken ct);

    /// <summary>The purge requests that name this publication's files, open ones first.</summary>
    Task<Result<IReadOnlyList<PurgeRequestDto>>> OwnerPurgesAsync(CancellationToken ct);

    Task<Result<PurgeRequestDto>> OwnerDecisionAsync(Guid id, bool approve, string? reason, CancellationToken ct);
}
