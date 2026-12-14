using soft.square.net.WebApi.Modules.Archiving.Core.CentralAggregate;

namespace soft.square.net.WebApi.Modules.Archiving.UseCases.Central;

/// <summary>A keyword or taxonomy term as a publication names it: by name and language, and for a keyword its <c>sameAs</c> URLs.</summary>
public sealed record NamedConcept(string Name, string Language, IReadOnlyList<string>? SameAs = null);

/// <summary>One language's title and description of a file.</summary>
public sealed record DepositText(string Language, string Title, string? Description = null);

/// <summary>
/// What a publication sends to deposit one file version: the export ticket Storage of the publication made (the bytes travel
/// by it, never through this call), what the file is, and its metadata manifest. <see cref="Sha256"/> and <see cref="Size"/>
/// must equal the ticket's, or the import is refused; <see cref="Visibility"/> and <see cref="OriginalsOpen"/> default from
/// the licence and the agreement.
/// </summary>
public sealed record DepositRequest(string SourceFileId, int SourceVersion, string Sha256, long Size, string FileName, string? ContentType, string Ticket,
    string? Licence = null, string? Credit = null, string? Visibility = null, IReadOnlyList<string>? AllowedTenants = null, bool? OriginalsOpen = null,
    IReadOnlyList<DepositText>? Texts = null, IReadOnlyList<NamedConcept>? Keywords = null, IReadOnlyList<NamedConcept>? Terms = null,
    IReadOnlyList<string>? Links = null, string? Language = null, string? SourceUnitPath = null, string? SourcePressId = null,
    string? DepositRule = null, string? CollectionName = null);

/// <summary>The answer to a deposit: the asset, its state, and whether this was a repeat of an earlier deposit.</summary>
public sealed record DepositResult(Guid AssetId, Guid CollectionId, AssetState State, bool Repeated);

public sealed record AssetSummary(Guid Id, Guid CollectionId, string SourceTenantId, string SourceFileId, int SourceVersion, string FileName,
    string ContentType, long Size, AssetState State, string Visibility, string? Licence, bool OriginalsOpen, IReadOnlyDictionary<string, string> Titles,
    string? Language, DateTimeOffset DepositedAt)
{
    /// <summary>
    /// The asking publication may download the original now (<see cref="AssetAccess.CanDownload"/>): its own file, originals open
    /// to it, or an access request that still runs. Set by the catalogue for a publication; false for the centre's staff.
    /// </summary>
    public bool CanDownload { get; init; }

    public static AssetSummary From(ArchiveAsset a) => new(a.Id, a.CollectionId, a.SourceTenantId, a.SourceFileId, a.SourceVersion, a.FileName, a.ContentType,
        a.Size, a.State, VisibilityNames.Of(a.Visibility), a.Licence, a.OriginalsOpen, a.Titles(), a.Language, a.DepositedAt);
}

public sealed record AssetPage(IReadOnlyList<AssetSummary> Assets, int Total, int Page, int PageSize);

/// <summary>One asset with everything the archive keeps about it, and what the caller may do with it.</summary>
public sealed record AssetDetail(AssetSummary Summary, string Sha256, IReadOnlyDictionary<string, string> Descriptions, string? Credit,
    IReadOnlyList<string> Keywords, IReadOnlyList<string> Terms, IReadOnlyList<string> Links, IReadOnlyList<string> AllowedTenants,
    string? SourceUnitPath, string? SourcePressId, string DepositedBy, string DepositRule, Guid? StorageItemId, string? Failure,
    string? WithdrawnReason, DateTimeOffset? WithdrawnAt, bool CanDownload)
{
    public static AssetDetail From(ArchiveAsset a, bool canDownload) => new(AssetSummary.From(a), a.Sha256, a.Descriptions(), a.Credit, a.KeywordList, a.TermList,
        a.LinkList, a.AllowedList, a.SourceUnitPath, a.SourcePressId, a.DepositedBy, a.DepositRule, a.StorageItemId, a.Failure, a.WithdrawnReason,
        a.WithdrawnAt, canDownload);
}

/// <summary>A collection with its use of the quota and its files by state.</summary>
public sealed record CollectionDto(Guid Id, string SourceTenantId, string Name, Guid? FolderId, string DefaultVisibility, long? QuotaBytes, long UsedBytes,
    long? RemainingBytes, int Assets, int Stored, int Importing, int Failed, int Withdrawn, string State, DateTimeOffset CreatedAt)
{
    public static CollectionDto From(Collection c, IReadOnlyDictionary<(Guid CollectionId, AssetState State), int> counts)
    {
        int Count(AssetState s) => counts.GetValueOrDefault((c.Id, s));
        return new(c.Id, c.SourceTenantId, c.Name, c.FolderId, VisibilityNames.Of(c.DefaultVisibility), c.QuotaBytes, c.UsedBytes, c.Remaining, c.Assets,
            Count(AssetState.Stored), Count(AssetState.Importing), Count(AssetState.Failed), Count(AssetState.Withdrawn), c.State.ToString(), c.CreatedAt);
    }
}

/// <summary>An agreement (a link of this tenant) and the collection it opened, if any.</summary>
public sealed record AgreementDto(Guid Id, string FromTenant, string ToTenant, string State, IReadOnlyList<string> Capabilities, string? DefaultVisibility,
    long? CollectionQuotaBytes, DateTimeOffset? RequestedAt, DateTimeOffset? DecidedAt, DateTimeOffset? RevokedAt, bool Deposits, bool Reads, Guid? CollectionId,
    string? CollectionState)
{
    public static AgreementDto From(Agreement a, Collection? collection) => new(a.Id, a.FromTenant, a.ToTenant, a.State, a.Capabilities, a.DefaultVisibility,
        a.CollectionQuotaBytes, a.RequestedAt, a.DecidedAt, a.RevokedAt, a.Allows(Agreement.ArchiveDeposit), a.Allows(Agreement.ArchiveRead), collection?.Id,
        collection?.State.ToString());
}

public sealed record ActivityDto(Guid Id, DateTimeOffset At, string Kind, Guid? CollectionId, Guid? AssetId, string? UserId, string? UserTenantId,
    string? ActingUserId, Guid? AgreementId, string? RequestId, string? Detail)
{
    public static ActivityDto From(ActivityEntry e) => new(e.Id, e.At, e.Kind, e.CollectionId, e.AssetId, e.UserId, e.UserTenantId, e.ActingUserId, e.AgreementId,
        e.RequestId, e.Detail);
}

public sealed record ActivityPage(IReadOnlyList<ActivityDto> Entries, int Total, int Page, int PageSize);

public sealed record MappingDto(Guid Id, string Kind, string ArchiveKey, string Name, string Language, IReadOnlyList<string> SameAs, bool NeedsCuration,
    IReadOnlyList<string> SourceTenants)
{
    public static MappingDto From(TermMapping m) => new(m.Id, m.Kind, m.ArchiveKey, m.Name, m.Language, m.SameAsList, m.NeedsCuration,
        (m.SourceTenants ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries));
}

public sealed record MappingPage(IReadOnlyList<MappingDto> Mappings, int Total, int Page, int PageSize);

/// <summary>What the archive says about itself: its mode and what it holds (<c>GET /central/status</c>).</summary>
public sealed record CentralStatus(string Mode, bool IsCentral, string? TenantId, int Collections, int Assets, int Importing, bool AgreementsReadable);

/// <summary>What a sync of the agreements and the imports changed.</summary>
public sealed record SyncResult(int CollectionsChanged, int CollectionsFrozen, int ImportsStored, int ImportsFailed, int ImportsWaiting);
