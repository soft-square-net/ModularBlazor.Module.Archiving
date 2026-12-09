using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Archiving.Core.CentralAggregate;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Central;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Connector;

namespace soft.square.net.WebApi.Modules.Archiving.Web.Central;

/// <summary>Narrows who sees a file: the new visibility (owner, publications, organization), for publications the tenants, and why.</summary>
public sealed record NarrowRequest(string Visibility, IReadOnlyList<string>? AllowedTenants, string Reason);

public sealed record WithdrawRequest(string Reason);

public sealed record RenameRequest(string Name);

/// <summary>A curator's corrections: texts by language, credit, and the archive keys of the keywords and terms.</summary>
public sealed record CurateRequest(IReadOnlyList<DepositText>? Texts, string? Credit, IReadOnlyList<string>? Keywords, IReadOnlyList<string>? Terms);

/// <summary>GET /central/status: the archive's mode and what it holds.</summary>
public sealed class GetStatus : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder central) =>
        central.MapGet("/status", HandleAsync)
            .RequirePermission(ArchivingPermissions.View, ArchivingPermissions.Manage, ArchivingPermissions.CentralCurate, ArchivingPermissions.CentralManage)
            .WithName("Archiving_GetCentralStatus")
            .WithSummary("The archive's mode (Connector or Central) and, in Central mode, how many collections and files it holds.");

    private static async Task<Results<Ok<CentralStatus>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct) =>
        (await sender.Send(new GetStatusQuery(), ct)).ToOkResult();
}

/// <summary>POST /central/deposits: a publication deposits one file version (cross-tenant: the caller is another tenant's user).</summary>
public sealed class Deposit : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder central) =>
        central.MapPost("/deposits", HandleAsync)
            // The caller holds nothing in this tenant: the agreement (an Active link with archive.deposit) is the authorization.
            .RequireAuthorization()
            .CrossTenant(Agreement.ArchiveDeposit)
            .WithName("Archiving_Deposit")
            .WithSummary("Deposit one file version by its export ticket and manifest. A repeat of the same file version and content returns the asset that exists. The caller's tenant needs an Active agreement with archive.deposit.");

    private static async Task<Results<Ok<DepositResult>, ProblemHttpResult>> HandleAsync(DepositRequest request, ISender sender, CancellationToken ct) =>
        (await sender.Send(new DepositCommand(request), ct)).ToOkResult();
}

/// <summary>GET /central/catalog: search the catalogue, trimmed to what the caller may see.</summary>
public sealed class SearchCatalog : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder central) =>
        central.MapGet("/catalog", HandleAsync)
            .RequireAuthorization()
            .CrossTenant(Agreement.ArchiveRead)
            .WithName("Archiving_SearchCatalog")
            .WithSummary("Files in the central archive, newest deposit first. The central unit's staff see every collection; a publication (an Active agreement with archive.read) sees its own files and the others' that are open to it.");

    private static async Task<Results<Ok<AssetPage>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct, string? text = null, Guid? collection = null,
        string? licence = null, string? contentType = null, string? language = null, AssetState? state = null, int page = 1, int pageSize = 20) =>
        (await sender.Send(new SearchCatalogQuery(text, collection, licence, contentType, language, state, page, pageSize), ct)).ToOkResult();
}

/// <summary>GET /central/assets/{id}: one file with what the archive keeps about it.</summary>
public sealed class GetAsset : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder central) =>
        central.MapGet("/assets/{id:guid}", HandleAsync)
            .RequireAuthorization()
            .CrossTenant(Agreement.ArchiveRead)
            .WithName("Archiving_GetAsset")
            .WithSummary("A file in the central archive: its provenance, texts, keywords and terms, state, and whether the caller may download the original. An unfinished import is brought up to date first.");

    private static async Task<Results<Ok<AssetDetail>, ProblemHttpResult>> HandleAsync(Guid id, ISender sender, CancellationToken ct) =>
        (await sender.Send(new GetAssetQuery(id), ct)).ToOkResult();
}

/// <summary>PUT /central/assets/{id}: curators correct the descriptive part.</summary>
public sealed class CurateAsset : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder central) =>
        central.MapPut("/assets/{id:guid}", HandleAsync)
            .RequirePermission(ArchivingPermissions.CentralCurate, ArchivingPermissions.CentralManage)
            .WithName("Archiving_CurateAsset")
            .WithSummary("Correct a file's texts (by language), credit, keywords and terms (archive keys). Provenance and bytes never change.");

    private static async Task<Results<Ok<AssetDetail>, ProblemHttpResult>> HandleAsync(Guid id, CurateRequest request, ISender sender, CancellationToken ct) =>
        (await sender.Send(new CurateAssetCommand(id, request.Texts ?? [], request.Credit, request.Keywords ?? [], request.Terms ?? []), ct)).ToOkResult();
}

/// <summary>PUT /central/assets/{id}/visibility: the centre narrows who sees a file.</summary>
public sealed class NarrowAsset : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder central) =>
        central.MapPut("/assets/{id:guid}/visibility", HandleAsync)
            .RequirePermission(ArchivingPermissions.CentralManage)
            .WithName("Archiving_NarrowAsset")
            .WithSummary("Narrow who may see a file (never widen it: that is the owner's decision). The reason is logged.");

    private static async Task<Results<Ok<AssetDetail>, ProblemHttpResult>> HandleAsync(Guid id, NarrowRequest request, ISender sender, CancellationToken ct) =>
        (await sender.Send(new NarrowAssetCommand(id, request.Visibility, request.AllowedTenants, request.Reason), ct)).ToOkResult();
}

/// <summary>POST /central/assets/{id}/withdraw: take a file out of service.</summary>
public sealed class WithdrawAsset : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder central) =>
        central.MapPost("/assets/{id:guid}/withdraw", HandleAsync)
            .RequirePermission(ArchivingPermissions.CentralManage)
            .WithName("Archiving_WithdrawAsset")
            .WithSummary("Withdraw a file: kept, never served to anyone but its owner again. The reason is logged. Never a delete.");

    private static async Task<Results<Ok<AssetDetail>, ProblemHttpResult>> HandleAsync(Guid id, WithdrawRequest request, ISender sender, CancellationToken ct) =>
        (await sender.Send(new WithdrawAssetCommand(id, request.Reason), ct)).ToOkResult();
}

/// <summary>GET /central/agreements: the links that name this tenant.</summary>
public sealed class ListAgreements : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder central) =>
        central.MapGet("/agreements", HandleAsync)
            .RequirePermission(ArchivingPermissions.CentralManage, ArchivingPermissions.CentralCurate)
            .WithName("Archiving_ListAgreements")
            .WithSummary("The agreements with publications: Organization's links that name this tenant (state, capabilities, default visibility, collection quota) and the collection each opened.");

    private static async Task<Results<Ok<IReadOnlyList<AgreementDto>>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct) =>
        (await sender.Send(new ListAgreementsQuery(), ct)).ToOkResult();
}

/// <summary>GET /central/collections: the collections with their quota and use.</summary>
public sealed class ListCollections : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder central) =>
        central.MapGet("/collections", HandleAsync)
            .RequirePermission(ArchivingPermissions.CentralCurate, ArchivingPermissions.CentralManage)
            .WithName("Archiving_ListCollections")
            .WithSummary("One collection per depositing publication: its quota, what it uses, and its files by state.");

    private static async Task<Results<Ok<IReadOnlyList<CollectionDto>>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct) =>
        (await sender.Send(new ListCollectionsQuery(), ct)).ToOkResult();
}

/// <summary>PUT /central/collections/{id}: rename a collection.</summary>
public sealed class RenameCollection : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder central) =>
        central.MapPut("/collections/{id:guid}", HandleAsync)
            .RequirePermission(ArchivingPermissions.CentralManage)
            .WithName("Archiving_RenameCollection")
            .WithSummary("Rename a collection (its owner, quota and folder are not changed here).");

    private static async Task<Results<Ok<CollectionDto>, ProblemHttpResult>> HandleAsync(Guid id, RenameRequest request, ISender sender, CancellationToken ct) =>
        (await sender.Send(new RenameCollectionCommand(id, request.Name), ct)).ToOkResult();
}

/// <summary>POST /central/sync: bring the collections in line with the agreements and finish the imports.</summary>
public sealed class Sync : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder central) =>
        central.MapPost("/sync", HandleAsync)
            .RequirePermission(ArchivingPermissions.CentralManage)
            .WithName("Archiving_Sync")
            .WithSummary("Freeze the collections whose agreement is no longer Active, apply the agreements' default visibility and quota to the others, and ask Storage about every unfinished import.");

    private static async Task<Results<Ok<SyncResult>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct) =>
        (await sender.Send(new SyncCommand(), ct)).ToOkResult();
}

/// <summary>GET /central/activity: the activity log.</summary>
public sealed class ListActivity : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder central) =>
        central.MapGet("/activity", HandleAsync)
            .RequirePermission(ArchivingPermissions.CentralCurate, ArchivingPermissions.CentralManage)
            .WithName("Archiving_ListActivity")
            .WithSummary("The activity log, newest first: who (and from which publication, and acting for whom) did what to which file or collection.");

    private static async Task<Results<Ok<ActivityPage>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct, string? kind = null, Guid? collection = null,
        Guid? asset = null, string? tenant = null, int page = 1, int pageSize = 50) =>
        (await sender.Send(new ListActivityQuery(kind, collection, asset, tenant, page, pageSize), ct)).ToOkResult();
}

/// <summary>GET /central/mappings: the keywords and terms the archive mapped.</summary>
public sealed class ListMappings : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder central) =>
        central.MapGet("/mappings", HandleAsync)
            .RequirePermission(ArchivingPermissions.CentralCurate, ArchivingPermissions.CentralManage)
            .WithName("Archiving_ListMappings")
            .WithSummary("Keywords and terms mapped from the publications' own, new ones first (flagged for the archivists to confirm).");

    private static async Task<Results<Ok<MappingPage>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct, string? kind = null, bool? needsCuration = null,
        string? text = null, int page = 1, int pageSize = 50) =>
        (await sender.Send(new ListMappingsQuery(kind, needsCuration, text, page, pageSize), ct)).ToOkResult();
}

/// <summary>POST /central/mappings/{id}/confirm: the archivists checked a mapped keyword or term.</summary>
public sealed class ConfirmMapping : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder central) =>
        central.MapPost("/mappings/{id:guid}/confirm", HandleAsync)
            .RequirePermission(ArchivingPermissions.CentralCurate, ArchivingPermissions.CentralManage)
            .WithName("Archiving_ConfirmMapping")
            .WithSummary("Confirm a mapped keyword or term.");

    private static async Task<Results<Ok<MappingDto>, ProblemHttpResult>> HandleAsync(Guid id, ISender sender, CancellationToken ct) =>
        (await sender.Send(new ConfirmMappingCommand(id), ct)).ToOkResult();
}

/// <summary>GET /central/browse/collections: the collections a publication may browse.</summary>
public sealed class BrowseCollectionsCentral : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder central) =>
        central.MapGet("/browse/collections", HandleAsync)
            .RequireAuthorization()
            .CrossTenant(Agreement.ArchiveRead)
            .WithName("Archiving_BrowseCentralCollections")
            .WithSummary("The collections that hold at least one file open to the calling publication, each with how many (its own collection included).");

    private static async Task<Results<Ok<IReadOnlyList<BrowseCollection>>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct) =>
        (await sender.Send(new BrowseCollectionsCentralQuery(), ct)).ToOkResult();
}

/// <summary>POST /central/assets/{id}/download: a publication's download link.</summary>
public sealed class DownloadAssetCentral : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder central) =>
        central.MapPost("/assets/{id:guid}/download", HandleAsync)
            .RequireAuthorization()
            .CrossTenant(Agreement.ArchiveRead)
            .WithName("Archiving_DownloadAssetCentral")
            .WithSummary("A short-lived link to the original, only for a file open to the calling publication (an Active archive.read agreement). Logged with the user, their publication and the person acting.");

    private static async Task<Results<Ok<DownloadGrant>, ProblemHttpResult>> HandleAsync(Guid id, ISender sender, CancellationToken ct) =>
        (await sender.Send(new DownloadAssetCentralCommand(id), ct)).ToOkResult();
}

/// <summary>POST /central/assets/{id}/export-ticket: a ticket the calling publication's Storage can import.</summary>
public sealed class CopyTicketCentral : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder central) =>
        central.MapPost("/assets/{id:guid}/export-ticket", HandleAsync)
            .RequireAuthorization()
            .CrossTenant(Agreement.ArchiveRead)
            .WithName("Archiving_CopyTicketCentral")
            .WithSummary("A signed, expiring, single-use ticket for the file, redeemable by the calling publication only (Use in a post copies the file into its own Storage).");

    private static async Task<Results<Ok<CopyTicket>, ProblemHttpResult>> HandleAsync(Guid id, ISender sender, CancellationToken ct) =>
        (await sender.Send(new CopyTicketCentralCommand(id), ct)).ToOkResult();
}

/// <summary>POST /central/imports/legacy-manifest: register legacy files already in the archive's Storage.</summary>
public sealed class ImportLegacyManifest : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder central) =>
        central.MapPost("/imports/legacy-manifest", HandleAsync)
            .RequirePermission(ArchivingPermissions.CentralManage)
            .WithName("Archiving_ImportLegacyManifest")
            .WithSummary("Import a manifest of legacy files (a NAS, an old DAM) whose bytes are in this archive's Storage already: one Stored asset per item in a legacy collection. Repeats change nothing; dryRun=true checks only.");

    private static async Task<Results<Ok<LegacyImportResult>, ProblemHttpResult>> HandleAsync(LegacyManifest manifest, ISender sender, CancellationToken ct, bool dryRun = false) =>
        (await sender.Send(new ImportLegacyManifestCommand(manifest, dryRun), ct)).ToOkResult();
}
