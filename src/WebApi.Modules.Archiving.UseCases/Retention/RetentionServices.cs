using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Messaging;
using soft.square.net.WebApi.Modules.Archiving.Core.CentralAggregate;
using soft.square.net.WebApi.Modules.Archiving.Core.RetentionAggregate;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Central;

namespace soft.square.net.WebApi.Modules.Archiving.UseCases.Retention;

/// <summary>The integration events the archive raises for takedowns and retention (Elsa and the publications' modules may listen); added to the outbox of the save that makes the change.</summary>
public static class RetentionEventTypes
{
    public const string AssetWithdrawn = "archiving.asset-withdrawn.v1";
    public const string AssetReinstated = "archiving.asset-reinstated.v1";
    public const string RetentionDue = "archiving.retention-due.v1";
    public const string PurgeRequested = "archiving.purge-requested.v1";
    public const string AssetPurged = "archiving.asset-purged.v1";
}

public sealed record AssetWithdrawnData(Guid AssetId, Guid CollectionId, string SourceTenantId, string SourceFileId, int SourceVersion, string Origin, string Reason, DateTimeOffset At);

public sealed record AssetReinstatedData(Guid AssetId, Guid CollectionId, string SourceTenantId, DateTimeOffset At);

public sealed record RetentionDueData(Guid PurgeRequestId, Guid AssetId, Guid CollectionId, string SourceTenantId, string FileName, int KeepYears, DateTimeOffset DueAt);

public sealed record PurgeRequestedData(Guid PurgeRequestId, Guid AssetId, Guid CollectionId, string SourceTenantId, string FileName, string Source, string Reason, bool NeedsWorkflow);

public sealed record AssetPurgedData(Guid AssetId, Guid CollectionId, string SourceTenantId, string SourceFileId, int SourceVersion, long Size, DateTimeOffset At);

/// <summary>
/// Takes a central file out of service, or puts it back, on behalf of its owner (a takedown in the publication, an expired licence) or of
/// the central unit. A withdrawal is never a silent delete: the file is kept, the reason and the origin are recorded (<see cref="AssetWithdrawal"/>)
/// and logged, and an event goes out. The owner may end what the owner (or the rights) began; only the central unit ends its own.
/// </summary>
public sealed class WithdrawalService(IRetentionStore retention, ActivityLog log, IIntegrationEvents events, TimeProvider clock)
{
    /// <summary>Withdraws the file (once: a file already withdrawn is left as it is, and its first reason stays). True when it changed.</summary>
    public bool Withdraw(ArchiveAsset asset, string origin, string reason, string? by)
    {
        if (asset.State is AssetState.Withdrawn or AssetState.Purged) return false;
        var now = clock.GetUtcNow();
        asset.Withdraw(reason, now);
        retention.Add(AssetWithdrawal.Begin(asset.Id, asset.CollectionId, origin, reason, by, now));
        log.Add(origin == WithdrawalOrigins.Central ? RetentionKinds.Withdrawn : RetentionKinds.WithdrawnByOwner, asset.CollectionId, asset.Id, $"{origin}: {reason}");
        events.Publish(RetentionEventTypes.AssetWithdrawn, new AssetWithdrawnData(asset.Id, asset.CollectionId, asset.SourceTenantId, asset.SourceFileId,
            asset.SourceVersion, origin, reason, now), $"asset:{asset.Id:N}");
        return true;
    }

    /// <summary>
    /// Ends the withdrawal. <paramref name="byOwner"/>: only one the owner or the rights began (never the central unit's: no record of origin means it is the
    /// central unit's). False when nothing changed.
    /// </summary>
    public async Task<bool> ReinstateAsync(ArchiveAsset asset, bool byOwner, string? by, CancellationToken ct)
    {
        if (asset.State != AssetState.Withdrawn) return false;
        var active = (await retention.ActiveWithdrawalsAsync([asset.Id], ct)).ToList();
        if (byOwner && (active.Count == 0 || active.Any(w => !WithdrawalOrigins.OwnerMayEnd(w.Origin)))) return false;
        var now = clock.GetUtcNow();
        foreach (var withdrawal in active) withdrawal.End(by, now);
        asset.Reinstate(now);
        log.Add(RetentionKinds.Reinstated, asset.CollectionId, asset.Id, byOwner ? "by the owner" : "by the central unit");
        events.Publish(RetentionEventTypes.AssetReinstated, new AssetReinstatedData(asset.Id, asset.CollectionId, asset.SourceTenantId, now), $"asset:{asset.Id:N}");
        return true;
    }
}

/// <summary>
/// Carries out an approved purge: the bytes are deleted for good in the archive's Storage (which refuses while any hold keeps the file), the asset
/// becomes <c>Purged</c> (its provenance and log stay), and its bytes leave the collection's quota (D16a). A legal hold stops it whatever was
/// approved; a failure leaves the request approved, with the reason, to be tried again.
/// </summary>
public sealed class PurgeExecutor(ICentralStore store, IRetentionStore retention, IRetentionStorage storage, ActivityLog log, IIntegrationEvents events, TimeProvider clock)
{
    /// <summary>True when the file was purged.</summary>
    public async Task<bool> ExecuteAsync(PurgeRequest request, CancellationToken ct)
    {
        if (request.State != PurgeState.Approved || !request.FullyApproved) return false;
        var now = clock.GetUtcNow();
        var asset = await store.AssetAsync(request.AssetId, ct);
        if (asset is null)
        {
            request.Cancel("system", "The file no longer exists.", now);
            return false;
        }
        if (asset.State == AssetState.Purged)
        {
            request.Executed(now);
            return true;
        }
        if ((await retention.ActiveHoldsOfAsync(asset.Id, ct)) is { Count: > 0 } holds)
        {
            Fail(request, asset, "Kept by a legal hold: " + string.Join(", ", holds.Select(h => h.Case)), now);
            return false;
        }
        if (asset.StorageItemId is { } item)
        {
            var purged = await storage.PurgeAsync(item, ct);
            if (!purged.IsSuccess)
            {
                Fail(request, asset, string.Join(" ", purged.Errors.DefaultIfEmpty("Storage did not purge the file.")), now);
                return false;
            }
        }
        try { asset.MarkPurged(now); }
        catch (DomainException e)
        {
            Fail(request, asset, e.Message, now);
            return false;
        }
        (await store.CollectionAsync(asset.CollectionId, ct))?.Release(asset.Size, now);
        request.Executed(now);
        log.Add(RetentionKinds.Purged, asset.CollectionId, asset.Id, $"{asset.FileName} ({asset.Size} bytes)");
        events.Publish(RetentionEventTypes.AssetPurged, new AssetPurgedData(asset.Id, asset.CollectionId, asset.SourceTenantId, asset.SourceFileId, asset.SourceVersion,
            asset.Size, now), $"asset:{asset.Id:N}");
        return true;
    }

    private void Fail(PurgeRequest request, ArchiveAsset asset, string reason, DateTimeOffset now)
    {
        request.TryFailed(reason, now);
        log.AddSystem(RetentionKinds.PurgeFailed, asset.CollectionId, asset.Id, reason);
    }
}

/// <summary>
/// What the central archive's sweep does: for each collection with a retention policy, a file whose time is up (N years after its last publication)
/// gets a purge request (never a purge: the owner and the central unit still approve), unless it is on legal hold or already has an open request;
/// then the approved purges that did not finish are tried again. Safe to run twice.
/// </summary>
public sealed class RetentionSweep(ICentralStore store, IRetentionStore retention, PurgeExecutor purges, ActivityLog log, IIntegrationEvents events,
    IOptions<ArchivingOptions> options, TimeProvider clock)
{
    public async Task<SweepSummary> RunAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var limit = Math.Max(1, options.Value.MaxPurgesPerSweep);
        int raised = 0, purged = 0, waiting = 0;

        foreach (var policy in await retention.PoliciesAsync(ct))
        {
            if (!policy.Enabled || policy.KeepYears is not { } years || raised >= limit) continue;
            var collection = await store.CollectionAsync(policy.CollectionId, ct);
            if (collection is null) continue;
            foreach (var asset in await retention.KeepableAssetsAsync(collection.Id, now.AddYears(-years), limit - raised, ct))
            {
                if (raised >= limit) break;
                if (!policy.IsDue(asset, now)) continue;
                if (await retention.OpenPurgeOfAsync(asset.Id, ct) is not null) continue;
                if ((await retention.ActiveHoldsOfAsync(asset.Id, ct)).Count > 0) continue;
                var request = PurgeRequest.Request(asset.Id, collection.Id, asset.SourceTenantId, asset.FileName, asset.Size, PurgeRequest.ByRetention,
                    $"Retention: kept {years} year(s) after its last publication.", options.Value.PurgeNeedsWorkflow, "system", now);
                retention.Add(request);
                log.AddSystem(RetentionKinds.RetentionDue, collection.Id, asset.Id, $"{asset.FileName}: due {policy.DueAt(asset):yyyy-MM-dd}");
                events.Publish(RetentionEventTypes.RetentionDue, new RetentionDueData(request.Id, asset.Id, collection.Id, asset.SourceTenantId, asset.FileName, years,
                    policy.DueAt(asset) ?? now), $"asset:{asset.Id:N}");
                events.Publish(RetentionEventTypes.PurgeRequested, new PurgeRequestedData(request.Id, asset.Id, collection.Id, asset.SourceTenantId, asset.FileName,
                    request.Source, request.Reason, request.NeedsWorkflow), $"asset:{asset.Id:N}");
                raised++;
            }
        }

        foreach (var request in await retention.ApprovedPurgesAsync(limit, ct))
            if (await purges.ExecuteAsync(request, ct)) purged++;
            else waiting++;

        await store.SaveAsync(ct);
        return new SweepSummary(raised, purged, waiting);
    }
}
