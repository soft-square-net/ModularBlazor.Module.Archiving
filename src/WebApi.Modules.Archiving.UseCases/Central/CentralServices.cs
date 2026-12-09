using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Archiving.Core.CentralAggregate;

namespace soft.square.net.WebApi.Modules.Archiving.UseCases.Central;

/// <summary>
/// Who is calling, as the central archive needs to know: a user of this (the archive) tenant, or a user of another
/// publication of the deployment (a cross-tenant call, accepted by the host only on an endpoint marked
/// <c>CrossTenant</c> and only when the deployment grants it). A cross-tenant caller holds no permission here: what it may
/// do comes from its agreement (<see cref="AgreementResolver"/>). Scoped.
/// </summary>
public sealed class ArchiveCaller(ITenantContext tenant, IAccessScopes scopes, IHttpContextAccessor http)
{
    /// <summary>The archive's own tenant.</summary>
    public string ArchiveTenant => tenant.TenantId ?? "";

    /// <summary>The caller comes from another publication.</summary>
    public bool IsCrossTenant => tenant.IsCrossTenant;

    /// <summary>The caller's tenant: the publication it comes from, or the archive's own for its staff.</summary>
    public string CallerTenant => tenant.CallerTenantId ?? ArchiveTenant;

    public string? UserId => scopes.UserId;

    /// <summary>The person really acting when the user is impersonated.</summary>
    public string? ActingUserId => scopes.ActorId;

    /// <summary>The caller's own request id (a connector sends one), for the activity log.</summary>
    public string? RequestId => http.HttpContext?.Request.Headers["X-Request-Id"].ToString() is { Length: > 0 } id ? id
        : http.HttpContext?.Request.Headers["X-Correlation-Id"].ToString() is { Length: > 0 } correlation ? correlation : null;

    /// <summary>The caller holds <paramref name="permission"/> in the archive tenant (never true for a cross-tenant caller).</summary>
    public async Task<bool> HoldsAsync(string permission, CancellationToken ct) =>
        !IsCrossTenant && await scopes.HasPermissionAsync(permission, ct);

    public async Task<bool> HoldsAnyAsync(CancellationToken ct, params string[] permissions)
    {
        foreach (var permission in permissions)
            if (await HoldsAsync(permission, ct)) return true;
        return false;
    }

    public ActivityEntry.Who Who(Guid? agreementId = null) => new(UserId, CallerTenant, ActingUserId, agreementId, RequestId);
}

/// <summary>Messages the central endpoints share.</summary>
public static class CentralMessages
{
    public const string NotCentral = "This tenant is not the organization's central archive (set Archiving:Mode to Central in the archive's tenant).";
    public const string Denied = "You do not have the right for this in the central archive.";
    public const string NoAgreement = "No active agreement between this publication and the central archive allows this.";
    public const string AgreementsUnreadable = "The agreements could not be read from Organization; try again shortly.";
    public const string NoSuchAsset = "The central archive has no such file.";
    public const string NoSuchCollection = "The central archive has no such collection.";
}

/// <summary>The mode switch and the clock, for every central use case.</summary>
public sealed class CentralGuard(IOptions<ArchivingOptions> options, TimeProvider clock, ITenantContext? tenant = null)
{
    public bool IsCentral => options.Value.IsCentralFor(tenant?.TenantId);

    public DateTimeOffset Now => clock.GetUtcNow();

    public ArchivingOptions Options => options.Value;

    /// <summary>NotFound unless this is the central archive (the central routes do not exist in a publication's tenant).</summary>
    public Result? NotCentral() => IsCentral ? null : Result.NotFound(CentralMessages.NotCentral);
}

/// <summary>
/// The agreements of this archive: the links of its tenant that name a publication, read from Organization's replica
/// (A4: capabilities <c>archive.deposit</c> and <c>archive.read</c>, with the default visibility and the collection quota).
/// A link allows something only while it is Active. When Organization cannot be read nothing is allowed and the caller is
/// told to try again: a guess could open a revoked agreement.
/// </summary>
public sealed class AgreementResolver(IAgreementSource source, ArchiveCaller caller)
{
    public async Task<IReadOnlyList<Agreement>?> AllAsync(CancellationToken ct)
    {
        var links = await source.ListAsync(ct);
        return links?.Where(l => string.Equals(l.ToTenant, caller.ArchiveTenant, StringComparison.OrdinalIgnoreCase)
                                 && !string.Equals(l.FromTenant, caller.ArchiveTenant, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    /// <summary>The Active agreement that lets <paramref name="publication"/> use <paramref name="capability"/> (the latest decided when several do).</summary>
    public async Task<Result<Agreement>> ForAsync(string publication, string capability, CancellationToken ct)
    {
        var all = await AllAsync(ct);
        if (all is null) return Result<Agreement>.Unavailable(CentralMessages.AgreementsUnreadable);
        var found = all.Where(l => string.Equals(l.FromTenant, publication, StringComparison.OrdinalIgnoreCase) && l.Allows(capability))
            .OrderByDescending(l => l.DecidedAt ?? l.RequestedAt).FirstOrDefault();
        return found is null ? Result<Agreement>.Forbidden(CentralMessages.NoAgreement) : found;
    }
}

/// <summary>Writes the activity log: every line names the caller as the archive learned it.</summary>
public sealed class ActivityLog(ICentralStore store, ArchiveCaller caller, TimeProvider clock)
{
    public void Add(string kind, Guid? collectionId, Guid? assetId, string? detail = null, Guid? agreementId = null) =>
        store.Add(ActivityEntry.Record(kind, caller.Who(agreementId), collectionId, assetId, detail, clock.GetUtcNow()));

    /// <summary>A line made by the system (a sync), not by a caller.</summary>
    public void AddSystem(string kind, Guid? collectionId, Guid? assetId, string? detail = null, Guid? agreementId = null) =>
        store.Add(ActivityEntry.Record(kind, new ActivityEntry.Who(null, null, null, agreementId, null), collectionId, assetId, detail, clock.GetUtcNow()));
}

/// <summary>
/// Maps a publication's keywords and taxonomy terms to the archive's: a keyword by a <c>sameAs</c> URL the archive already
/// knows, then by normalized name and language, otherwise a new key flagged for the archivists; a term by name and language.
/// One mapping per concept, whoever sends it.
/// </summary>
public sealed class TermMapper(ICentralStore store, TimeProvider clock)
{
    private readonly List<TermMapping> _staged = [];

    /// <summary>The archive keys of the named concepts (each once, in order); new mappings are staged on the store, not saved.</summary>
    public async Task<IReadOnlyList<string>> MapAsync(string kind, IEnumerable<NamedConcept>? concepts, string sourceTenant, CancellationToken ct)
    {
        var keys = new List<string>();
        foreach (var concept in (concepts ?? []).Where(c => !string.IsNullOrWhiteSpace(c.Name)).Take(100))
        {
            var language = string.IsNullOrWhiteSpace(concept.Language) ? "und" : concept.Language.Trim().ToLowerInvariant();
            var nameKey = TermMapping.NameKeyOf(concept.Name);
            var sameAs = kind == MappingKinds.Keyword ? TermMapping.NormalizeSameAs(concept.SameAs) : [];
            var mapping = _staged.FirstOrDefault(m => Matches(m, kind, sameAs, nameKey, language))
                          ?? await store.FindMappingAsync(kind, sameAs, nameKey, language, ct);
            if (mapping is null)
            {
                mapping = TermMapping.Create(new TermMapping.Named(kind, concept.Name, language, sameAs), sourceTenant, clock.GetUtcNow());
                _staged.Add(mapping);
                store.Add(mapping);
            }
            else mapping.Learn(sameAs, sourceTenant);
            if (!keys.Contains(mapping.ArchiveKey, StringComparer.Ordinal)) keys.Add(mapping.ArchiveKey);
        }
        return keys;
    }

    public int Created => _staged.Count;

    private static bool Matches(TermMapping m, string kind, IReadOnlyList<string> sameAs, string nameKey, string language) =>
        m.Kind == kind && (sameAs.Any(u => m.SameAsList.Contains(u, StringComparer.Ordinal)) || (m.NameKey == nameKey && m.Language == language));
}

/// <summary>
/// Finishes the imports Storage runs: an asset whose import completed (with the size and SHA-256 the manifest promised) is
/// <c>Stored</c>; one that failed, or was never started, gives its bytes back to the collection's quota. Run on a read of
/// the asset and by the staff's sync; it changes only what is not final.
/// </summary>
public sealed class ImportSync(ICentralStore store, IArchiveStorage storage, ActivityLog log, CentralGuard guard)
{
    /// <summary>Brings one asset up to date; true when it changed.</summary>
    public async Task<bool> RefreshAsync(ArchiveAsset asset, CancellationToken ct)
    {
        if (asset.State != AssetState.Importing) return false;
        var now = guard.Now;
        var collection = await store.CollectionAsync(asset.CollectionId, ct);
        if (asset.ImportId is not { } importId)
        {
            if (now - asset.DepositedAt < TimeSpan.FromMinutes(guard.Options.ImportStartGraceMinutes)) return false;
            Fail(asset, collection, "The import never started.", now);
            return true;
        }

        var state = await storage.ImportAsync(importId, ct);
        if (state is null) return false; // Storage cannot be reached: look again later
        switch (state.Phase)
        {
            case ImportPhase.Completed when state.ItemId is { } item:
                if (state.Size != asset.Size || !string.Equals(state.Sha256, asset.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    Fail(asset, collection, "The file Storage copied does not match the deposit's size and SHA-256.", now);
                    return true;
                }
                asset.Stored(item, now);
                log.AddSystem(ActivityKinds.Stored, asset.CollectionId, asset.Id, asset.FileName);
                return true;
            case ImportPhase.Failed:
                Fail(asset, collection, state.Error ?? "Storage could not import the file.", now);
                return true;
            default:
                return false;
        }
    }

    private void Fail(ArchiveAsset asset, Collection? collection, string reason, DateTimeOffset now)
    {
        asset.Failed(reason, now);
        collection?.Release(asset.Size, now);
        log.AddSystem(ActivityKinds.ImportFailed, asset.CollectionId, asset.Id, reason);
    }
}
