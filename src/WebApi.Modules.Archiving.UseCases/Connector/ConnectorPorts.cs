using soft.square.net.WebApi.Modules.Archiving.Core.ConnectorAggregate;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Central;

namespace soft.square.net.WebApi.Modules.Archiving.UseCases.Connector;

/// <summary>Whose token a call to another service carries: the signed-in user's (their own rights apply) or the module's service client (a rule acting for the publication).</summary>
public enum CentralAuth { Caller, Service }

/// <summary>A file or folder of this publication's own Storage, as the connector needs it. <see cref="Ancestors"/> are the folder ids above it (for folder rules).</summary>
public sealed record OwnFile(Guid Id, string Name, string? ContentType, long Size, int CurrentVersion, Guid? ParentId, bool IsFolder, bool Clean, bool Withdrawn,
    IReadOnlyList<Guid> Ancestors);

/// <summary>An export ticket from this publication's Storage: hand <see cref="Ticket"/> to the centre; the rest is what the ticket says.</summary>
public sealed record OwnTicket(string Ticket, string Sha256, long Size, string FileName, string? ContentType, int Version);

/// <summary>What Media knows about a file, as a deposit's manifest needs it. Null parts are unknown.</summary>
public sealed record FileMeta(string? Licence, string? Holder, string? Credit, IReadOnlyList<DepositText> Texts, IReadOnlyList<NamedConcept> Keywords);

/// <summary>A file version a published post pins (Content's hold in Storage).</summary>
public sealed record PinnedFile(Guid FileId, int? Version);

/// <summary>This publication's own Storage (through the gateway, in this tenant). <see cref="CentralAuth.Caller"/> uses the signed-in user's token, <see cref="CentralAuth.Service"/> the module's service client.</summary>
public interface IOwnStorage
{
    /// <summary>A file or folder; NotFound when the caller may not see it.</summary>
    Task<Result<OwnFile>> ItemAsync(Guid id, CentralAuth auth, CancellationToken ct);

    /// <summary>Every file in a folder and its subfolders (at most <paramref name="limit"/>).</summary>
    Task<Result<IReadOnlyList<OwnFile>>> FilesInAsync(Guid folderId, int limit, CentralAuth auth, CancellationToken ct);

    /// <summary>A ticket for one file version, redeemable by <paramref name="forTenant"/> only.</summary>
    Task<Result<OwnTicket>> ExportTicketAsync(Guid fileId, int version, string forTenant, CentralAuth auth, CancellationToken ct);

    /// <summary>The file versions a published post pins (service client: <c>storage.lifecycle</c>); null when Storage cannot be read.</summary>
    Task<IReadOnlyList<PinnedFile>?> PinnedByPostAsync(int postId, CancellationToken ct);

    /// <summary>Starts importing a ticket (from the central archive) into a folder of this tenant.</summary>
    Task<Result<Guid>> StartImportAsync(string ticket, Guid folderId, string name, CentralAuth auth, CancellationToken ct);

    /// <summary>An import job's state; null when Storage does not know it or cannot be reached.</summary>
    Task<ImportState?> ImportAsync(Guid importId, CentralAuth auth, CancellationToken ct);
}

/// <summary>What Media knows about a file (best effort: without Media a deposit carries no texts).</summary>
public interface IMediaReader
{
    Task<FileMeta?> ReadAsync(Guid fileId, CentralAuth auth, CancellationToken ct);
}

/// <summary>An asset's download: a short-lived link the browser follows, straight to the bytes.</summary>
public sealed record DownloadGrant(string Url, DateTimeOffset ExpiresAt, string FileName);

/// <summary>A ticket for the central archive's file, redeemable by the publication that asked.</summary>
public sealed record CopyTicket(string Ticket, string FileName, long Size, string Sha256);

/// <summary>A collection of the central archive as a publication sees it: one per depositing publication, with how many of its files this publication may see.</summary>
public sealed record BrowseCollection(Guid Id, string Name, string SourceTenantId, int Assets);

/// <summary>
/// The central archive as a publication reaches it (through the gateway, to the archive's tenant, with the signed-in user's
/// token: the host admits it as a cross-tenant call, and the centre authorizes it from the agreement). A failure the host
/// gives (no grant, the token's tenant) is <see cref="ResultStatus.Unavailable"/> for the service client, so a deposit waits.
/// </summary>
public interface ICentralClient
{
    /// <summary>The archive tenant and the gateway are set (<c>Archiving:CentralTenant</c>, <c>Archiving:ApiBaseUrl</c>).</summary>
    bool Configured { get; }

    Task<Result<DepositResult>> DepositAsync(DepositRequest request, CentralAuth auth, CancellationToken ct);

    Task<Result<AssetPage>> SearchAsync(string? text, Guid? collection, string? licence, string? contentType, string? language, int page, int pageSize, CancellationToken ct);

    Task<Result<AssetDetail>> AssetAsync(Guid id, CancellationToken ct);

    Task<Result<IReadOnlyList<BrowseCollection>>> CollectionsAsync(CancellationToken ct);

    Task<Result<DownloadGrant>> DownloadAsync(Guid id, CancellationToken ct);

    Task<Result<CopyTicket>> TicketAsync(Guid id, CancellationToken ct);
}

public sealed record DepositFilter(SentState? State, int Skip, int Take);

/// <summary>The publication's connector data (its own tenant database) and its unit of work.</summary>
public interface IConnectorStore
{
    Task<IReadOnlyList<DepositRule>> RulesAsync(CancellationToken ct);

    Task<DepositRule?> RuleAsync(Guid id, CancellationToken ct);

    Task<SentDeposit?> SentAsync(string fileId, int version, CancellationToken ct);

    Task<SentDeposit?> SentAsync(Guid id, CancellationToken ct);

    /// <summary>The deposits of these files (any version), newest first: what the Explorer's badge reads.</summary>
    Task<IReadOnlyList<SentDeposit>> SentOfFilesAsync(IReadOnlyCollection<string> fileIds, CancellationToken ct);

    Task<(IReadOnlyList<SentDeposit> Deposits, int Total)> SentAsync(DepositFilter filter, CancellationToken ct);

    /// <summary>Deposits waiting to be sent (queued or waiting after a failed try), oldest first.</summary>
    Task<IReadOnlyList<SentDeposit>> PendingAsync(int take, CancellationToken ct);

    Task<IReadOnlyDictionary<SentState, int>> SentCountsAsync(CancellationToken ct);

    Task<IReadOnlyList<CentralCopy>> CopiesAsync(bool flaggedOnly, int take, CancellationToken ct);

    Task<CentralCopy?> CopyAsync(Guid id, CancellationToken ct);

    Task<(IReadOnlyList<ConnectorLog> Entries, int Total)> LogAsync(int skip, int take, CancellationToken ct);

    Task<BackfillJob?> BackfillAsync(Guid id, CancellationToken ct);

    /// <summary>The running or paused backfill (at most one), if any.</summary>
    Task<BackfillJob?> ActiveBackfillAsync(CancellationToken ct);

    /// <summary>The backfills, newest first.</summary>
    Task<IReadOnlyList<BackfillJob>> BackfillsAsync(int take, CancellationToken ct);

    void Add<T>(T entity) where T : class;

    void Remove<T>(T entity) where T : class;

    Task SaveAsync(CancellationToken ct);

    /// <summary>Saves; false (every staged change dropped) when a unique key was taken meanwhile (two queues of the same file version racing).</summary>
    Task<bool> TrySaveAsync(CancellationToken ct);
}
