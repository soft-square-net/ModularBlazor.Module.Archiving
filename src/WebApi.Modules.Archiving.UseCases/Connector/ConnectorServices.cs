using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Archiving.Core.CentralAggregate;
using soft.square.net.WebApi.Modules.Archiving.Core.ConnectorAggregate;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Central;

namespace soft.square.net.WebApi.Modules.Archiving.UseCases.Connector;

/// <summary>Messages the connector endpoints share.</summary>
public static class ConnectorMessages
{
    public const string NotConnector = "This tenant is the central archive itself: files are deposited and browsed from the publications.";
    public const string NotConfigured = "This publication has no central archive: set Archiving:CentralTenant and Archiving:ApiBaseUrl.";
    public const string Denied = "You do not have the right for this in the publication's archive connector.";
    public const string NoSuchFile = "That file does not exist, or you may not see it.";
    public const string NotAFile = "Only files are deposited (a folder is deposited by its files).";
    public const string NotReady = "The file is not ready to leave (still being scanned, or withdrawn).";
}

/// <summary>The mode switch, the settings and the clock, for every connector use case.</summary>
public sealed class ConnectorGuard(IOptions<ArchivingOptions> options, ICentralClient central, TimeProvider clock, ITenantContext? tenant = null)
{
    /// <summary>This tenant is a publication (not the archive tenant itself, see <see cref="ArchivingOptions.IsCentralFor"/>).</summary>
    public bool IsConnector => !Options.IsCentralFor(tenant?.TenantId);

    /// <summary>The mode this tenant runs in.</summary>
    public string Mode => IsConnector ? ArchivingModes.Connector : ArchivingModes.Central;

    public ArchivingOptions Options => options.Value;

    public DateTimeOffset Now => clock.GetUtcNow();

    /// <summary>The central archive's tenant, when configured.</summary>
    public string? CentralTenant => string.IsNullOrWhiteSpace(Options.CentralTenant) ? null : Options.CentralTenant.Trim();

    public bool ServiceClientConfigured => !string.IsNullOrWhiteSpace(Options.ServiceAuthority) && !string.IsNullOrWhiteSpace(Options.ServiceClientId)
                                           && !string.IsNullOrWhiteSpace(Options.ServiceClientSecret);

    /// <summary>NotFound in the central archive's own tenant (the connector routes do not exist there).</summary>
    public Result? NotConnector() => IsConnector ? null : Result.NotFound(ConnectorMessages.NotConnector);

    /// <summary>Unavailable until the central archive is set (a publication without one just has nothing to deposit to).</summary>
    public Result? NotConfigured() => central.Configured ? null : Result.Unavailable(ConnectorMessages.NotConfigured);

    /// <summary>The mode and the settings checks, in order.</summary>
    public Result? Unusable() => NotConnector() ?? NotConfigured();
}

/// <summary>Who is calling the connector: a user of this publication. What they may do is their own permissions here (<c>archiving.deposit</c>, <c>.browse</c>, <c>.download</c>, <c>.collection.manage</c>). Scoped.</summary>
public sealed class ConnectorCaller(ITenantContext tenant, IAccessScopes scopes, IHttpContextAccessor http)
{
    public string Tenant => tenant.TenantId ?? "";

    public string? UserId => scopes.UserId;

    /// <summary>The person really acting when the user is impersonated (downloads while acting are allowed, and recorded with this person: D17a).</summary>
    public string? ActingUserId => scopes.ActorId;

    public string? RequestId => http.HttpContext?.Request.Headers["X-Request-Id"].ToString() is { Length: > 0 } id ? id : null;

    public Task<bool> HoldsAsync(string permission, CancellationToken ct) => scopes.HasPermissionAsync(permission, ct);

    public async Task<bool> HoldsAnyAsync(CancellationToken ct, params string[] permissions)
    {
        foreach (var permission in permissions)
            if (await HoldsAsync(permission, ct)) return true;
        return false;
    }
}

/// <summary>The publication's own log (who in this publication deposited, took or used what from the centre).</summary>
public sealed class ConnectorLogger(IConnectorStore store, ConnectorCaller caller, TimeProvider clock)
{
    public void Add(string kind, Guid? assetId, string? detail) =>
        store.Add(ConnectorLog.Record(kind, caller.UserId, caller.ActingUserId, assetId, detail, clock.GetUtcNow()));

    public void AddSystem(string kind, Guid? assetId, string? detail) =>
        store.Add(ConnectorLog.Record(kind, null, null, assetId, detail, clock.GetUtcNow()));
}

/// <summary>What a person asked for in a deposit, beyond the defaults from Media and the licence.</summary>
public sealed record DepositOverrides(string? Licence = null, string? Visibility = null, IReadOnlyList<string>? AllowedTenants = null, bool? OriginalsOpen = null)
{
    public static DepositOverrides None { get; } = new();
}

/// <summary>
/// Queues and sends deposits. <see cref="QueueAsync"/> makes the publication's record of a file version (one per file and
/// version: a second queue finds it); <see cref="SendAsync"/> builds the manifest (the file, Media's texts, rights and
/// keywords), asks the publication's Storage for an export ticket for the centre, and calls the centre. The centre decides
/// (agreement, quota, licence); what it cannot do now (no sign-in it accepts, unreachable) leaves the deposit waiting,
/// what it refuses for good is recorded as refused with its reason. Nothing is deposited twice: the centre treats a repeat
/// of the same file version and content as the asset it already has.
/// </summary>
public sealed class DepositService(IConnectorStore store, IOwnStorage storage, IMediaReader media, ICentralClient central, ConnectorGuard guard, ConnectorCaller caller)
{
    /// <summary>The deposit of this file version: the one that exists, or a new pending one (staged, not saved).</summary>
    public async Task<(SentDeposit Deposit, bool IsNew)> QueueAsync(Guid fileId, int version, string fileName, string rule, int? postId, string requestedBy, CancellationToken ct)
    {
        var key = fileId.ToString("D");
        if (await store.SentAsync(key, version, ct) is { } existing) return (existing, false);
        var made = SentDeposit.Queue(key, version, fileName, rule, postId, requestedBy, guard.Now);
        store.Add(made);
        return (made, true);
    }

    /// <summary>Sends one deposit (staged changes only: the caller saves).</summary>
    public async Task<SentDeposit> SendAsync(SentDeposit deposit, CentralAuth auth, DepositOverrides overrides, CancellationToken ct)
    {
        if (deposit.State is SentState.Sent or SentState.Stored) return deposit;
        var now = guard.Now;
        if (guard.CentralTenant is not { } centre || !central.Configured)
        {
            deposit.Waiting(ConnectorMessages.NotConfigured, now);
            return deposit;
        }
        if (!Guid.TryParse(deposit.SourceFileId, out var fileId))
        {
            deposit.Refuse("The deposit does not name a file.", now);
            return deposit;
        }

        var file = await storage.ItemAsync(fileId, auth, ct);
        if (!file.IsSuccess) return Failed(deposit, file, now);
        if (file.Value.IsFolder) { deposit.Refuse(ConnectorMessages.NotAFile, now); return deposit; }
        if (!file.Value.Clean || file.Value.Withdrawn) { deposit.Waiting(ConnectorMessages.NotReady, now); return deposit; }
        if (deposit.SourceVersion > file.Value.CurrentVersion) { deposit.Refuse($"'{file.Value.Name}' has no version {deposit.SourceVersion}.", now); return deposit; }

        var meta = await media.ReadAsync(fileId, auth, ct);
        var ticket = await storage.ExportTicketAsync(fileId, deposit.SourceVersion, centre, auth, ct);
        if (!ticket.IsSuccess) return Failed(deposit, ticket, now);

        var licence = overrides.Licence ?? meta?.Licence;
        var request = new DepositRequest(deposit.SourceFileId, deposit.SourceVersion, ticket.Value.Sha256, ticket.Value.Size, ticket.Value.FileName,
            ticket.Value.ContentType ?? file.Value.ContentType, ticket.Value.Ticket, licence, meta?.Credit ?? meta?.Holder, overrides.Visibility, overrides.AllowedTenants,
            overrides.OriginalsOpen, meta?.Texts, meta?.Keywords, null, null, null, null, null, deposit.Rule, null);
        var answer = await central.DepositAsync(request, auth, ct);
        if (!answer.IsSuccess) return Failed(deposit, answer, now);

        deposit.Accepted(answer.Value.AssetId, answer.Value.CollectionId, answer.Value.State == AssetState.Stored, ticket.Value.Sha256, ticket.Value.Size,
            ticket.Value.FileName, now);
        return deposit;
    }

    /// <summary>What a failed step means for the deposit: a refusal (a person must act) or waiting (try again later).</summary>
    private static SentDeposit Failed(SentDeposit deposit, Ardalis.Result.IResult result, DateTimeOffset now)
    {
        var reason = string.Join(" ", result.Errors.Concat(result.ValidationErrors.Select(v => v.ErrorMessage)).DefaultIfEmpty("The central archive did not accept the file."));
        switch (result.Status)
        {
            case ResultStatus.Forbidden or ResultStatus.Invalid or ResultStatus.Conflict or ResultStatus.NotFound:
                deposit.Refuse(reason, now);
                break;
            default:
                deposit.Waiting(reason, now);
                break;
        }
        return deposit;
    }
}
