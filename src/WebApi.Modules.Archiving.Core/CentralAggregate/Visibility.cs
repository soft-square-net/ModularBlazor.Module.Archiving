namespace soft.square.net.WebApi.Modules.Archiving.Core.CentralAggregate;

/// <summary>
/// Who may see a deposited item (its metadata and preview), from the narrowest to the widest. The owner (the depositing
/// publication) always may; the central unit can only narrow it, never widen it. Never public: the archive tenant
/// serves nothing anonymously.
/// </summary>
public enum ArchiveVisibility
{
    /// <summary>Only the depositing publication (and the central unit's staff).</summary>
    Owner = 0,
    /// <summary>The owner and the publications named on the item (each needs an Active link with <c>archive.read</c>).</summary>
    Publications = 1,
    /// <summary>Every publication with an Active link with <c>archive.read</c>.</summary>
    Organization = 2
}

/// <summary>The words of <see cref="ArchiveVisibility"/> in the API and in links (<c>owner</c>, <c>publications</c>, <c>organization</c>).</summary>
public static class VisibilityNames
{
    public const string Owner = "owner";
    public const string Publications = "publications";
    public const string Organization = "organization";

    public static string Of(ArchiveVisibility visibility) => visibility switch
    {
        ArchiveVisibility.Owner => Owner,
        ArchiveVisibility.Publications => Publications,
        _ => Organization
    };

    public static bool TryParse(string? text, out ArchiveVisibility visibility)
    {
        switch (text?.Trim().ToLowerInvariant())
        {
            case Owner: visibility = ArchiveVisibility.Owner; return true;
            case Publications: visibility = ArchiveVisibility.Publications; return true;
            case Organization: visibility = ArchiveVisibility.Organization; return true;
            default: visibility = ArchiveVisibility.Owner; return false;
        }
    }
}

/// <summary>
/// What a licence allows by default (the archive's decision D5): metadata and previews open to the organization for a
/// publication's own, Creative Commons and public-domain files (originals too); an agency's files are shown but their
/// originals need a request (the licence may not cover sister publications); anything bought, other or unknown stays with
/// its owner until the owner opens it. Media's <c>RightsLicence</c> names: Own, Agency, CcBy, CcBySa, PublicDomain, Purchased,
/// Other, Unknown.
/// </summary>
public static class LicenceDefaults
{
    public static (ArchiveVisibility Visibility, bool OriginalsOpen) For(string? licence) =>
        licence?.Trim().ToLowerInvariant() switch
        {
            "own" or "ccby" or "ccbysa" or "cc0" or "publicdomain" => (ArchiveVisibility.Organization, true),
            "agency" => (ArchiveVisibility.Organization, false),
            _ => (ArchiveVisibility.Owner, false)
        };

    /// <summary>The narrower of two visibilities.</summary>
    public static ArchiveVisibility Narrower(ArchiveVisibility a, ArchiveVisibility b) => (ArchiveVisibility)Math.Min((int)a, (int)b);
}
