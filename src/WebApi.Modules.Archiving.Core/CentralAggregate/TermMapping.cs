using soft.square.net.WebApi.Modules.Archiving.Core.RecordAggregate;

namespace soft.square.net.WebApi.Modules.Archiving.Core.CentralAggregate;

public static class MappingKinds
{
    public const string Keyword = "keyword";
    public const string Term = "term";
}

/// <summary>
/// How a publication's keyword (concept) or taxonomy term is known in the archive. Ids differ per tenant, so a deposit
/// names its keywords and terms by name, language and (for a concept) the <c>sameAs</c> URLs (Wikidata, Wikipedia), and the
/// archive maps each to one <see cref="ArchiveKey"/>: first by a <c>sameAs</c> URL it already knows, then by normalized
/// name and language, else a new key, flagged <see cref="NeedsCuration"/> for the archivists to confirm or merge.
/// </summary>
public sealed class TermMapping : AggregateRoot<Guid>, ITenantOwned
{
    public const int KeyLength = 100;
    public const int NameLength = 300;
    public const int SameAsLength = 1000;
    public const int SourceTenantsLength = 2000;

    private TermMapping() { } // EF Core

    public string TenantId { get; set; } = "";
    public string Kind { get; private set; } = MappingKinds.Keyword;
    /// <summary>The archive's key for the concept: what assets keep.</summary>
    public string ArchiveKey { get; private set; } = "";
    /// <summary>The normalized name in <see cref="Language"/> (<see cref="SearchText.Normalize"/>): how it is found.</summary>
    public string NameKey { get; private set; } = "";
    public string Name { get; private set; } = "";
    public string Language { get; private set; } = "";
    /// <summary>The <c>sameAs</c> URLs known for it, space separated.</summary>
    public string? SameAs { get; private set; }
    /// <summary>A new key nobody confirmed yet.</summary>
    public bool NeedsCuration { get; private set; }
    /// <summary>The tenants whose concepts were mapped to it, space separated (first seen).</summary>
    public string? SourceTenants { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>A keyword or term as a publication names it.</summary>
    public sealed record Named(string Kind, string Name, string Language, IReadOnlyList<string>? SameAs = null);

    public static TermMapping Create(Named named, string sourceTenant, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(named.Name)) throw new DomainException("A keyword or term needs a name.");
        var language = string.IsNullOrWhiteSpace(named.Language) ? "und" : named.Language.Trim().ToLowerInvariant();
        var id = Guid.CreateVersion7(now);
        var kind = named.Kind == MappingKinds.Term ? MappingKinds.Term : MappingKinds.Keyword;
        var mapping = new TermMapping
        {
            Id = id,
            Kind = kind,
            ArchiveKey = (kind == MappingKinds.Term ? "t-" : "k-") + id.ToString("N"),
            NameKey = NameKeyOf(named.Name),
            Name = Clip(named.Name, NameLength),
            Language = Clip(language, 20),
            NeedsCuration = true,
            CreatedAt = now
        };
        mapping.Learn(named.SameAs, sourceTenant);
        return mapping;
    }

    /// <summary>The normalized name used to find a mapping.</summary>
    public static string NameKeyOf(string name) => Clip(SearchText.Normalize(name), NameLength);

    /// <summary>The <c>sameAs</c> URLs, each normalized (scheme and host lower case, no trailing slash, no fragment).</summary>
    public static IReadOnlyList<string> NormalizeSameAs(IEnumerable<string>? urls) =>
        [.. (urls ?? []).Select(NormalizeUrl).OfType<string>().Distinct(StringComparer.Ordinal)];

    public IReadOnlyList<string> SameAsList => (SameAs ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Takes in more <c>sameAs</c> URLs and notes the tenant that used it; true when something was new.</summary>
    public bool Learn(IEnumerable<string>? sameAs, string sourceTenant)
    {
        var changed = false;
        var known = SameAsList.ToList();
        foreach (var url in NormalizeSameAs(sameAs))
            if (!known.Contains(url, StringComparer.Ordinal) && string.Join(' ', known.Append(url)).Length <= SameAsLength)
            {
                known.Add(url);
                changed = true;
            }
        if (changed) SameAs = string.Join(' ', known);
        var tenants = (SourceTenants ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        if (!string.IsNullOrWhiteSpace(sourceTenant) && !tenants.Contains(sourceTenant.Trim(), StringComparer.OrdinalIgnoreCase) && tenants.Count < 20 && string.Join(' ', tenants.Append(sourceTenant.Trim())).Length <= SourceTenantsLength)
        {
            tenants.Add(sourceTenant.Trim());
            SourceTenants = string.Join(' ', tenants);
            changed = true;
        }
        return changed;
    }

    public void Confirm() => NeedsCuration = false;

    private static string? NormalizeUrl(string? url)
    {
        if (!Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")) return null;
        var path = uri.AbsolutePath.TrimEnd('/');
        return $"{uri.Scheme}://{uri.Host.ToLowerInvariant()}{path}{uri.Query}";
    }

    private static string Clip(string value, int length)
    {
        var text = value.Trim();
        return text.Length <= length ? text : text[..length];
    }
}
