namespace soft.square.net.WebApi.Modules.Archiving.Core.CentralAggregate;

public enum CollectionState
{
    Active,
    /// <summary>The agreement was revoked: nothing new is deposited and nobody else reads it; the collection and its files stay.</summary>
    Frozen
}

/// <summary>
/// One depositing publication's collection in the central archive: its tenant (the owner of everything in it), the folder
/// in the archive tenant's Storage that holds the files, the visibility new items get, and a quota in bytes (from the
/// agreement's settings) with what is used. The depositing publication owns the files; the central unit is their custodian.
/// </summary>
public sealed class Collection : AggregateRoot<Guid>, ITenantOwned
{
    public const int NameLength = 200;
    public const int TenantLength = 100;

    private Collection() { } // EF Core

    /// <summary>The archive tenant (the tenant of this database).</summary>
    public string TenantId { get; set; } = "";
    /// <summary>The depositing publication's tenant: one collection per publication.</summary>
    public string SourceTenantId { get; private set; } = "";
    public string Name { get; private set; } = "";
    /// <summary>The collection's folder in the archive tenant's Storage (<c>FolderRole.Collection</c>), once made.</summary>
    public Guid? FolderId { get; private set; }
    public ArchiveVisibility DefaultVisibility { get; private set; }
    /// <summary>The most bytes the collection may keep (the agreement's <c>collectionQuotaBytes</c>); null: no limit of its own.</summary>
    public long? QuotaBytes { get; private set; }
    /// <summary>Logical bytes of every item kept or being imported (withdrawn items count: they are kept).</summary>
    public long UsedBytes { get; private set; }
    public int Assets { get; private set; }
    public CollectionState State { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    /// <summary>Changed on every write (a concurrency token): two deposits racing for the last bytes of a quota cannot both win.</summary>
    public int Revision { get; private set; }

    public static Collection Open(string sourceTenantId, string name, ArchiveVisibility visibility, long? quotaBytes, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(sourceTenantId)) throw new DomainException("A collection belongs to a publication.");
        if (quotaBytes is < 0) throw new DomainException("A quota cannot be negative.");
        return new Collection
        {
            Id = Guid.CreateVersion7(now),
            SourceTenantId = Clip(sourceTenantId, TenantLength),
            Name = Clip(string.IsNullOrWhiteSpace(name) ? sourceTenantId : name, NameLength),
            DefaultVisibility = visibility,
            QuotaBytes = quotaBytes,
            CreatedAt = now,
            UpdatedAt = now
        };
    }

    public void BindFolder(Guid folderId, DateTimeOffset now)
    {
        FolderId = folderId;
        Touch(now);
    }

    /// <summary>Takes in what the agreement says now (its default visibility and quota); a frozen collection is active again.</summary>
    public void Agree(ArchiveVisibility visibility, long? quotaBytes, DateTimeOffset now)
    {
        if (quotaBytes is < 0) throw new DomainException("A quota cannot be negative.");
        DefaultVisibility = visibility;
        QuotaBytes = quotaBytes;
        State = CollectionState.Active;
        Touch(now);
    }

    public void Rename(string name, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new DomainException("A collection needs a name.");
        Name = Clip(name, NameLength);
        Touch(now);
    }

    public void Freeze(DateTimeOffset now)
    {
        if (State == CollectionState.Frozen) return;
        State = CollectionState.Frozen;
        Touch(now);
    }

    /// <summary>Room for <paramref name="bytes"/> more?</summary>
    public bool Fits(long bytes) => QuotaBytes is not { } quota || UsedBytes + bytes <= quota;

    /// <summary>What is left of the quota (null: no quota).</summary>
    public long? Remaining => QuotaBytes is { } quota ? Math.Max(0, quota - UsedBytes) : null;

    /// <summary>Counts a deposit's bytes against the quota; false (nothing counted) when it does not fit.</summary>
    public bool Reserve(long bytes, DateTimeOffset now)
    {
        if (bytes < 0) throw new DomainException("A size cannot be negative.");
        if (State == CollectionState.Frozen) throw new DomainException("This collection is frozen: its agreement was revoked.");
        if (!Fits(bytes)) return false;
        UsedBytes += bytes;
        Assets++;
        Touch(now);
        return true;
    }

    /// <summary>Gives back a deposit that failed.</summary>
    public void Release(long bytes, DateTimeOffset now)
    {
        UsedBytes = Math.Max(0, UsedBytes - bytes);
        Assets = Math.Max(0, Assets - 1);
        Touch(now);
    }

    /// <summary>
    /// Takes the use as Storage's quota tree counts it (plus what is still importing): the tree owns the figure, this only follows it.
    /// Changes nothing (not even the revision) when it already agrees.
    /// </summary>
    public void AlignUsed(long usedBytes, DateTimeOffset now)
    {
        usedBytes = Math.Max(0, usedBytes);
        if (usedBytes == UsedBytes) return;
        UsedBytes = usedBytes;
        Touch(now);
    }

    private void Touch(DateTimeOffset now)
    {
        UpdatedAt = now;
        Revision++;
    }

    private static string Clip(string value, int length)
    {
        var text = value.Trim();
        return text.Length <= length ? text : text[..length];
    }
}
