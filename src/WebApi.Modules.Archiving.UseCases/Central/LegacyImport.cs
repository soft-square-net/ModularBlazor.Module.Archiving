using System.Text;
using soft.square.net.WebApi.Modules.Archiving.Core.CentralAggregate;

namespace soft.square.net.WebApi.Modules.Archiving.UseCases.Central;

/// <summary>Legacy collections (A11) belong to no publication, so no agreement governs them.</summary>
public static class LegacyCollections
{
    public const string Prefix = "legacy:";
}

/// <summary>One file of a legacy archive (a NAS, an old DAM) that already sits in this archive's own Storage, and what is known about it.</summary>
public sealed record LegacyItem(Guid StorageItemId, string FileName, string? ContentType, long Size, string Sha256, string? Licence = null, string? Credit = null,
    string? Language = null, IReadOnlyList<DepositText>? Texts = null, IReadOnlyList<NamedConcept>? Keywords = null, IReadOnlyList<NamedConcept>? Terms = null,
    IReadOnlyList<string>? Links = null, string? SourcePath = null, string? Visibility = null, bool? OriginalsOpen = null);

/// <summary>
/// A manifest of legacy files for one collection. <see cref="Collection"/> is a short key (letters, digits, <c>-</c>); the collection
/// is named <c>legacy:{key}</c> and is not tied to a publication: its default visibility is <see cref="Visibility"/> (owner: only the
/// central unit sees it; organization; default owner).
/// </summary>
public sealed record LegacyManifest(string Collection, string? Name, string? Visibility, long? QuotaBytes, IReadOnlyList<LegacyItem> Items);

public sealed record LegacyImportResult(Guid? CollectionId, bool DryRun, int Imported, int Repeated, int Refused, IReadOnlyList<LegacyItemOutcome> Items);

public sealed record LegacyItemOutcome(Guid StorageItemId, string FileName, string State, string? Reason, Guid? AssetId);

/// <summary>
/// The optional import of a legacy archive's manifest (<c>archiving.central.manage</c>, A11): the bytes were copied into the archive
/// tenant's Storage by an administrator (a bucket sync or the Explorer), the manifest tells the archive what they are. Each item becomes a
/// <c>Stored</c> asset with its texts, rights and mapped keywords, in a <c>legacy:{key}</c> collection. Idempotent: an item is keyed by
/// its Storage item id and content hash, so the same manifest imported twice changes nothing. <see cref="DryRun"/> checks and counts
/// without writing. At most <see cref="MaxItems"/> items a call.
/// </summary>
public sealed record ImportLegacyManifestCommand(LegacyManifest Manifest, bool DryRun) : ICommand<Result<LegacyImportResult>>
{
    public const int MaxItems = 500;
}

public sealed class ImportLegacyManifestHandler(ICentralStore store, CentralGuard guard, ArchiveCaller caller, TermMapper mapper, ActivityLog log)
    : ICommandHandler<ImportLegacyManifestCommand, Result<LegacyImportResult>>
{
    public async ValueTask<Result<LegacyImportResult>> Handle(ImportLegacyManifestCommand command, CancellationToken ct)
    {
        if (guard.NotCentral() is { } notCentral) return notCentral.As<LegacyImportResult>();
        if (!await caller.HoldsAsync(ArchivingPermissions.CentralManage, ct)) return Result<LegacyImportResult>.Forbidden(CentralMessages.Denied);
        var m = command.Manifest;
        var key = KeyOf(m?.Collection);
        if (key is null) return Result<LegacyImportResult>.Invalid(new ValidationError("The manifest's collection is a short key: letters, digits and '-'."));
        if (m!.Items is not { Count: > 0 }) return Result<LegacyImportResult>.Invalid(new ValidationError("The manifest has no items."));
        if (m.Items.Count > ImportLegacyManifestCommand.MaxItems)
            return Result<LegacyImportResult>.Invalid(new ValidationError($"At most {ImportLegacyManifestCommand.MaxItems} items per import; split the manifest."));
        ArchiveVisibility visibility = ArchiveVisibility.Owner;
        if (!string.IsNullOrWhiteSpace(m.Visibility) && !VisibilityNames.TryParse(m.Visibility, out visibility))
            return Result<LegacyImportResult>.Invalid(new ValidationError("Visibility is owner or organization."));
        if (visibility == ArchiveVisibility.Publications)
            return Result<LegacyImportResult>.Invalid(new ValidationError("A legacy collection belongs to no publication: use owner or organization."));

        var now = guard.Now;
        var sourceTenant = LegacyCollections.Prefix + key;
        var collection = await store.CollectionOfAsync(sourceTenant, ct);
        var opened = false;
        if (collection is null)
        {
            collection = Collection.Open(sourceTenant, string.IsNullOrWhiteSpace(m.Name) ? sourceTenant : m.Name.Trim(), visibility, m.QuotaBytes, now);
            if (!command.DryRun) store.Add(collection);
            opened = true;
        }

        var outcomes = new List<LegacyItemOutcome>();
        var seen = new HashSet<Guid>();
        foreach (var item in m.Items)
        {
            var name = item.FileName ?? "";
            if (item.StorageItemId == Guid.Empty || !seen.Add(item.StorageItemId))
            {
                outcomes.Add(new(item.StorageItemId, name, "Refused", item.StorageItemId == Guid.Empty ? "The item names no Storage file." : "The Storage file is listed twice.", null));
                continue;
            }
            var sourceFile = LegacyCollections.Prefix + item.StorageItemId.ToString("N");
            var sha = (item.Sha256 ?? "").Trim().ToLowerInvariant();
            if (!opened && await store.AssetByKeyAsync(collection.Id, sourceFile, 1, sha, ct) is { } existing)
            {
                outcomes.Add(new(item.StorageItemId, name, "Repeated", null, existing.Id));
                continue;
            }
            var itemVisibility = visibility;
            if (!string.IsNullOrWhiteSpace(item.Visibility))
            {
                if (!VisibilityNames.TryParse(item.Visibility, out itemVisibility) || itemVisibility == ArchiveVisibility.Publications)
                {
                    outcomes.Add(new(item.StorageItemId, name, "Refused", "Visibility is owner or organization.", null));
                    continue;
                }
                itemVisibility = LicenceDefaults.Narrower(itemVisibility, visibility);
            }
            if (!collection.Fits(item.Size))
            {
                outcomes.Add(new(item.StorageItemId, name, "Refused", "The collection's quota is used up.", null));
                continue;
            }
            ArchiveAsset asset;
            try
            {
                var keywords = command.DryRun ? [] : await mapper.MapAsync(MappingKinds.Keyword, item.Keywords, sourceTenant, ct);
                var terms = command.DryRun ? [] : await mapper.MapAsync(MappingKinds.Term, item.Terms, sourceTenant, ct);
                var manifest = new ArchiveAsset.Manifest(name, item.ContentType ?? "", item.Size, sha, item.Licence, item.Credit,
                    [.. (item.Texts ?? []).Select(t => new ArchiveAsset.Text(t.Language, t.Title, t.Description))], keywords, terms, item.Links ?? [],
                    item.Language, item.SourcePath, null, "legacy-manifest");
                asset = ArchiveAsset.Deposit(collection, sourceFile, 1, manifest, itemVisibility, null, item.OriginalsOpen ?? itemVisibility != ArchiveVisibility.Owner,
                    caller.UserId ?? "import", now);
            }
            catch (DomainException e)
            {
                outcomes.Add(new(item.StorageItemId, name, "Refused", e.Message, null));
                continue;
            }
            asset.Stored(item.StorageItemId, now);
            if (!command.DryRun)
            {
                collection.Reserve(item.Size, now);
                store.Add(asset);
                log.Add(ActivityKinds.LegacyImported, collection.Id, asset.Id, $"{asset.FileName} ({asset.Size} bytes)");
            }
            else collection.Reserve(item.Size, now); // the dry run counts the quota as it goes, on a collection that is never saved
            outcomes.Add(new(item.StorageItemId, name, "Imported", null, asset.Id));
        }

        var imported = outcomes.Count(o => o.State == "Imported");
        if (!command.DryRun && (imported > 0 || opened))
        {
            if (opened) log.Add(ActivityKinds.CollectionOpened, collection.Id, null, sourceTenant);
            await store.SaveAsync(ct);
        }
        return new LegacyImportResult(command.DryRun ? null : collection.Id, command.DryRun, imported, outcomes.Count(o => o.State == "Repeated"),
            outcomes.Count(o => o.State == "Refused"), outcomes);
    }

    /// <summary>The collection key: lower-case letters, digits and hyphens, 1 to 60 characters; null when the text is not one.</summary>
    internal static string? KeyOf(string? text)
    {
        var t = text?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(t) || t.Length > 60) return null;
        var sb = new StringBuilder();
        foreach (var c in t)
        {
            if (c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-') sb.Append(c);
            else return null;
        }
        return sb.ToString();
    }
}
