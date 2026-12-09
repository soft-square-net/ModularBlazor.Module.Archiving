namespace soft.square.net.WebApi.Modules.Archiving.Core.ConnectorAggregate;

/// <summary>How a file reaches the central archive. <see cref="Manual"/> is not a rule: it is what a person chose in the Explorer.</summary>
public static class DepositRules
{
    /// <summary>When a post goes live (or is republished): the file versions it pins, not sent before. The default.</summary>
    public const string OnPublish = "on-publish";

    /// <summary>Whenever a file is versioned in a chosen folder (and its subfolders).</summary>
    public const string Folder = "folder";

    public const string Manual = "manual";

    /// <summary>Not a rule either: the files the backfill job found in the publication's existing archive (phase A11).</summary>
    public const string Backfill = "backfill";

    public static bool IsRule(string? kind) => kind is OnPublish or Folder;
}

/// <summary>
/// One of the publication's deposit rules (the publication decides what it gives to the central archive: D6a). An
/// <see cref="DepositRules.OnPublish"/> rule is on by default; a <see cref="DepositRules.Folder"/> rule names the folder.
/// Filters narrow a rule: post kinds, licences and the largest file. A rule only decides what is <em>queued</em>; each
/// deposit then goes through the agreement like any other.
/// </summary>
public sealed class DepositRule : AggregateRoot<Guid>, ITenantOwned
{
    public const int KindLength = 20;
    public const int ListLength = 500;
    public const int PersonLength = 128;
    public const int NameLength = 300;

    private DepositRule() { } // EF Core

    /// <summary>The publication's tenant.</summary>
    public string TenantId { get; set; } = "";
    public string Kind { get; private set; } = DepositRules.OnPublish;
    public bool Enabled { get; private set; }
    /// <summary>The folder a <see cref="DepositRules.Folder"/> rule watches.</summary>
    public Guid? FolderId { get; private set; }
    /// <summary>The folder's name as the rule's author saw it (for the list; the id is what counts).</summary>
    public string? FolderName { get; private set; }
    /// <summary>Post kinds (<c>dynamicfields.post-kinds</c> keys) an on-publish rule applies to, space separated; null: every kind.</summary>
    public string? PostKinds { get; private set; }
    /// <summary>Licences (Media's) a rule applies to, space separated; null: every licence.</summary>
    public string? Licences { get; private set; }
    /// <summary>The largest file a rule sends, in bytes; null: no limit.</summary>
    public long? MaxBytes { get; private set; }
    public string? UpdatedBy { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    public IReadOnlyList<string> PostKindList => Split(PostKinds);
    public IReadOnlyList<string> LicenceList => Split(Licences);

    public static DepositRule Create(string kind, bool enabled, Guid? folderId, string? folderName, IEnumerable<string>? postKinds, IEnumerable<string>? licences,
        long? maxBytes, string? by, DateTimeOffset now)
    {
        var rule = new DepositRule { Id = Guid.CreateVersion7(now) };
        rule.Change(kind, enabled, folderId, folderName, postKinds, licences, maxBytes, by, now);
        return rule;
    }

    public void Change(string kind, bool enabled, Guid? folderId, string? folderName, IEnumerable<string>? postKinds, IEnumerable<string>? licences,
        long? maxBytes, string? by, DateTimeOffset now)
    {
        if (!DepositRules.IsRule(kind)) throw new DomainException($"'{kind}' is not a deposit rule (on-publish or folder).");
        if (kind == DepositRules.Folder && folderId is null) throw new DomainException("A folder rule needs a folder.");
        if (maxBytes is <= 0) throw new DomainException("The largest file must be more than 0 bytes (or empty: no limit).");
        Kind = kind;
        Enabled = enabled;
        FolderId = kind == DepositRules.Folder ? folderId : null;
        FolderName = kind == DepositRules.Folder ? Clip(folderName, NameLength) : null;
        PostKinds = Join(postKinds);
        Licences = Join(licences);
        MaxBytes = maxBytes;
        UpdatedBy = Clip(by, PersonLength);
        UpdatedAt = now;
    }

    /// <summary>Whether a file of this size and licence may be sent under the rule (the post kind is checked by the caller with <see cref="AppliesToPost"/>).</summary>
    public bool Allows(long size, string? licence)
    {
        if (!Enabled) return false;
        if (MaxBytes is { } max && size > max) return false;
        var licences = LicenceList;
        return licences.Count == 0 || (licence is not null && licences.Contains(licence, StringComparer.OrdinalIgnoreCase));
    }

    public bool AppliesToPost(string? postKind)
    {
        var kinds = PostKindList;
        return kinds.Count == 0 || (postKind is not null && kinds.Contains(postKind, StringComparer.OrdinalIgnoreCase));
    }

    private static IReadOnlyList<string> Split(string? value) => (value ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);

    private static string? Join(IEnumerable<string>? values)
    {
        var list = (values ?? []).Select(v => v?.Trim() ?? "").Where(v => v.Length > 0 && !v.Contains(' ')).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (list.Count == 0) return null;
        var text = string.Join(' ', list);
        if (text.Length > ListLength) throw new DomainException("Too many entries in a rule's list.");
        return text;
    }

    private static string? Clip(string? value, int length)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var text = value.Trim();
        return text.Length <= length ? text : text[..length];
    }
}
