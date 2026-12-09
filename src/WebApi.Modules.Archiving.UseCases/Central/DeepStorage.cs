using soft.square.net.WebApi.Modules.Archiving.Core.CentralAggregate;

namespace soft.square.net.WebApi.Modules.Archiving.UseCases.Central;

/// <summary>What the archive says about restores and storage costs.</summary>
public static class DeepMessages
{
    public const string BadMonth = "Give the month as yyyy-MM.";
    public const string BadGrouping = "Group the report by tenant, unit or collection.";
    public const string NoBytes = "The file has no stored copy to restore.";
}

/// <summary>A restore request as Storage reports it (the archive adds nothing but the asset it belongs to).</summary>
public sealed record DeepRestore(Guid Id, Guid ItemId, Guid? AssetId, string? FileName, int Version, string Status, string Speed, int Days, long Size, string RequestedBy,
    DateTimeOffset RequestedAt, DateTimeOffset? ReadyAt, DateTimeOffset? AvailableUntil, string? Detail, decimal? EstimatedCost, string? Currency, bool EstimateIsPlaceholder);

public sealed record StorageTierCost(string Tier, string Provider, decimal AverageGb, decimal Cost, bool Priced);

public sealed record StorageCostLine(string ScopeId, string Label, IReadOnlyList<StorageTierCost> Tiers, decimal Storage, int Restores, decimal RestoredGb, decimal Restore, decimal Total);

/// <summary>
/// Storage's monthly cost report (estimates from its price table). <see cref="PricesArePlaceholders"/> is true while any price used is the
/// module's placeholder rather than the tenant's own: then <see cref="Notice"/> says the figures are not quotes, and the page must show it.
/// </summary>
public sealed record StorageCostReport(string Month, string By, string Currency, bool PricesArePlaceholders, string Notice, int DaysCovered, int DaysInMonth, decimal Total,
    IReadOnlyList<StorageCostLine> Lines, IReadOnlyList<string> Unpriced, IReadOnlyList<string> Notes);

/// <summary>The archive's restore and cost questions to Storage (through the gateway, in the archive's tenant with its service client).</summary>
public interface IDeepStorage
{
    /// <summary>Asks Storage to restore the file's current version (<c>POST /api/storage/restores</c>); an existing request of the archive for the same bytes is returned.</summary>
    Task<Result<DeepRestore>> RequestRestoreAsync(Guid itemId, int? days, string? speed, string? reason, CancellationToken ct);

    /// <summary>The archive's restore requests, newest first (<c>GET /api/storage/restores</c>).</summary>
    Task<Result<IReadOnlyList<DeepRestore>>> RestoresAsync(bool activeOnly, CancellationToken ct);

    /// <summary>Withdraws a restore that is not ready yet (<c>DELETE /api/storage/restores/{id}</c>).</summary>
    Task<Result> CancelRestoreAsync(Guid id, CancellationToken ct);

    /// <summary>The monthly cost report (<c>GET /api/storage/admin/costs</c>).</summary>
    Task<Result<StorageCostReport>> CostReportAsync(string month, string by, CancellationToken ct);
}

/// <summary>
/// Asks for a restore of a deep-tier file (<c>POST /central/assets/{id}/restore</c>, <c>archiving.central.restore</c>, never while acting):
/// Storage makes a temporary copy readable for some days and says when; the archive only records who asked. Restores cost money, so the
/// right is its own. A file whose bytes are readable at once answers Storage's "no restore needed" as a conflict.
/// </summary>
public sealed record RestoreAssetCommand(Guid Id, int? Days, string? Speed, string? Reason) : ICommand<Result<DeepRestore>>;

public sealed class RestoreAssetHandler(ICentralStore store, CentralGuard guard, ArchiveCaller caller, IDeepStorage storage, ActivityLog log)
    : ICommandHandler<RestoreAssetCommand, Result<DeepRestore>>
{
    public async ValueTask<Result<DeepRestore>> Handle(RestoreAssetCommand command, CancellationToken ct)
    {
        if (guard.NotCentral() is { } notCentral) return notCentral.As<DeepRestore>();
        if (!await caller.HoldsAsync(ArchivingPermissions.CentralRestore, ct)) return Result<DeepRestore>.Forbidden(CentralMessages.Denied);
        var asset = await store.AssetAsync(command.Id, ct);
        if (asset is null) return Result<DeepRestore>.NotFound(CentralMessages.NoSuchAsset);
        if (asset.StorageItemId is not { } item) return Result<DeepRestore>.Conflict(DeepMessages.NoBytes);

        var restore = await storage.RequestRestoreAsync(item, command.Days, command.Speed, command.Reason, ct);
        if (!restore.IsSuccess) return restore;
        log.Add(ActivityKinds.RestoreRequested, asset.CollectionId, asset.Id, $"{asset.FileName}: {restore.Value.Speed}, {restore.Value.Days} days");
        await store.SaveAsync(ct);
        return restore.Value with { AssetId = asset.Id, FileName = asset.FileName };
    }
}

/// <summary>The archive's restore requests (<c>GET /central/restores</c>, <c>archiving.central.restore</c>), with the asset each belongs to.</summary>
public sealed record GetRestoresQuery(bool ActiveOnly) : IQuery<Result<IReadOnlyList<DeepRestore>>>;

public sealed class GetRestoresHandler(ICentralStore store, CentralGuard guard, ArchiveCaller caller, IDeepStorage storage)
    : IQueryHandler<GetRestoresQuery, Result<IReadOnlyList<DeepRestore>>>
{
    public async ValueTask<Result<IReadOnlyList<DeepRestore>>> Handle(GetRestoresQuery query, CancellationToken ct)
    {
        if (guard.NotCentral() is { } notCentral) return notCentral.As<IReadOnlyList<DeepRestore>>();
        if (!await caller.HoldsAsync(ArchivingPermissions.CentralRestore, ct)) return Result<IReadOnlyList<DeepRestore>>.Forbidden(CentralMessages.Denied);
        var restores = await storage.RestoresAsync(query.ActiveOnly, ct);
        if (!restores.IsSuccess) return restores;
        var assets = (await store.AssetsOfStorageItemsAsync([.. restores.Value.Select(r => r.ItemId).Distinct()], ct))
            .Where(a => a.StorageItemId is not null).GroupBy(a => a.StorageItemId!.Value).ToDictionary(g => g.Key, g => g.First());
        return Result<IReadOnlyList<DeepRestore>>.Success([.. restores.Value.Select(r =>
            assets.TryGetValue(r.ItemId, out var asset) ? r with { AssetId = asset.Id, FileName = asset.FileName } : r)]);
    }
}

/// <summary>Withdraws a restore that is not ready yet (<c>DELETE /central/restores/{id}</c>, <c>archiving.central.restore</c>).</summary>
public sealed record CancelRestoreCommand(Guid Id) : ICommand<Result>;

public sealed class CancelRestoreHandler(CentralGuard guard, ArchiveCaller caller, IDeepStorage storage) : ICommandHandler<CancelRestoreCommand, Result>
{
    public async ValueTask<Result> Handle(CancelRestoreCommand command, CancellationToken ct)
    {
        if (guard.NotCentral() is { } notCentral) return notCentral;
        if (!await caller.HoldsAsync(ArchivingPermissions.CentralRestore, ct)) return Result.Forbidden(CentralMessages.Denied);
        return await storage.CancelRestoreAsync(command.Id, ct);
    }
}

/// <summary>
/// The monthly storage cost of the archive (<c>GET /central/costs?month=yyyy-MM&amp;by=tenant|unit|collection</c>, <c>archiving.central.restore</c>
/// or <c>archiving.central.manage</c>): Storage's own report for the archive tenant, passed on as it is, with its notice about placeholder prices.
/// </summary>
public sealed record GetStorageCostsQuery(string? Month, string? By) : IQuery<Result<StorageCostReport>>;

public sealed class GetStorageCostsHandler(CentralGuard guard, ArchiveCaller caller, IDeepStorage storage) : IQueryHandler<GetStorageCostsQuery, Result<StorageCostReport>>
{
    public async ValueTask<Result<StorageCostReport>> Handle(GetStorageCostsQuery query, CancellationToken ct)
    {
        if (guard.NotCentral() is { } notCentral) return notCentral.As<StorageCostReport>();
        if (!await caller.HoldsAnyAsync(ct, ArchivingPermissions.CentralRestore, ArchivingPermissions.CentralManage)) return Result<StorageCostReport>.Forbidden(CentralMessages.Denied);
        var month = string.IsNullOrWhiteSpace(query.Month) ? guard.Now.ToString("yyyy-MM") : query.Month.Trim();
        if (!DateTime.TryParseExact(month, "yyyy-MM", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out _))
            return Result<StorageCostReport>.Invalid(new ValidationError(DeepMessages.BadMonth));
        var by = string.IsNullOrWhiteSpace(query.By) ? "tenant" : query.By.Trim().ToLowerInvariant();
        if (by is not ("tenant" or "unit" or "collection")) return Result<StorageCostReport>.Invalid(new ValidationError(DeepMessages.BadGrouping));
        return await storage.CostReportAsync(month, by, ct);
    }
}
