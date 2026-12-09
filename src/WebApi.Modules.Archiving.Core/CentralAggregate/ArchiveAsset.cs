using soft.square.net.WebApi.Modules.Archiving.Core.RecordAggregate;

namespace soft.square.net.WebApi.Modules.Archiving.Core.CentralAggregate;

public enum AssetState
{
    /// <summary>Deposited: Storage is copying the bytes (the import job).</summary>
    Importing,
    /// <summary>The bytes are in the archive tenant's Storage, verified (size and SHA-256).</summary>
    Stored,
    /// <summary>The import failed (see <see cref="ArchiveAsset.Failure"/>); the quota it held is given back.</summary>
    Failed,
    /// <summary>Taken out of service (a takedown, an expired licence, a decision of the owner): kept, never served again.</summary>
    Withdrawn,
    /// <summary>The bytes were deleted for good after a two-step purge (A8): the provenance and the log stay.</summary>
    Purged
}

/// <summary>
/// One deposited file (one version of a source file) with its provenance: where it came from and who sent it, never
/// changed afterwards. A new version of the same source file is a new asset of the same <see cref="SourceFileId"/>. The
/// bytes live in the archive tenant's Storage (<see cref="StorageItemId"/>); descriptive texts, keywords and terms are
/// copied at deposit, then curated here. The idempotency key is (collection, source file, version, SHA-256): a repeated
/// deposit finds the asset that exists.
/// </summary>
public sealed class ArchiveAsset : AggregateRoot<Guid>, ITenantOwned
{
    public const int NameLength = 300;
    public const int KeyLength = 100;
    public const int HashLength = 64;
    public const int PathLength = 500;
    public const int ListLength = 2000;
    public const int TextLength = 4000;
    public const int ReasonLength = 500;

    private ArchiveAsset() { } // EF Core

    public string TenantId { get; set; } = "";
    public Guid CollectionId { get; private set; }
    /// <summary>The owner: the depositing publication's tenant (the collection's).</summary>
    public string SourceTenantId { get; private set; } = "";
    /// <summary>The file's id in the depositing publication's Storage.</summary>
    public string SourceFileId { get; private set; } = "";
    public int SourceVersion { get; private set; }
    public string Sha256 { get; private set; } = "";
    public string FileName { get; private set; } = "";
    public string ContentType { get; private set; } = "";
    public long Size { get; private set; }

    public ArchiveVisibility Visibility { get; private set; }
    /// <summary>For <see cref="ArchiveVisibility.Publications"/>: the tenants that may see it, space separated.</summary>
    public string? AllowedTenants { get; private set; }
    /// <summary>Media's licence name (Own, Agency, CcBy, ...), as the owner had it.</summary>
    public string? Licence { get; private set; }
    /// <summary>Other publications may download the original without asking (by the licence, or the owner's choice).</summary>
    public bool OriginalsOpen { get; private set; }

    /// <summary>Each language's title and description, one line per language: <c>language TAB title TAB description</c> (<see cref="Titles"/>).</summary>
    public string? Texts { get; private set; }
    /// <summary>Credit and rights holder, as the owner had them.</summary>
    public string? Credit { get; private set; }
    /// <summary>The archive's keyword keys (see <see cref="TermMapping"/>), space separated.</summary>
    public string? Keywords { get; private set; }
    /// <summary>The archive's term keys (see <see cref="TermMapping"/>), space separated.</summary>
    public string? Terms { get; private set; }
    /// <summary>Where it appeared in the owner's posts (public ids or site paths), space separated.</summary>
    public string? Links { get; private set; }
    public string? Language { get; private set; }

    public string? SourceUnitPath { get; private set; }
    public string? SourcePressId { get; private set; }
    public string DepositedBy { get; private set; } = "";
    public DateTimeOffset DepositedAt { get; private set; }
    /// <summary>How it was sent: <c>publish</c>, <c>rule</c> or <c>manual</c>.</summary>
    public string DepositRule { get; private set; } = "manual";

    public AssetState State { get; private set; }
    /// <summary>Storage's import job.</summary>
    public Guid? ImportId { get; private set; }
    /// <summary>The file in the archive tenant's Storage.</summary>
    public Guid? StorageItemId { get; private set; }
    public string? Failure { get; private set; }
    public string? WithdrawnReason { get; private set; }
    public DateTimeOffset? WithdrawnAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    /// <summary>The texts, keywords, terms and file name, normalized for search (<see cref="SearchText"/>).</summary>
    public string? SearchKey { get; private set; }

    /// <summary>What the depositing publication sends with a file: its metadata manifest.</summary>
    public sealed record Manifest(string FileName, string ContentType, long Size, string Sha256, string? Licence, string? Credit,
        IReadOnlyList<Text> Texts, IReadOnlyList<string> Keywords, IReadOnlyList<string> Terms, IReadOnlyList<string> Links, string? Language,
        string? SourceUnitPath, string? SourcePressId, string DepositRule);

    /// <summary>One language's title and description.</summary>
    public sealed record Text(string Language, string Title, string? Description);

    public static ArchiveAsset Deposit(Collection collection, string sourceFileId, int sourceVersion, Manifest manifest, ArchiveVisibility visibility,
        IEnumerable<string>? allowedTenants, bool originalsOpen, string depositedBy, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(sourceFileId)) throw new DomainException("A deposit names its source file.");
        if (sourceVersion <= 0) throw new DomainException("A deposit names the version of the file.");
        if (string.IsNullOrWhiteSpace(manifest.FileName)) throw new DomainException("A deposit needs the file's name.");
        if (manifest.Size < 0) throw new DomainException("A size cannot be negative.");
        if (manifest.Sha256 is not { Length: HashLength } hash || !hash.All(Uri.IsHexDigit)) throw new DomainException("A deposit needs the file's SHA-256 (64 hexadecimal digits).");

        var asset = new ArchiveAsset
        {
            Id = Guid.CreateVersion7(now),
            CollectionId = collection.Id,
            SourceTenantId = collection.SourceTenantId,
            SourceFileId = Clip(sourceFileId, KeyLength),
            SourceVersion = sourceVersion,
            Sha256 = hash.ToLowerInvariant(),
            FileName = Clip(manifest.FileName, NameLength),
            ContentType = Clip(string.IsNullOrWhiteSpace(manifest.ContentType) ? "application/octet-stream" : manifest.ContentType, KeyLength),
            Size = manifest.Size,
            Visibility = visibility,
            AllowedTenants = visibility == ArchiveVisibility.Publications ? Join(allowedTenants, ListLength) : null,
            Licence = Blank(manifest.Licence, KeyLength),
            OriginalsOpen = visibility != ArchiveVisibility.Owner && originalsOpen,
            Credit = Blank(manifest.Credit, NameLength),
            Language = Blank(manifest.Language, 20),
            SourceUnitPath = Blank(manifest.SourceUnitPath, PathLength),
            SourcePressId = Blank(manifest.SourcePressId, KeyLength),
            Links = Join(manifest.Links, ListLength),
            DepositedBy = Clip(string.IsNullOrWhiteSpace(depositedBy) ? "unknown" : depositedBy, KeyLength),
            DepositedAt = now,
            DepositRule = Clip(string.IsNullOrWhiteSpace(manifest.DepositRule) ? "manual" : manifest.DepositRule, 20),
            State = AssetState.Importing,
            UpdatedAt = now
        };
        asset.Texts = TextsOf(manifest.Texts);
        asset.Keywords = Join(manifest.Keywords, ListLength);
        asset.Terms = Join(manifest.Terms, ListLength);
        asset.Rekey();
        return asset;
    }

    /// <summary>Each language's title (<see cref="Texts"/>), by language.</summary>
    public IReadOnlyDictionary<string, string> Titles() => Column(1);

    /// <summary>Each language's description (<see cref="Texts"/>), by language.</summary>
    public IReadOnlyDictionary<string, string> Descriptions() => Column(2);

    public IReadOnlyList<string> AllowedList => Split(AllowedTenants);
    public IReadOnlyList<string> KeywordList => Split(Keywords);
    public IReadOnlyList<string> TermList => Split(Terms);
    public IReadOnlyList<string> LinkList => Split(Links);

    public void SetImport(Guid importId, DateTimeOffset now)
    {
        ImportId = importId;
        UpdatedAt = now;
    }

    /// <summary>Storage finished the copy and verified it.</summary>
    public void Stored(Guid storageItemId, DateTimeOffset now)
    {
        if (State is AssetState.Withdrawn or AssetState.Purged) return;
        StorageItemId = storageItemId;
        State = AssetState.Stored;
        Failure = null;
        UpdatedAt = now;
    }

    /// <summary>A failed deposit sent again (with a new ticket): importing once more.</summary>
    public void Retry(DateTimeOffset now)
    {
        if (State != AssetState.Failed) return;
        State = AssetState.Importing;
        Failure = null;
        ImportId = null;
        DepositedAt = now;
        UpdatedAt = now;
    }

    public void Failed(string reason, DateTimeOffset now)
    {
        if (State is AssetState.Stored or AssetState.Withdrawn or AssetState.Purged) return;
        State = AssetState.Failed;
        Failure = Clip(string.IsNullOrWhiteSpace(reason) ? "The import failed." : reason, ReasonLength);
        UpdatedAt = now;
    }

    /// <summary>Takes the item out of service: kept, never served again. Idempotent.</summary>
    public void Withdraw(string reason, DateTimeOffset now)
    {
        if (State is AssetState.Withdrawn or AssetState.Purged) return;
        State = AssetState.Withdrawn;
        WithdrawnReason = Clip(string.IsNullOrWhiteSpace(reason) ? "withdrawn" : reason, ReasonLength);
        WithdrawnAt = now;
        UpdatedAt = now;
    }

    /// <summary>Ends a withdrawal: served again (stored) or importing again when the bytes never arrived. Idempotent.</summary>
    public void Reinstate(DateTimeOffset now)
    {
        if (State != AssetState.Withdrawn) return;
        State = StorageItemId is null ? AssetState.Importing : AssetState.Stored;
        WithdrawnReason = null;
        WithdrawnAt = null;
        UpdatedAt = now;
    }

    /// <summary>The bytes were deleted for good (a two-step purge). Only a stored or withdrawn file can be; the record stays.</summary>
    public void MarkPurged(DateTimeOffset now)
    {
        if (State == AssetState.Purged) return;
        if (State is not (AssetState.Stored or AssetState.Withdrawn or AssetState.Failed)) throw new DomainException("A file still being imported cannot be purged.");
        State = AssetState.Purged;
        UpdatedAt = now;
    }

    /// <summary>
    /// Narrows who may see it (the central unit's right, and the owner's): never wider than it is. For
    /// <see cref="ArchiveVisibility.Publications"/> the tenants may only be fewer than before.
    /// </summary>
    public void Narrow(ArchiveVisibility to, IEnumerable<string>? allowedTenants, DateTimeOffset now)
    {
        if (to > Visibility) throw new DomainException("Visibility can be narrowed here, not widened: only the owner widens it.");
        if (to == ArchiveVisibility.Publications)
        {
            var allowed = Split(Join(allowedTenants, ListLength));
            if (Visibility == ArchiveVisibility.Publications && allowed.Any(t => !AllowedList.Contains(t, StringComparer.OrdinalIgnoreCase)))
                throw new DomainException("Only fewer publications can be named, not more.");
            AllowedTenants = allowed.Length == 0 ? null : string.Join(' ', allowed);
        }
        else AllowedTenants = null;
        Visibility = to;
        if (to == ArchiveVisibility.Owner) OriginalsOpen = false;
        UpdatedAt = now;
    }

    /// <summary>The owner widens (or sets) the visibility and the originals' openness.</summary>
    public void SetByOwner(ArchiveVisibility visibility, IEnumerable<string>? allowedTenants, bool originalsOpen, DateTimeOffset now)
    {
        Visibility = visibility;
        AllowedTenants = visibility == ArchiveVisibility.Publications ? Join(allowedTenants, ListLength) : null;
        OriginalsOpen = visibility != ArchiveVisibility.Owner && originalsOpen;
        UpdatedAt = now;
    }

    /// <summary>The curators' corrections of the descriptive part (never of the provenance or the bytes).</summary>
    public void Curate(IReadOnlyList<Text> texts, string? credit, IReadOnlyList<string> keywords, IReadOnlyList<string> terms, DateTimeOffset now)
    {
        Texts = TextsOf(texts);
        Credit = Blank(credit, NameLength);
        Keywords = Join(keywords, ListLength);
        Terms = Join(terms, ListLength);
        UpdatedAt = now;
        Rekey();
    }

    private IReadOnlyDictionary<string, string> Column(int index) =>
        (Texts ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Split('\t')).Where(p => p.Length > index && p[index].Length > 0)
            .GroupBy(p => p[0]).ToDictionary(g => g.Key, g => g.First()[index]);

    private static string? TextsOf(IEnumerable<Text> texts) =>
        Blank(string.Join('\n', texts.Where(t => !string.IsNullOrWhiteSpace(t.Language) && !string.IsNullOrWhiteSpace(t.Title))
            .Select(t => $"{Line(t.Language)}\t{Line(t.Title)}\t{Line(t.Description)}")), TextLength);

    private void Rekey() =>
        SearchKey = Clip(SearchText.Normalize($"{FileName} {(Texts ?? "").Replace('\t', ' ')} {Credit} {Keywords} {Terms} {Links}"), TextLength);

    private static string[] Split(string? list) => (list ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);

    private static string? Join(IEnumerable<string>? values, int length) =>
        values is null ? null : Blank(string.Join(' ', values.Select(v => v?.Trim()).Where(v => !string.IsNullOrEmpty(v) && !v.Contains(' '))
            .Distinct(StringComparer.OrdinalIgnoreCase)), length);

    private static string Line(string? text) => (text ?? "").Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' ').Trim();

    private static string? Blank(string? value, int length) => string.IsNullOrWhiteSpace(value) ? null : Clip(value, length);

    private static string Clip(string value, int length)
    {
        var text = value.Trim();
        return text.Length <= length ? text : text[..length];
    }
}
