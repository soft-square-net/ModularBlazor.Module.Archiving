using System.Text.Json;
using soft.square.net.WebApi.Modules.Archiving.Core.CentralAggregate;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Central;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Connector;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Requests;

namespace soft.square.net.WebApi.Modules.Archiving.UseCases.Explorer;

/// <summary>
/// The "Central archive" place of the Files explorer, as the explorer's place contract wants it (Storage, "Places from other
/// modules"). It asks the connector's own use cases, so everything they decide still holds: the centre trims what this
/// publication may see (agreement, each file's visibility), the user's own <c>archiving.*</c> permissions count, and nothing
/// is shown to a tenant that is not a Connector with an archive to read. Ids are opaque: <c>archive</c> (the place), <c>c:{guid}</c>
/// (a collection), <c>a:{guid}</c> (a file).
/// </summary>
public sealed class CentralPlace(ISender sender)
{
    public const string PlaceId = "archive";
    public const string RequestAccess = "request-access";
    public const string UseInPost = "use-in-post";
    public const string Open = "open";
    public const string Download = "download";
    /// <summary>The dialog that asks why the original is needed (Archiving's client module); Storage's folder picker asks where a copy goes.</summary>
    public const string RequestAccessDialog = "Module.Archiving/request-access";
    public const string PickFolderDialog = "Module.Storage/pick-folder";

    private const string CollectionPrefix = "c:";
    private const string AssetPrefix = "a:";
    private const int PageSize = 200;

    public static string CollectionId(Guid id) => CollectionPrefix + id.ToString("D");
    public static string AssetId(Guid id) => AssetPrefix + id.ToString("D");
    public static bool TryCollection(string? id, out Guid guid) => TryParse(id, CollectionPrefix, out guid);
    public static bool TryAsset(string? id, out Guid guid) => TryParse(id, AssetPrefix, out guid);

    private static bool TryParse(string? id, string prefix, out Guid guid)
    {
        guid = Guid.Empty;
        return id is not null && id.StartsWith(prefix, StringComparison.Ordinal) && Guid.TryParse(id.AsSpan(prefix.Length), out guid);
    }

    /// <summary>The place, or null (Success with no value) when it is not offered: not a Connector, no archive to read, no right to browse.</summary>
    public async Task<Result<PlaceInfoDto?>> PlaceAsync(string language, CancellationToken ct)
    {
        var status = await sender.Send(new GetConnectorStatusQuery(), ct);
        if (!status.IsSuccess || status.Value is not { IsConnector: true, Configured: true, CanBrowse: true }) return Result<PlaceInfoDto?>.Success(null);
        return new PlaceInfoDto(PlaceId, PlaceTexts.Get(language, "Central archive"), "archive", true,
        [
            new(RequestAccess, PlaceTexts.Get(language, "Request access…"), "lock", true),
            new(UseInPost, PlaceTexts.Get(language, "Use in a post…"), "copy", true),
        ]);
    }

    /// <summary>The collections (the place itself), or one collection's files, or a search across the catalogue.</summary>
    public async Task<Result<PlaceListingDto>> ListAsync(string? folderId, string? search, string language, CancellationToken ct)
    {
        var place = new PlaceFolderDto(PlaceId, PlaceTexts.Get(language, "Central archive"));
        var status = await sender.Send(new GetConnectorStatusQuery(), ct);
        if (!status.IsSuccess) return status.As<PlaceListingDto>();
        var mayDownload = status.Value.CanDownload;

        if (TryCollection(folderId, out var collection))
        {
            var page = await sender.Send(new BrowseCatalogQuery(search, collection, null, null, null, 1, PageSize), ct);
            if (!page.IsSuccess) return page.As<PlaceListingDto>();
            var name = (await CollectionsAsync(ct)) is { IsSuccess: true } c ? c.Value.FirstOrDefault(x => x.Id == collection)?.Name : null;
            var folder = new PlaceFolderDto(CollectionId(collection), name ?? PlaceTexts.Get(language, "Central archive"));
            return new PlaceListingDto(folder, [place, folder], Assets(page.Value, mayDownload, language), []);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var page = await sender.Send(new BrowseCatalogQuery(search, null, null, null, null, 1, PageSize), ct);
            return page.IsSuccess ? new PlaceListingDto(place, [place], Assets(page.Value, mayDownload, language), []) : page.As<PlaceListingDto>();
        }

        var collections = await CollectionsAsync(ct);
        if (!collections.IsSuccess) return collections.As<PlaceListingDto>();
        return new PlaceListingDto(place, [place], [.. collections.Value.Select(c => Collection(c, language))], []);
    }

    /// <summary>The folder tree: the collections under the place; a collection has no subfolders.</summary>
    public async Task<Result<IReadOnlyList<PlaceNodeDto>>> ChildrenAsync(string? folderId, CancellationToken ct)
    {
        if (!string.IsNullOrEmpty(folderId) && folderId != PlaceId) return Result<IReadOnlyList<PlaceNodeDto>>.Success([]);
        var collections = await CollectionsAsync(ct);
        return collections.IsSuccess
            ? Result<IReadOnlyList<PlaceNodeDto>>.Success([.. collections.Value.Select(c => new PlaceNodeDto(CollectionId(c.Id), c.Name, false))])
            : collections.As<IReadOnlyList<PlaceNodeDto>>();
    }

    private async Task<Result<IReadOnlyList<BrowseCollection>>> CollectionsAsync(CancellationToken ct) =>
        await sender.Send(new BrowseCollectionsQuery(), ct);

    private static PlaceEntryDto Collection(BrowseCollection c, string language) =>
        new(CollectionId(c.Id), c.Name, "folder", null, null, null, null, false, null, null, null, null,
            [new(PlaceTexts.Get(language, "Publication"), c.SourceTenantId), new(PlaceTexts.Get(language, "Files"), c.Assets.ToString())], []);

    private static IReadOnlyList<PlaceEntryDto> Assets(AssetPage page, bool mayDownload, string language) =>
        [.. page.Assets.Where(a => a.State != AssetState.Withdrawn).Select(a => Asset(a, mayDownload, language))];

    /// <summary>
    /// A file: its details rows (owner, licence, visibility…) and the commands its state allows. A file whose original is not open to
    /// this publication offers "Request access…" and no download (the lock); the server checks again when a command runs.
    /// </summary>
    private static PlaceEntryDto Asset(AssetSummary a, bool mayDownload, string language)
    {
        // CanDownload is the centre's answer for this publication: it also covers its own files and a granted request.
        var open = (a.CanDownload || a.OriginalsOpen) && mayDownload;
        var title = a.Titles.TryGetValue(language, out var t) && !string.IsNullOrWhiteSpace(t) ? t : a.Titles.Values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));
        var rows = new List<PlaceRowDto>();
        if (title is not null) rows.Add(new(PlaceTexts.Get(language, "Title"), title));
        rows.Add(new(PlaceTexts.Get(language, "Publication"), a.SourceTenantId));
        rows.Add(new(PlaceTexts.Get(language, "Licence"), a.Licence ?? "—"));
        if (!string.IsNullOrWhiteSpace(a.Language)) rows.Add(new(PlaceTexts.Get(language, "Language"), a.Language));
        rows.Add(new(PlaceTexts.Get(language, "Visibility"), PlaceTexts.Get(language, a.Visibility)));
        rows.Add(new(PlaceTexts.Get(language, "Originals open"), PlaceTexts.Get(language, a.OriginalsOpen ? "Yes" : "No")));
        rows.Add(new(PlaceTexts.Get(language, "Deposited"), a.DepositedAt.ToString("yyyy-MM-dd")));
        return new PlaceEntryDto(AssetId(a.Id), a.FileName, "file", a.Size, a.ContentType, a.DepositedAt, a.DepositedAt, null, null, open ? null : "lock", null, null, rows,
            open ? [Open, Download, UseInPost] : [RequestAccess]);
    }

    /// <summary>Runs a command on the selected files. "Request access…" and "Use in a post…" ask the user first, then come back with the answer in <c>args</c>.</summary>
    public async Task<Result<PlaceCommandResultDto>> CommandAsync(PlaceCommandRequestDto request, string language, CancellationToken ct)
    {
        var assets = (request.Items ?? []).Select(i => TryAsset(i.Id, out var id) ? (Guid?)id : null).OfType<Guid>().ToList();
        if (assets.Count == 0) return new PlaceCommandResultDto();
        var names = (request.Items ?? []).ToDictionary(i => i.Id, i => i.Name ?? "");

        switch (request.Command)
        {
            case Open:
            case Download:
            {
                // Every selected file gets its link (all or none: a refusal on one says so, and nothing opens); the explorer opens one window each.
                var urls = new List<string>();
                foreach (var id in assets)
                {
                    var grant = await sender.Send(new DownloadAssetCommand(id), ct);
                    if (!grant.IsSuccess) return grant.As<PlaceCommandResultDto>();
                    urls.Add(grant.Value.Url);
                }
                return new PlaceCommandResultDto(Open: urls[0], Opens: urls);
            }
            case RequestAccess:
            {
                if (request.Args is not { ValueKind: JsonValueKind.Object } args || Text(args, "reason") is not { Length: > 0 } reason)
                    return new PlaceCommandResultDto(Ask: new PlaceAskDto(RequestAccessDialog, new { name = names.GetValueOrDefault(AssetId(assets[0])), count = assets.Count }, PlaceTexts.Get(language, "Request access")));
                int? days = args.TryGetProperty("days", out var d) && d.ValueKind == JsonValueKind.Number ? d.GetInt32() : null;
                string? message = null;
                foreach (var id in assets)
                {
                    var asked = await sender.Send(new RequestAccessCommand(id, new RequestAccessBody(reason, days)), ct);
                    if (!asked.IsSuccess) return asked.As<PlaceCommandResultDto>();
                    message = asked.Value.State == "Pending"
                        ? PlaceTexts.Get(language, "Requested \"{0}\": the owner decides first.", names.GetValueOrDefault(AssetId(id)) ?? "")
                        : PlaceTexts.Get(language, "The request for \"{0}\" is {1}.", names.GetValueOrDefault(AssetId(id)) ?? "", asked.Value.State);
                }
                return new PlaceCommandResultDto(Toast: new PlaceToastDto(message ?? "", "success"));
            }
            case UseInPost:
            {
                if (request.Args is not { ValueKind: JsonValueKind.Object } args || !Guid.TryParse(Text(args, "id") ?? Text(args, "folderId"), out var folder))
                    return new PlaceCommandResultDto(Ask: new PlaceAskDto(PickFolderDialog, new { rights = "create" }, PlaceTexts.Get(language, "Choose a folder")));
                string? last = null;
                foreach (var id in assets)
                {
                    var copy = await sender.Send(new UseInPostCommand(id, new UseInPostRequest(folder)), ct);
                    if (!copy.IsSuccess) return copy.As<PlaceCommandResultDto>();
                    last = copy.Value.FileName;
                }
                return new PlaceCommandResultDto(Toast: new PlaceToastDto(PlaceTexts.Get(language, "Copied \"{0}\" to your files.", last ?? ""), "success"));
            }
            default:
                return Result<PlaceCommandResultDto>.Invalid(new ValidationError(PlaceTexts.Get(language, "Unknown command.")));
        }
    }

    private static string? Text(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
