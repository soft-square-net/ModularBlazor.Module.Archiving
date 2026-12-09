using soft.square.net.WebApi.Modules.Archiving.Client;

namespace soft.square.net.Module.Archiving.Place;

/// <summary>One row of the "Central archive" place: a collection (a folder) or an asset (a file).</summary>
public sealed record PlaceItem(string Id, string Name, bool IsFolder, long? Size, string? ContentType, DateTimeOffset? Modified, string? ParentId);

/// <summary>A label and a value of the details pane.</summary>
public sealed record PlaceDetail(string Label, string Value);

/// <summary>A context-menu entry; <see cref="Enabled"/> is false where the user may not do it.</summary>
public sealed record PlaceCommand(string Id, string Title, bool Enabled);

/// <summary>What a command did: a link to open, a copy that was made, or a message.</summary>
public sealed record PlaceCommandResult(string? Url = null, CopyDto? Copy = null, string? Message = null);

/// <summary>
/// The "Central archive" place of the Files explorer, as data. The explorer (Storage's Files page) does not host a
/// second place provider yet, so nothing registers this class; it is the bridge that provider will call: the place
/// entry, the rows of the root and of a collection, the details rows of an asset, the context menu, and the commands.
/// Ids are opaque strings: <c>archive</c> (the root), <c>c:{guid}</c> (a collection), <c>a:{guid}</c> (an asset).
/// </summary>
public sealed class CentralArchivePlace(IArchivingClient api)
{
    public const string PlaceId = "archive";
    public const string DownloadCommand = "download";
    public const string UseInPostCommand = "use-in-post";
    public const string RequestAccessCommand = "request-access";

    private const string CollectionPrefix = "c:";
    private const string AssetPrefix = "a:";
    private const int PageSize = 100;

    public static string CollectionId(Guid id) => CollectionPrefix + id.ToString("D");
    public static string AssetId(Guid id) => AssetPrefix + id.ToString("D");

    public static bool TryAsset(string? id, out Guid asset) => TryParse(id, AssetPrefix, out asset);
    public static bool TryCollection(string? id, out Guid collection) => TryParse(id, CollectionPrefix, out collection);

    private static bool TryParse(string? id, string prefix, out Guid guid)
    {
        guid = Guid.Empty;
        return id is not null && id.StartsWith(prefix, StringComparison.Ordinal) && Guid.TryParse(id.AsSpan(prefix.Length), out guid);
    }

    /// <summary>Whether the place is offered at all: this tenant is a Connector, with an archive to read and the right to read it.</summary>
    public async Task<bool> IsAvailableAsync(CancellationToken ct = default)
    {
        var status = await api.GetConnectorStatusAsync(ct);
        return status is { IsConnector: true, Configured: true, CanBrowse: true };
    }

    /// <summary>The rows of the root (the collections the tenant may see) or of one collection (its assets, first page).</summary>
    public async Task<IReadOnlyList<PlaceItem>> ListAsync(string? id, string? text = null, CancellationToken ct = default)
    {
        if (TryCollection(id, out var collection))
        {
            var page = await api.BrowseCatalogAsync(text, collection, null, null, null, 1, PageSize, ct);
            return [.. page.Assets.Select(a => Item(a, id!))];
        }
        if (!string.IsNullOrWhiteSpace(text))
        {
            var page = await api.BrowseCatalogAsync(text, null, null, null, null, 1, PageSize, ct);
            return [.. page.Assets.Select(a => Item(a, CollectionId(a.CollectionId)))];
        }
        var collections = await api.BrowseCollectionsAsync(ct);
        return [.. collections.Select(c => new PlaceItem(CollectionId(c.Id), c.Name, true, null, null, null, PlaceId))];
    }

    /// <summary>The collections only, for the explorer's folder tree.</summary>
    public async Task<IReadOnlyList<PlaceItem>> ChildrenAsync(string? id, CancellationToken ct = default)
        => id is null || id == PlaceId ? [.. (await ListAsync(null, null, ct)).Where(i => i.IsFolder)] : [];

    private static PlaceItem Item(AssetSummary a, string parent) =>
        new(AssetId(a.Id), a.FileName, false, a.Size, a.ContentType, a.DepositedAt, parent);

    /// <summary>The details rows of an asset: the facts a person needs before using it (never the storage ids).</summary>
    public async Task<IReadOnlyList<PlaceDetail>> DetailsAsync(string id, string language = "ar", CancellationToken ct = default)
    {
        if (!TryAsset(id, out var asset)) return [];
        var d = await api.BrowseAssetAsync(asset, ct);
        var s = d.Summary;
        var rows = new List<PlaceDetail>();
        var title = TitleOf(s.Titles, language);
        if (title is not null) rows.Add(new("Title", title));
        if (d.Descriptions.TryGetValue(language, out var description) && !string.IsNullOrWhiteSpace(description)) rows.Add(new("Description", description));
        rows.Add(new("Publication", s.SourceTenantId));
        rows.Add(new("Licence", s.Licence ?? "—"));
        rows.Add(new("Visibility", s.Visibility));
        rows.Add(new("Originals open", s.OriginalsOpen ? "yes" : "no"));
        if (!string.IsNullOrWhiteSpace(d.Credit)) rows.Add(new("Credit", d.Credit));
        if (d.Keywords.Count > 0) rows.Add(new("Keywords", string.Join("، ", d.Keywords)));
        if (d.WithdrawnAt is not null) rows.Add(new("Withdrawn", d.WithdrawnReason ?? "—"));
        return rows;
    }

    private static string? TitleOf(IDictionary<string, string> titles, string language) =>
        titles.TryGetValue(language, out var t) && !string.IsNullOrWhiteSpace(t) ? t : titles.Values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));

    /// <summary>The context menu of a row. A collection has none; an asset offers what the user's rights allow.</summary>
    public async Task<IReadOnlyList<PlaceCommand>> MenuAsync(string id, bool canUseInPost, CancellationToken ct = default)
    {
        if (!TryAsset(id, out var asset)) return [];
        var d = await api.BrowseAssetAsync(asset, ct);
        var live = d.WithdrawnAt is null;
        return
        [
            new(DownloadCommand, "Download", live && d.CanDownload),
            new(UseInPostCommand, "Use in a post", live && d.CanDownload && canUseInPost),
            // The original is not open to this publication: ask for it (the owner decides, then the central unit).
            new(RequestAccessCommand, "Request the original", live && !d.CanDownload),
        ];
    }

    /// <summary>Runs a menu command. "Use in a post" needs the post's folder (and optionally the post).</summary>
    public async Task<PlaceCommandResult> RunAsync(string command, string id, Guid? folderId = null, int? postId = null, CancellationToken ct = default, string? reason = null, int? days = null)
    {
        if (!TryAsset(id, out var asset)) return new(Message: "Not an archive file.");
        switch (command)
        {
            case DownloadCommand:
                var grant = await api.DownloadAssetAsync(asset, ct);
                return new(Url: grant.Url);
            case UseInPostCommand:
                if (folderId is null) return new(Message: "Choose the post's folder first.");
                var copy = await api.UseInPostAsync(asset, new UseInPostRequest { FolderId = folderId.Value, PostId = postId }, ct);
                return new(Copy: copy);
            case RequestAccessCommand:
                if (string.IsNullOrWhiteSpace(reason)) return new(Message: "Say why the original is needed.");
                var request = await api.RequestAccessAsync(asset, new RequestAccessBody { Reason = reason.Trim(), Days = days }, ct);
                return new(Message: request.State == "Pending" ? "Requested: the owner decides first." : $"Request is {request.State}.");
            default:
                return new(Message: $"Unknown command '{command}'.");
        }
    }
}
