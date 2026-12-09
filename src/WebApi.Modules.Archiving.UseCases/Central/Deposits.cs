using soft.square.net.WebApi.Modules.Archiving.Core.CentralAggregate;

namespace soft.square.net.WebApi.Modules.Archiving.UseCases.Central;

/// <summary>
/// A publication deposits one file version (<c>POST /central/deposits</c>, a cross-tenant endpoint: the host admits only a
/// token of another tenant of the deployment that a grant allows). The centre authorizes it from the agreement alone: an
/// Active link from the caller's tenant to this one with <c>archive.deposit</c>. Then:
/// <list type="number">
/// <item>the publication's collection is found or opened (a folder in this tenant's Storage), and brought in line with the agreement's settings;</item>
/// <item>a repeat of an earlier deposit (same source file, version and SHA-256) finds that asset and changes nothing;</item>
/// <item>the file's size is counted against the collection's quota (the agreement's), refusing what does not fit;</item>
/// <item>keywords and terms are mapped to the archive's;</item>
/// <item>Storage imports the bytes by the ticket (verified by size and SHA-256), and the asset waits as <c>Importing</c> until it is <c>Stored</c>.</item>
/// </list>
/// </summary>
public sealed record DepositCommand(DepositRequest Request) : ICommand<Result<DepositResult>>;

public sealed class DepositHandler(ICentralStore store, CentralGuard guard, ArchiveCaller caller, AgreementResolver agreements, IArchiveStorage storage,
    TermMapper mapper, ActivityLog log) : ICommandHandler<DepositCommand, Result<DepositResult>>
{
    public async ValueTask<Result<DepositResult>> Handle(DepositCommand command, CancellationToken ct)
    {
        if (guard.NotCentral() is { } notCentral) return notCentral.As<DepositResult>();
        if (!caller.IsCrossTenant) return Result<DepositResult>.Forbidden("Files are deposited by publications, from their own tenant.");
        var request = command.Request;
        if (string.IsNullOrWhiteSpace(request.Ticket)) return Result<DepositResult>.Invalid(new ValidationError("A deposit needs the export ticket of the file."));

        var publication = caller.CallerTenant;
        var agreement = await agreements.ForAsync(publication, Agreement.ArchiveDeposit, ct);
        if (!agreement.IsSuccess)
        {
            if (agreement.Status == ResultStatus.Forbidden)
            {
                log.Add(ActivityKinds.DepositRefused, null, null, $"{request.FileName}: no active agreement");
                await store.SaveAsync(ct);
            }
            return agreement.As<DepositResult>();
        }

        var now = guard.Now;
        var link = agreement.Value;
        var collectionVisibility = VisibilityNames.TryParse(link.DefaultVisibility, out var fromLink) ? fromLink : ArchiveVisibility.Organization;

        var collection = await store.CollectionOfAsync(publication, ct);
        if (collection is null)
        {
            collection = Collection.Open(publication, request.CollectionName ?? publication, collectionVisibility, link.CollectionQuotaBytes, now);
            store.Add(collection);
            log.Add(ActivityKinds.CollectionOpened, collection.Id, null, publication, link.Id);
        }
        else if (collection.State != CollectionState.Active || collection.DefaultVisibility != collectionVisibility || collection.QuotaBytes != link.CollectionQuotaBytes)
        {
            collection.Agree(collectionVisibility, link.CollectionQuotaBytes, now);
            log.Add(ActivityKinds.CollectionChanged, collection.Id, null, "agreement", link.Id);
        }

        // A repeat finds the asset that exists (a failed one is tried again with this ticket).
        var sha = (request.Sha256 ?? "").Trim().ToLowerInvariant();
        var existing = await store.AssetByKeyAsync(collection.Id, request.SourceFileId ?? "", request.SourceVersion, sha, ct);
        if (existing is not null && existing.State != AssetState.Failed)
        {
            log.Add(ActivityKinds.DepositRepeated, collection.Id, existing.Id, existing.FileName, link.Id);
            await store.SaveAsync(ct);
            return new DepositResult(existing.Id, collection.Id, existing.State, true);
        }

        if (collection.FolderId is null)
        {
            var folder = await storage.EnsureCollectionFolderAsync(FolderName(collection), ct);
            if (!folder.IsSuccess) return folder.As<DepositResult>();
            collection.BindFolder(folder.Value, now);
            // The limit lives in Storage's quota tree: a node for the new folder (best effort: the sync repeats it when Storage is slow).
            if (collection.QuotaBytes is not null) await storage.SetCollectionQuotaAsync(folder.Value, collection.QuotaBytes, ct);
        }

        if (!collection.Reserve(request.Size, now))
        {
            log.Add(ActivityKinds.DepositRefused, collection.Id, null, $"{request.FileName}: over the collection's quota", link.Id);
            await store.SaveAsync(ct);
            return Result<DepositResult>.Conflict($"The collection's quota is used up: {collection.Remaining ?? 0} bytes left, the file is {request.Size}.");
        }

        ArchiveAsset asset;
        if (existing is not null)
        {
            asset = existing;
            asset.Retry(now);
        }
        else
        {
            var (licenceVisibility, licenceOriginals) = LicenceDefaults.For(request.Licence);
            var visibility = VisibilityNames.TryParse(request.Visibility, out var asked) ? asked : licenceVisibility;
            visibility = LicenceDefaults.Narrower(visibility, collectionVisibility); // an agreement can only narrow
            var keywords = await mapper.MapAsync(MappingKinds.Keyword, request.Keywords, publication, ct);
            var terms = await mapper.MapAsync(MappingKinds.Term, request.Terms, publication, ct);
            var manifest = new ArchiveAsset.Manifest(request.FileName ?? "", request.ContentType ?? "", request.Size, sha, request.Licence, request.Credit,
                [.. (request.Texts ?? []).Select(t => new ArchiveAsset.Text(t.Language, t.Title, t.Description))], keywords, terms, request.Links ?? [],
                request.Language, request.SourceUnitPath, request.SourcePressId, request.DepositRule ?? "manual");
            try
            {
                asset = ArchiveAsset.Deposit(collection, request.SourceFileId ?? "", request.SourceVersion, manifest, visibility, request.AllowedTenants,
                    request.OriginalsOpen ?? licenceOriginals, caller.UserId ?? publication, now);
            }
            catch (DomainException e)
            {
                return Result<DepositResult>.Invalid(new ValidationError(e.Message));
            }
            store.Add(asset);
            if (mapper.Created > 0) log.Add(ActivityKinds.TermsMapped, collection.Id, asset.Id, $"{mapper.Created} new keywords or terms to confirm", link.Id);
        }
        log.Add(ActivityKinds.Deposited, collection.Id, asset.Id, $"{asset.FileName} v{asset.SourceVersion} ({asset.Size} bytes)", link.Id);

        if (!await store.TrySaveAsync(ct))
        {
            // Another deposit of the same file (or of the same new keyword) won the race: look again.
            var winner = await store.AssetByKeyAsync(collection.Id, asset.SourceFileId, asset.SourceVersion, asset.Sha256, ct);
            return winner is null
                ? Result<DepositResult>.Conflict("Another deposit changed the archive at the same moment; send this one again.")
                : new DepositResult(winner.Id, collection.Id, winner.State, true);
        }

        var started = await storage.StartImportAsync(request.Ticket, collection.FolderId!.Value, StoredName(asset), ct);
        if (!started.IsSuccess)
        {
            asset.Failed(string.Join("; ", started.Errors.DefaultIfEmpty("Storage refused the import.")), guard.Now);
            collection.Release(asset.Size, guard.Now);
            log.Add(ActivityKinds.ImportFailed, collection.Id, asset.Id, asset.Failure, link.Id);
            await store.SaveAsync(ct);
            return started.As<DepositResult>();
        }
        asset.SetImport(started.Value, guard.Now);
        await store.SaveAsync(ct);
        return new DepositResult(asset.Id, collection.Id, asset.State, false);
    }

    /// <summary>The collection's folder name in Storage: its name, made unique by the publication's tenant.</summary>
    private static string FolderName(Collection c) => c.Name == c.SourceTenantId ? c.Name : $"{c.Name} ({c.SourceTenantId})";

    /// <summary>The name the file gets in the collection: the asset id keeps two versions or two files of one name apart.</summary>
    private static string StoredName(ArchiveAsset a)
    {
        var name = a.FileName;
        var dot = name.LastIndexOf('.');
        var (stem, extension) = dot > 0 ? (name[..dot], name[dot..]) : (name, "");
        return $"{stem} [{a.Id:N}]{extension}";
    }
}
