namespace soft.square.net.WebApi.Modules.Archiving.Core.CentralAggregate;

/// <summary>
/// Who may see and download what, the archive's visibility rules in one place (a pure function, so it is tested alone and
/// every endpoint and search applies the same one). A caller from another publication needs an Active link with
/// <c>archive.read</c> (<c>hasReadLink</c>) before anything else: without it, even the owner reads nothing (a revoked
/// agreement stops reads at once). Withdrawn items are seen by their owner only. The central unit's staff are not callers
/// of this: they see every collection's catalogue.
/// </summary>
public static class AssetAccess
{
    /// <summary>The caller may see the item's metadata and preview.</summary>
    public static bool CanSee(ArchiveAsset asset, string viewerTenant, bool hasReadLink)
    {
        if (!hasReadLink) return false;
        if (Owns(asset, viewerTenant)) return true;
        if (asset.State is AssetState.Withdrawn or AssetState.Failed or AssetState.Importing) return false;
        return asset.Visibility switch
        {
            ArchiveVisibility.Organization => true,
            ArchiveVisibility.Publications => asset.AllowedList.Contains(viewerTenant, StringComparer.OrdinalIgnoreCase),
            _ => false
        };
    }

    /// <summary>
    /// The caller may download the original now: the owner always (unless withdrawn), others when they may see it and its
    /// originals are open, or when the owner and the central unit granted an access request that still runs
    /// (<paramref name="granted"/>, see <c>AccessRequest</c>); the rest must ask. A grant never widens who may see the file.
    /// </summary>
    public static bool CanDownload(ArchiveAsset asset, string viewerTenant, bool hasReadLink, bool granted = false)
    {
        if (asset.State != AssetState.Stored || !CanSee(asset, viewerTenant, hasReadLink)) return false;
        return Owns(asset, viewerTenant) || asset.OriginalsOpen || granted;
    }

    public static bool Owns(ArchiveAsset asset, string tenant) =>
        string.Equals(asset.SourceTenantId, tenant, StringComparison.OrdinalIgnoreCase);
}
