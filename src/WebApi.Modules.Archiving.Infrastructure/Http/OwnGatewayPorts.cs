using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Ardalis.Result;
using Microsoft.Extensions.Logging;
using soft.square.net.WebApi.Modules.Archiving.UseCases;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Central;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Connector;

namespace soft.square.net.WebApi.Modules.Archiving.Infrastructure.Http;

/// <summary>
/// <see cref="IOwnStorage"/> over this publication's Storage API (<c>/api/storage</c>, A3's tickets and imports), through the gateway, in its own tenant (the service client reads one file by id with <c>storage.archive-read</c>).
/// The wire shapes are Storage's; they are read tolerantly here (a field Storage adds changes nothing).
/// </summary>
internal sealed class OwnStorageGateway(ConnectorGateway gateway, ILogger<OwnStorageGateway> log) : IOwnStorage
{
    public async Task<Result<OwnFile>> ItemAsync(Guid id, CentralAuth auth, CancellationToken ct)
    {
        var got = await GetJsonAsync($"api/storage/items/{id:D}", "read the file", auth, ct);
        if (!got.IsSuccess) return got.As<OwnFile>();
        var root = got.Value.RootElement;
        var item = root.TryGetProperty("item", out var i) ? i : root;
        var ancestors = new List<Guid>();
        if (root.TryGetProperty("path", out var path) && path.ValueKind == JsonValueKind.Array)
            foreach (var crumb in path.EnumerateArray())
                if (Text(crumb, "id") is { } cid && Guid.TryParse(cid, out var g) && g != id) ancestors.Add(g);
        return ToFile(item, ancestors);
    }

    public async Task<Result<IReadOnlyList<OwnFile>>> FilesInAsync(Guid folderId, int limit, CentralAuth auth, CancellationToken ct)
    {
        var files = new List<OwnFile>();
        var queue = new Queue<(Guid Id, List<Guid> Above)>();
        queue.Enqueue((folderId, new List<Guid>()));
        var visited = 0;
        while (queue.Count > 0 && files.Count < limit && visited++ < 200)
        {
            var (id, above) = queue.Dequeue();
            var got = await GetJsonAsync($"api/storage/folders/{id:D}/items", "list the folder", auth, ct);
            if (!got.IsSuccess) return got.As<IReadOnlyList<OwnFile>>();
            List<Guid> here = [.. above, id];
            foreach (var entry in Items(got.Value.RootElement))
            {
                var file = ToFile(entry, here);
                if (file.IsFolder) queue.Enqueue((file.Id, here));
                else if (files.Count < limit) files.Add(file);
            }
        }
        return files;
    }

    public async Task<Result<OwnTicket>> ExportTicketAsync(Guid fileId, int version, string forTenant, CentralAuth auth, CancellationToken ct)
    {
        try
        {
            var http = await gateway.OwnAsync(auth, ct);
            if (http is null) return Result<OwnTicket>.Unavailable(ConnectorGateway.ServiceUnavailable);
            using var response = await http.PostAsJsonAsync($"api/storage/items/{fileId:D}/export-ticket", new { version, forTenant }, ConnectorGateway.Json, ct);
            if (!response.IsSuccessStatusCode) return await ConnectorGateway.RefusedAsync<OwnTicket>(response, "make the export ticket", auth);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            var r = json.RootElement;
            return new OwnTicket(Text(r, "ticket") ?? "", Text(r, "sha256") ?? "", Long(r, "size"), Text(r, "fileName") ?? fileId.ToString("N"), Text(r, "contentType"),
                (int)Long(r, "version"));
        }
        catch (Exception e) when (ConnectorGateway.Quiet(e, ct) || e is JsonException)
        {
            log.LogWarning(e, "Archiving: Storage did not answer for an export ticket.");
            return Result<OwnTicket>.Unavailable(ConnectorGateway.Unreachable);
        }
    }

    public async Task<IReadOnlyList<PinnedFile>?> PinnedByPostAsync(int postId, CancellationToken ct)
    {
        var got = await GetJsonAsync($"api/storage/holds?owner=content&reference={Uri.EscapeDataString("post:" + postId)}", "read the post's pinned files", CentralAuth.Service, ct);
        if (!got.IsSuccess) return null;
        var pinned = new List<PinnedFile>();
        foreach (var hold in Items(got.Value.RootElement))
            if (Text(hold, "itemId") is { } id && Guid.TryParse(id, out var g))
                pinned.Add(new PinnedFile(g, hold.TryGetProperty("fileVersion", out var v) && v.TryGetInt32(out var n) ? n : null));
        return pinned;
    }

    public async Task<Result<Guid>> StartImportAsync(string ticket, Guid folderId, string name, CentralAuth auth, CancellationToken ct)
    {
        try
        {
            var http = await gateway.OwnAsync(auth, ct);
            if (http is null) return Result<Guid>.Unavailable(ConnectorGateway.ServiceUnavailable);
            using var response = await http.PostAsJsonAsync("api/storage/imports", new { ticket, folderId, name, conflict = "KeepBoth" }, ConnectorGateway.Json, ct);
            if (!response.IsSuccessStatusCode) return await ConnectorGateway.RefusedAsync<Guid>(response, "copy the file into this publication's Storage", auth);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            return Text(json.RootElement, "id") is { } id && Guid.TryParse(id, out var guid) ? guid : Result<Guid>.Unavailable("Storage answered without the import's id.");
        }
        catch (Exception e) when (ConnectorGateway.Quiet(e, ct) || e is JsonException)
        {
            log.LogWarning(e, "Archiving: Storage did not answer for an import.");
            return Result<Guid>.Unavailable(ConnectorGateway.Unreachable);
        }
    }

    public async Task<ImportState?> ImportAsync(Guid importId, CentralAuth auth, CancellationToken ct)
    {
        var got = await GetJsonAsync($"api/storage/imports/{importId:D}", "read the import", auth, ct);
        if (!got.IsSuccess) return got.Status == ResultStatus.NotFound ? new ImportState(importId, ImportPhase.Failed, null, 0, null, "Storage has no such import.") : null;
        var root = got.Value.RootElement;
        var phase = Text(root, "status")?.ToLowerInvariant() switch
        {
            "completed" => ImportPhase.Completed,
            "failed" => ImportPhase.Failed,
            "running" => ImportPhase.Running,
            _ => ImportPhase.Pending
        };
        Guid? item = Text(root, "itemId") is { } i && Guid.TryParse(i, out var g) ? g : null;
        return new ImportState(importId, phase, item, Long(root, "size"), Text(root, "sha256"), Text(root, "lastError"));
    }

    private async Task<Result<JsonDocument>> GetJsonAsync(string path, string what, CentralAuth auth, CancellationToken ct)
    {
        if (!gateway.GatewaySet) return Result<JsonDocument>.Unavailable(ConnectorMessages.NotConfigured);
        try
        {
            var http = await gateway.OwnAsync(auth, ct);
            if (http is null) return Result<JsonDocument>.Unavailable(ConnectorGateway.ServiceUnavailable);
            using var response = await http.GetAsync(path, ct);
            if (!response.IsSuccessStatusCode) return await ConnectorGateway.RefusedAsync<JsonDocument>(response, what, auth);
            return JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        }
        catch (Exception e) when (ConnectorGateway.Quiet(e, ct) || e is JsonException)
        {
            log.LogWarning(e, "Archiving: Storage did not answer ({What}).", what);
            return Result<JsonDocument>.Unavailable(ConnectorGateway.Unreachable);
        }
    }

    private static OwnFile ToFile(JsonElement item, IReadOnlyList<Guid> ancestors)
    {
        var withdrawn = item.TryGetProperty("withdrawn", out var w) && w.ValueKind == JsonValueKind.Object;
        var scan = Text(item, "scan");
        return new OwnFile(Guid.TryParse(Text(item, "id"), out var id) ? id : Guid.Empty, Text(item, "name") ?? "", Text(item, "contentType"), Long(item, "size"),
            (int)Long(item, "currentVersion"), Guid.TryParse(Text(item, "parentId"), out var parent) ? parent : null,
            string.Equals(Text(item, "kind"), "Folder", StringComparison.OrdinalIgnoreCase), scan is null || string.Equals(scan, "Clean", StringComparison.OrdinalIgnoreCase),
            withdrawn, ancestors);
    }

    internal static IEnumerable<JsonElement> Items(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Array) return element.EnumerateArray().ToList();
        if (element.ValueKind == JsonValueKind.Object)
            foreach (var property in element.EnumerateObject())
                if (property.Value.ValueKind == JsonValueKind.Array && property.Name is "items" or "holds" or "roots") return property.Value.EnumerateArray().ToList();
        return [];
    }

    internal static string? Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value)
            ? value.ValueKind == JsonValueKind.String ? value.GetString() : value.ValueKind is JsonValueKind.Number ? value.GetRawText() : null
            : null;

    internal static long Long(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.TryGetInt64(out var n) ? n : 0;
}

/// <summary><see cref="IMediaReader"/> over Media's API (<c>POST /api/media/files</c>: texts, keywords and rights of files), best effort.</summary>
internal sealed class MediaGateway(ConnectorGateway gateway, ILogger<MediaGateway> log) : IMediaReader
{
    public async Task<FileMeta?> ReadAsync(Guid fileId, CentralAuth auth, CancellationToken ct)
    {
        if (!gateway.GatewaySet) return null;
        try
        {
            var http = await gateway.OwnAsync(auth, ct);
            if (http is null) return null;
            using var response = await http.PostAsJsonAsync("api/media/files", new { fileIds = new[] { fileId } }, ConnectorGateway.Json, ct);
            if (!response.IsSuccessStatusCode) return null; // no Media, or no right to it: the deposit goes without texts
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            var file = OwnStorageGateway.Items(json.RootElement).FirstOrDefault();
            if (file.ValueKind != JsonValueKind.Object) return null;

            var texts = new List<DepositText>();
            string? credit = null;
            if (file.TryGetProperty("texts", out var list) && list.ValueKind == JsonValueKind.Array)
                foreach (var t in list.EnumerateArray())
                {
                    var language = OwnStorageGateway.Text(t, "language");
                    var title = OwnStorageGateway.Text(t, "caption") ?? OwnStorageGateway.Text(t, "description") ?? OwnStorageGateway.Text(t, "altText");
                    if (string.IsNullOrWhiteSpace(language) || string.IsNullOrWhiteSpace(title)) continue;
                    texts.Add(new DepositText(language, title, OwnStorageGateway.Text(t, "description")));
                    credit ??= OwnStorageGateway.Text(t, "credit");
                }
            var keywords = new List<NamedConcept>();
            if (file.TryGetProperty("keywords", out var words) && words.ValueKind == JsonValueKind.Array)
                foreach (var k in words.EnumerateArray())
                {
                    // Arabic first (the platform's default language); the archive maps by name and language.
                    if (OwnStorageGateway.Text(k, "nameAr") is { Length: > 0 } ar) keywords.Add(new NamedConcept(ar, "ar"));
                    else if (OwnStorageGateway.Text(k, "nameEn") is { Length: > 0 } en) keywords.Add(new NamedConcept(en, "en"));
                }
            string? licence = null, holder = null;
            if (file.TryGetProperty("rights", out var rights) && rights.ValueKind == JsonValueKind.Object)
            {
                licence = OwnStorageGateway.Text(rights, "licence");
                if (string.Equals(licence, "Unknown", StringComparison.OrdinalIgnoreCase)) licence = null;
                holder = OwnStorageGateway.Text(rights, "holder");
            }
            return new FileMeta(licence, holder, credit, texts, keywords);
        }
        catch (Exception e) when (ConnectorGateway.Quiet(e, ct) || e is JsonException)
        {
            log.LogWarning(e, "Archiving: Media did not answer for file {File}; the deposit goes without texts.", fileId);
            return null;
        }
    }
}
