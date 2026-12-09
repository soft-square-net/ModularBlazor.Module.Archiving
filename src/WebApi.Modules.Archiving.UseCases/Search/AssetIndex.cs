using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using soft.square.net.WebApi.Modules.Archiving.Core.CentralAggregate;

namespace soft.square.net.WebApi.Modules.Archiving.UseCases.Search;

/// <summary>The cluster did not answer, or refused: the catalogue falls back to SQL, and the index is repaired by a rebuild.</summary>
public sealed class AssetIndexUnavailableException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// What the index keeps of one asset: text to match and fields to filter on. It is derived from <see cref="ArchiveAsset"/> and
/// never the authority: a hit is read from the database again and shown only if <see cref="AssetAccess"/> allows it.
/// Tenant ids are lower case (the rule compares them case-insensitively).
/// </summary>
public sealed record AssetDocument
{
    [JsonPropertyName("id")] public required Guid Id { get; init; }
    [JsonPropertyName("collectionId")] public Guid CollectionId { get; init; }
    /// <summary>The owner: the depositing publication's tenant.</summary>
    [JsonPropertyName("ownerTenant")] public required string OwnerTenant { get; init; }
    /// <summary><c>owner</c>, <c>publications</c> or <c>organization</c> (<see cref="VisibilityNames"/>).</summary>
    [JsonPropertyName("visibility")] public required string Visibility { get; init; }
    /// <summary>For <c>publications</c>: the tenants named.</summary>
    [JsonPropertyName("allowedTenants")] public IReadOnlyList<string> AllowedTenants { get; init; } = [];
    /// <summary><c>importing</c>, <c>stored</c>, <c>failed</c> or <c>withdrawn</c>, lower case.</summary>
    [JsonPropertyName("state")] public required string State { get; init; }
    [JsonPropertyName("fileName")] public string FileName { get; init; } = "";
    [JsonPropertyName("contentType")] public string ContentType { get; init; } = "";
    [JsonPropertyName("licence")] public string? Licence { get; init; }
    [JsonPropertyName("language")] public string? Language { get; init; }
    /// <summary>Every language's title, one per line.</summary>
    [JsonPropertyName("title")] public string Title { get; init; } = "";
    /// <summary>Every language's description, one per line.</summary>
    [JsonPropertyName("description")] public string Description { get; init; } = "";
    [JsonPropertyName("credit")] public string? Credit { get; init; }
    /// <summary>The names of the asset's keywords (every language they are known in).</summary>
    [JsonPropertyName("keywords")] public string Keywords { get; init; } = "";
    [JsonPropertyName("terms")] public string Terms { get; init; } = "";
    [JsonPropertyName("links")] public string Links { get; init; } = "";
    [JsonPropertyName("depositedAt")] public DateTimeOffset DepositedAt { get; init; }
    [JsonPropertyName("updatedAt")] public DateTimeOffset UpdatedAt { get; init; }

    /// <param name="names">Archive key (<see cref="TermMapping.ArchiveKey"/>) to the names the archive knows it by, for keywords and terms.</param>
    public static AssetDocument From(ArchiveAsset a, IReadOnlyDictionary<string, IReadOnlyList<string>> names)
    {
        string Names(IEnumerable<string> keys) => string.Join(' ', keys.SelectMany(k => names.TryGetValue(k, out var n) ? n : []).Distinct(StringComparer.Ordinal));
        return new AssetDocument
        {
            Id = a.Id,
            CollectionId = a.CollectionId,
            OwnerTenant = a.SourceTenantId.ToLowerInvariant(),
            Visibility = VisibilityNames.Of(a.Visibility),
            AllowedTenants = [.. a.AllowedList.Select(t => t.ToLowerInvariant()).Distinct()],
            State = a.State.ToString().ToLowerInvariant(),
            FileName = a.FileName,
            ContentType = a.ContentType.ToLowerInvariant(),
            Licence = a.Licence?.ToLowerInvariant(),
            Language = a.Language?.ToLowerInvariant(),
            Title = string.Join('\n', a.Titles().Values),
            Description = string.Join('\n', a.Descriptions().Values),
            Credit = a.Credit,
            Keywords = Names(a.KeywordList),
            Terms = Names(a.TermList),
            Links = string.Join(' ', a.LinkList),
            DepositedAt = a.DepositedAt,
            UpdatedAt = a.UpdatedAt
        };
    }
}

/// <summary>The ids a query matched, best first, and how many documents match in all.</summary>
public sealed record AssetHits(IReadOnlyList<Guid> Ids, long Total);

/// <summary>
/// The archive's search index (OpenSearch, one alias per archive tenant). The index is optional: <see cref="Enabled"/> is false
/// without <c>Archiving:OpenSearchUrl</c>.
/// </summary>
public interface IAssetIndex
{
    bool Enabled { get; }

    /// <summary>Creates the index unless it exists.</summary>
    Task EnsureAsync(CancellationToken ct);

    /// <summary>Drops the index and makes it again, empty (the first step of a rebuild).</summary>
    Task ResetAsync(CancellationToken ct);

    Task UpsertAsync(IReadOnlyList<AssetDocument> documents, CancellationToken ct);

    Task RemoveAsync(IReadOnlyList<Guid> ids, CancellationToken ct);

    /// <summary>The answer to a query built by <see cref="AssetSearchQuery"/>; null when there is no index yet.</summary>
    Task<AssetHits?> SearchAsync(JsonObject body, CancellationToken ct);
}

/// <summary>The database side of search, for the use cases: assets by id (not tracked), a page after a cursor, and the names of keys.</summary>
public interface IAssetReader
{
    Task<IReadOnlyDictionary<Guid, ArchiveAsset>> AssetsAsync(IEnumerable<Guid> ids, CancellationToken ct);

    /// <summary>A page of assets in id order (ids are time ordered, so assets deposited during a rebuild come last): the cursor of a rebuild.</summary>
    Task<IReadOnlyList<ArchiveAsset>> PageAsync(int skip, int take, CancellationToken ct);

    /// <summary>The names of the archive keys (keywords and terms), every language.</summary>
    Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> NamesAsync(IEnumerable<string> keys, CancellationToken ct);
}
