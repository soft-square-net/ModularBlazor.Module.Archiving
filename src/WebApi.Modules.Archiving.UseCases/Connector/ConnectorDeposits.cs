using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Modules.Archiving.Core.CentralAggregate;
using soft.square.net.WebApi.Modules.Archiving.Core.ConnectorAggregate;

namespace soft.square.net.WebApi.Modules.Archiving.UseCases.Connector;

/// <summary>
/// What the connector says about itself and what the caller may do: the mode, whether the central archive is set, the
/// deposits by state and the copies waiting for the owner. Any archiving permission may read it (the pages ask it first).
/// </summary>
public sealed record GetConnectorStatusQuery : IQuery<Result<ConnectorStatus>>;

public sealed class GetConnectorStatusHandler(IConnectorStore store, ConnectorGuard guard, ConnectorCaller caller, ICentralClient central)
    : IQueryHandler<GetConnectorStatusQuery, Result<ConnectorStatus>>
{
    public async ValueTask<Result<ConnectorStatus>> Handle(GetConnectorStatusQuery query, CancellationToken ct)
    {
        var mode = guard.Mode;
        if (!guard.IsConnector) return new ConnectorStatus(mode, false, false, null, false, 0, 0, 0, 0, 0, false, false, false, false);
        var counts = await store.SentCountsAsync(ct);
        var flagged = (await store.CopiesAsync(flaggedOnly: true, 200, ct)).Count;
        return new ConnectorStatus(mode, true, central.Configured, guard.CentralTenant, guard.ServiceClientConfigured, counts.GetValueOrDefault(SentState.Pending),
            counts.GetValueOrDefault(SentState.Sent), counts.GetValueOrDefault(SentState.Stored), counts.GetValueOrDefault(SentState.Refused), flagged,
            await caller.HoldsAsync(ArchivingPermissions.Deposit, ct), await caller.HoldsAsync(ArchivingPermissions.Browse, ct),
            await caller.HoldsAsync(ArchivingPermissions.Download, ct), await caller.HoldsAsync(ArchivingPermissions.CollectionManage, ct));
    }
}

/// <summary>
/// Deposits files by hand (the Explorer's "Deposit to central archive…", <c>archiving.deposit</c>): the files (a folder
/// stands for its files), now, with the caller's own rights on them. Each file version is queued, sent and recorded; the
/// answer says per file what happened. Overrides (licence, visibility, who may see it) apply to every file of the request.
/// </summary>
public sealed record DepositFilesCommand(DepositFilesRequest Request) : ICommand<Result<DepositFilesResult>>;

public sealed class DepositFilesHandler(IConnectorStore store, IOwnStorage storage, DepositService deposits, ConnectorGuard guard, ConnectorCaller caller, ConnectorLogger log,
    IOptions<ArchivingOptions> options) : ICommandHandler<DepositFilesCommand, Result<DepositFilesResult>>
{
    public async ValueTask<Result<DepositFilesResult>> Handle(DepositFilesCommand command, CancellationToken ct)
    {
        if (guard.Unusable() is { } unusable) return unusable.As<DepositFilesResult>();
        if (!await caller.HoldsAsync(ArchivingPermissions.Deposit, ct)) return Result<DepositFilesResult>.Forbidden(ConnectorMessages.Denied);
        var request = command.Request;
        if (request.Files is not { Count: > 0 }) return Result<DepositFilesResult>.Invalid(new ValidationError("Choose at least one file."));

        if (!string.IsNullOrWhiteSpace(request.Visibility) && !VisibilityNames.TryParse(request.Visibility, out _))
            return Result<DepositFilesResult>.Invalid(new ValidationError("Visibility is owner, publications or organization."));

        // A folder stands for its files; a file for itself (the version asked, else the current one).
        var targets = new List<(OwnFile File, int Version)>();
        var seen = new HashSet<(Guid, int)>();
        var outcomes = new List<DepositOutcome>();
        foreach (var reference in request.Files.Take(options.Value.MaxFolderFiles))
        {
            var item = await storage.ItemAsync(reference.FileId, CentralAuth.Caller, ct);
            if (!item.IsSuccess)
            {
                outcomes.Add(new DepositOutcome(reference.FileId.ToString("D"), reference.FileId.ToString("D"), reference.Version ?? 0, nameof(SentState.Refused), ConnectorMessages.NoSuchFile, null));
                continue;
            }
            if (item.Value.IsFolder)
            {
                var inside = await storage.FilesInAsync(item.Value.Id, options.Value.MaxFolderFiles, CentralAuth.Caller, ct);
                if (!inside.IsSuccess) { outcomes.Add(new DepositOutcome(item.Value.Id.ToString("D"), item.Value.Name, 0, nameof(SentState.Refused), string.Join(" ", inside.Errors), null)); continue; }
                foreach (var f in inside.Value) if (seen.Add((f.Id, f.CurrentVersion))) targets.Add((f, f.CurrentVersion));
            }
            else
            {
                var version = reference.Version ?? item.Value.CurrentVersion;
                if (seen.Add((item.Value.Id, version))) targets.Add((item.Value, version));
            }
        }

        var overrides = new DepositOverrides(string.IsNullOrWhiteSpace(request.Licence) ? null : request.Licence.Trim(), request.Visibility, request.AllowedTenants, request.OriginalsOpen);
        foreach (var (file, version) in targets.Take(options.Value.MaxFolderFiles))
        {
            var (deposit, _) = await deposits.QueueAsync(file.Id, version, file.Name, DepositRules.Manual, null, caller.UserId ?? "unknown", ct);
            if (deposit.State == SentState.Refused) deposit.Requeue(guard.Now); // asked again by a person: try again
            await deposits.SendAsync(deposit, CentralAuth.Caller, overrides, ct);
            if (deposit.State is SentState.Sent or SentState.Stored) log.Add(ConnectorKinds.Deposited, deposit.AssetId, $"{deposit.FileName} v{deposit.SourceVersion}");
            outcomes.Add(Outcome(deposit));
        }
        if (!await store.TrySaveAsync(ct))
        {
            // Another request queued the same file version meanwhile: its deposit stands; ours is dropped, tell the person to look again.
            return Result<DepositFilesResult>.Conflict("Another request deposited one of these files at the same moment; check the Deposits page.");
        }
        return Summary(outcomes);
    }

    internal static DepositOutcome Outcome(SentDeposit d) => new(d.SourceFileId, d.FileName, d.SourceVersion, d.State.ToString(), d.LastError, d.AssetId);

    internal static DepositFilesResult Summary(List<DepositOutcome> outcomes) => new(outcomes,
        outcomes.Count(o => o.State is nameof(SentState.Sent) or nameof(SentState.Stored)), outcomes.Count(o => o.State == nameof(SentState.Pending)),
        outcomes.Count(o => o.State == nameof(SentState.Refused)));
}

/// <summary>
/// "Send now" (<c>archiving.deposit</c>): tries the deposits that are waiting (queued by a rule while nobody was signed in, or
/// that could not be sent), with the caller's own sign-in; <see cref="IncludeRefused"/> tries the refused ones again as well.
/// At most <see cref="Take"/> a time.
/// </summary>
public sealed record SendPendingCommand(bool IncludeRefused = false, int Take = 20) : ICommand<Result<DepositFilesResult>>;

public sealed class SendPendingHandler(PendingSender sender, ConnectorGuard guard, ConnectorCaller caller)
    : ICommandHandler<SendPendingCommand, Result<DepositFilesResult>>
{
    public async ValueTask<Result<DepositFilesResult>> Handle(SendPendingCommand command, CancellationToken ct)
    {
        if (guard.Unusable() is { } unusable) return unusable.As<DepositFilesResult>();
        if (!await caller.HoldsAsync(ArchivingPermissions.Deposit, ct)) return Result<DepositFilesResult>.Forbidden(ConnectorMessages.Denied);
        return DepositFilesHandler.Summary(await sender.SendAsync(CentralAuth.Caller, command.IncludeRefused, command.Take, ct));
    }
}

/// <summary>
/// Sends the deposits that are waiting, with the given sign-in: the signed-in user's (the staff's "Send now") or the module's service
/// client (the background worker). Saves. A deposit the centre refuses or that cannot go yet stays for the next try.
/// </summary>
public sealed class PendingSender(IConnectorStore store, DepositService deposits, ConnectorGuard guard, ConnectorLogger log)
{
    public async Task<List<DepositOutcome>> SendAsync(CentralAuth auth, bool includeRefused, int take, CancellationToken ct)
    {
        take = Math.Clamp(take, 1, 100);
        var due = new List<SentDeposit>(await store.PendingAsync(take, ct));
        if (includeRefused && due.Count < take)
        {
            var (refused, _) = await store.SentAsync(new DepositFilter(SentState.Refused, 0, take - due.Count), ct);
            foreach (var r in refused) { r.Requeue(guard.Now); due.Add(r); }
        }
        var outcomes = new List<DepositOutcome>();
        foreach (var deposit in due)
        {
            await deposits.SendAsync(deposit, auth, DepositOverrides.None, ct);
            if (deposit.State is SentState.Sent or SentState.Stored) log.Add(ConnectorKinds.Deposited, deposit.AssetId, $"{deposit.FileName} v{deposit.SourceVersion}");
            outcomes.Add(DepositFilesHandler.Outcome(deposit));
        }
        await store.SaveAsync(ct);
        return outcomes;
    }
}

/// <summary>The publication's deposits, newest first, by state (<c>archiving.deposit</c>, <c>.browse</c> or <c>.collection.manage</c>).</summary>
public sealed record ListDepositsQuery(SentState? State, int Page = 1, int PageSize = 50) : IQuery<Result<SentDepositPage>>;

public sealed class ListDepositsHandler(IConnectorStore store, ConnectorGuard guard, ConnectorCaller caller, IOptions<ArchivingOptions> options)
    : IQueryHandler<ListDepositsQuery, Result<SentDepositPage>>
{
    public async ValueTask<Result<SentDepositPage>> Handle(ListDepositsQuery query, CancellationToken ct)
    {
        if (guard.NotConnector() is { } notConnector) return notConnector.As<SentDepositPage>();
        if (!await caller.HoldsAnyAsync(ct, ArchivingPermissions.Deposit, ArchivingPermissions.Browse, ArchivingPermissions.CollectionManage))
            return Result<SentDepositPage>.Forbidden(ConnectorMessages.Denied);
        var page = Math.Max(1, query.Page);
        var size = Math.Clamp(query.PageSize, 1, Math.Max(1, options.Value.MaxPageSize));
        var (deposits, total) = await store.SentAsync(new DepositFilter(query.State, (page - 1) * size, size), ct);
        return new SentDepositPage([.. deposits.Select(SentDepositDto.From)], total, page, size);
    }
}

/// <summary>
/// Where these files stand with the central archive (the Explorer's "archived centrally" badge): per file, its latest
/// deposited version and that deposit's state; files never deposited are not listed.
/// </summary>
public sealed record GetDepositStatusQuery(IReadOnlyList<Guid> FileIds) : IQuery<Result<IReadOnlyList<FileDepositStatus>>>;

public sealed class GetDepositStatusHandler(IConnectorStore store, ConnectorGuard guard, ConnectorCaller caller)
    : IQueryHandler<GetDepositStatusQuery, Result<IReadOnlyList<FileDepositStatus>>>
{
    public const int MaxFiles = 200;

    public async ValueTask<Result<IReadOnlyList<FileDepositStatus>>> Handle(GetDepositStatusQuery query, CancellationToken ct)
    {
        if (guard.NotConnector() is { } notConnector) return notConnector.As<IReadOnlyList<FileDepositStatus>>();
        if (!await caller.HoldsAnyAsync(ct, ArchivingPermissions.Deposit, ArchivingPermissions.Browse, ArchivingPermissions.CollectionManage))
            return Result<IReadOnlyList<FileDepositStatus>>.Forbidden(ConnectorMessages.Denied);
        var ids = (query.FileIds ?? []).Distinct().Take(MaxFiles).Select(g => g.ToString("D")).ToList();
        if (ids.Count == 0) return Result<IReadOnlyList<FileDepositStatus>>.Success([]);
        var latest = (await store.SentOfFilesAsync(ids, ct)).GroupBy(d => d.SourceFileId).Select(g => g.OrderByDescending(d => d.SourceVersion).First());
        return Result<IReadOnlyList<FileDepositStatus>>.Success([.. latest.Select(d => new FileDepositStatus(d.SourceFileId, d.SourceVersion, d.State.ToString(), d.AssetId, d.LastError))]);
    }
}

/// <summary>The publication's own log: who deposited, took or used what, newest first (<c>archiving.collection.manage</c>).</summary>
public sealed record GetConnectorLogQuery(int Page = 1, int PageSize = 50) : IQuery<Result<ConnectorLogPage>>;

public sealed class GetConnectorLogHandler(IConnectorStore store, ConnectorGuard guard, ConnectorCaller caller, IOptions<ArchivingOptions> options)
    : IQueryHandler<GetConnectorLogQuery, Result<ConnectorLogPage>>
{
    public async ValueTask<Result<ConnectorLogPage>> Handle(GetConnectorLogQuery query, CancellationToken ct)
    {
        if (guard.NotConnector() is { } notConnector) return notConnector.As<ConnectorLogPage>();
        if (!await caller.HoldsAsync(ArchivingPermissions.CollectionManage, ct)) return Result<ConnectorLogPage>.Forbidden(ConnectorMessages.Denied);
        var page = Math.Max(1, query.Page);
        var size = Math.Clamp(query.PageSize, 1, Math.Max(1, options.Value.MaxPageSize));
        var (entries, total) = await store.LogAsync((page - 1) * size, size, ct);
        return new ConnectorLogPage([.. entries.Select(ConnectorLogDto.From)], total, page, size);
    }
}
