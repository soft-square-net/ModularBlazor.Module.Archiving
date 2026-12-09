using soft.square.net.WebApi.Modules.Archiving.Core.CentralAggregate;

namespace soft.square.net.WebApi.Modules.Archiving.UseCases.Central;

/// <summary>What a catalogue search asks for; every part optional. The text is matched after <see cref="Core.RecordAggregate.SearchText.Normalize"/>.</summary>
/// <param name="ViewerTenant">The publication asking: only what it may see comes back (<see cref="AssetAccess"/>). Null: the central unit's staff, who see everything.</param>
public sealed record AssetFilter(string? Text, Guid? CollectionId, string? Licence, string? ContentTypePrefix, string? Language, AssetState? State,
    string? ViewerTenant, int Skip, int Take);

public sealed record ActivityFilter(string? Kind, Guid? CollectionId, Guid? AssetId, string? UserTenantId, int Skip, int Take);

public sealed record MappingFilter(string? Kind, bool? NeedsCuration, string? Text, int Skip, int Take);

/// <summary>
/// The central archive's data for the use cases (the archive tenant's database) and its unit of work.
/// </summary>
public interface ICentralStore
{
    Task<Collection?> CollectionAsync(Guid id, CancellationToken ct);

    Task<Collection?> CollectionOfAsync(string sourceTenantId, CancellationToken ct);

    Task<IReadOnlyList<Collection>> CollectionsAsync(CancellationToken ct);

    Task<ArchiveAsset?> AssetAsync(Guid id, CancellationToken ct);

    /// <summary>The assets whose bytes are these Storage items (not tracked).</summary>
    Task<IReadOnlyList<ArchiveAsset>> AssetsOfStorageItemsAsync(IReadOnlyCollection<Guid> itemIds, CancellationToken ct);

    /// <summary>The asset a deposit of this file version with this content would be: the idempotency key.</summary>
    Task<ArchiveAsset?> AssetByKeyAsync(Guid collectionId, string sourceFileId, int sourceVersion, string sha256, CancellationToken ct);

    /// <summary>A page of assets, the most recently deposited first, and how many match; trimmed for <see cref="AssetFilter.ViewerTenant"/>.</summary>
    Task<(IReadOnlyList<ArchiveAsset> Assets, int Total)> SearchAssetsAsync(AssetFilter filter, CancellationToken ct);

    /// <summary>Assets whose import is not finished, oldest first.</summary>
    Task<IReadOnlyList<ArchiveAsset>> ImportingAsync(int take, CancellationToken ct);

    Task<(IReadOnlyList<ActivityEntry> Entries, int Total)> ActivityAsync(ActivityFilter filter, CancellationToken ct);

    /// <summary>The mapping of a concept: by one of its <c>sameAs</c> URLs first, then by normalized name and language.</summary>
    Task<TermMapping?> FindMappingAsync(string kind, IReadOnlyList<string> sameAs, string nameKey, string language, CancellationToken ct);

    Task<TermMapping?> MappingAsync(Guid id, CancellationToken ct);

    Task<(IReadOnlyList<TermMapping> Mappings, int Total)> MappingsAsync(MappingFilter filter, CancellationToken ct);

    /// <summary>The collections that hold at least one asset <paramref name="viewerTenant"/> may see, each with how many (what a publication browses).</summary>
    Task<IReadOnlyList<(Collection Collection, int Visible)>> VisibleCollectionsAsync(string viewerTenant, CancellationToken ct);

    /// <summary>How many assets each collection has, by state (for the Collections page).</summary>
    Task<IReadOnlyDictionary<(Guid CollectionId, AssetState State), int>> AssetCountsAsync(CancellationToken ct);

    void Add<T>(T entity) where T : class;

    Task SaveAsync(CancellationToken ct);

    /// <summary>
    /// Saves; false (and nothing saved, every staged change dropped) when a unique key was taken meanwhile, as when two
    /// deposits of the same file race: the caller looks again.
    /// </summary>
    Task<bool> TrySaveAsync(CancellationToken ct);
}

/// <summary>
/// One link of this tenant, as the central archive reads it from Organization's replica: an agreement between a
/// publication (<see cref="FromTenant"/>) and the archive (<see cref="ToTenant"/>). It allows something only while
/// <see cref="State"/> is <c>Active</c> and lists the capability.
/// </summary>
public sealed record Agreement(Guid Id, string FromTenant, string ToTenant, string State, IReadOnlyList<string> Capabilities, string? DefaultVisibility,
    long? CollectionQuotaBytes, DateTimeOffset? RequestedAt, DateTimeOffset? DecidedAt, DateTimeOffset? RevokedAt)
{
    public const string ArchiveDeposit = "archive.deposit";
    public const string ArchiveRead = "archive.read";

    public bool IsActive => string.Equals(State, "Active", StringComparison.OrdinalIgnoreCase);

    public bool Allows(string capability) => IsActive && Capabilities.Contains(capability, StringComparer.Ordinal);
}

/// <summary>The links that name this tenant, from the Organization replica (through the gateway); the central archive never edits them.</summary>
public interface IAgreementSource
{
    /// <summary>Every link that names this tenant, in any state. Null when Organization cannot be read: callers must not guess.</summary>
    Task<IReadOnlyList<Agreement>?> ListAsync(CancellationToken ct);
}

/// <summary>Where the bytes go: the archive tenant's Storage (through the gateway, with the archive's service client).</summary>
public interface IArchiveStorage
{
    /// <summary>The collection's folder (<c>POST /api/storage/collections</c>); an existing one with this name is reused.</summary>
    Task<Result<Guid>> EnsureCollectionFolderAsync(string name, CancellationToken ct);

    /// <summary>Sets the byte limit of the collection's quota node in Storage's quota tree (<c>PUT /api/storage/collections/{id}/quota</c>); null: no limit.</summary>
    Task<Result> SetCollectionQuotaAsync(Guid folderId, long? limit, CancellationToken ct);

    /// <summary>The collection's limit and use as the quota tree counts them (<c>GET /api/storage/collections/{id}/quota</c>); null when Storage cannot say.</summary>
    Task<CollectionUsage?> CollectionUsageAsync(Guid folderId, CancellationToken ct);

    /// <summary>Starts importing the ticket's file version into the folder (<c>POST /api/storage/imports</c>).</summary>
    Task<Result<Guid>> StartImportAsync(string ticket, Guid folderId, string name, CancellationToken ct);

    /// <summary>The import's state; null when Storage does not know it (or cannot be reached).</summary>
    Task<ImportState?> ImportAsync(Guid importId, CancellationToken ct);

    /// <summary>A short-lived link to the stored file's bytes (<c>GET /api/storage/items/{id}/link</c>).</summary>
    Task<Result<Connector.DownloadGrant>> DownloadLinkAsync(Guid itemId, string fileName, CancellationToken ct);

    /// <summary>A ticket for the stored file that <paramref name="forTenant"/> alone can redeem (<c>POST /api/storage/items/{id}/export-ticket</c>).</summary>
    Task<Result<Connector.CopyTicket>> ExportTicketAsync(Guid itemId, string forTenant, CancellationToken ct);
}

/// <summary>A collection's node in Storage's quota tree: its limit (null: none) and the bytes its folder holds, counted and reserved.</summary>
public sealed record CollectionUsage(long? Limit, long Used, long Pending);

public enum ImportPhase { Pending, Running, Completed, Failed }

/// <summary>An import job as Storage reports it.</summary>
public sealed record ImportState(Guid Id, ImportPhase Phase, Guid? ItemId, long Size, string? Sha256, string? Error);
