using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Messaging;
using soft.square.net.WebApi.Modules.Archiving.Core.ConnectorAggregate;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Events;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Retention;

namespace soft.square.net.WebApi.Modules.Archiving.UseCases.Connector;

/// <summary>
/// What the deposit rules do when something happens. A rule only <em>queues</em> file versions (once each: the queue is the
/// publication's own record, one row per file version); sending then goes to the centre with the module's service client when
/// one is set (<c>Archiving:ServiceClientId</c> and the host's <c>ServiceClientSecret</c>). Whatever the centre does not take
/// now stays pending, with the reason, until someone presses "Send now" on the Deposits page.
/// </summary>
public sealed class RuleDeposits(IConnectorStore store, IOwnStorage storage, IMediaReader media, DepositService deposits, ConnectorGuard guard, IOptions<ArchivingOptions> options,
    ILogger<RuleDeposits> log)
{
    private const string System = "system";

    /// <summary>A post went live (or was republished): the file versions it pins, under the on-publish rule.</summary>
    public async Task OnPostLiveAsync(PostPublicationData post, CancellationToken ct)
    {
        if (!Active()) return;
        var rule = (await ListRulesHandler.EffectiveAsync(store, ct)).FirstOrDefault(r => r.Kind == DepositRules.OnPublish) ?? RuleDto.Default;
        if (!rule.Enabled) return;
        if (rule.PostKinds.Count > 0 && !rule.PostKinds.Contains(post.PostKind, StringComparer.OrdinalIgnoreCase)) return;

        var pinned = await storage.PinnedByPostAsync(post.PostId, ct);
        if (pinned is null)
        {
            log.LogWarning("Archiving: Storage did not say which files post {PostId} pins; nothing is deposited for this event.", post.PostId);
            return;
        }
        var queued = new List<SentDeposit>();
        foreach (var file in pinned.GroupBy(p => (p.FileId, p.Version)).Select(g => g.Key))
        {
            var item = await storage.ItemAsync(file.FileId, CentralAuth.Service, ct);
            if (!item.IsSuccess) { LogUnreadable(file.FileId, item.Status.ToString()); continue; }
            if (item.Value.IsFolder) continue;
            var version = file.Version ?? item.Value.CurrentVersion;
            if (!await AllowedAsync(rule, item.Value, ct)) continue;
            var (deposit, isNew) = await deposits.QueueAsync(file.FileId, version, item.Value.Name, DepositRules.OnPublish, post.PostId, System, ct);
            if (isNew || deposit.State == SentState.Pending) queued.Add(deposit);
        }
        await SendAsync(queued, ct);
    }

    /// <summary>A file was created (its first version) or got a new version: the folder rules that watch a folder above it. Both take the same path.</summary>
    public async Task OnFileAddedAsync(StorageFileData data, CancellationToken ct)
    {
        if (!Active() || !string.Equals(data.Kind, "File", StringComparison.OrdinalIgnoreCase) || data.FileVersion is not { } version) return;
        var rules = (await store.RulesAsync(ct)).Where(r => r.Kind == DepositRules.Folder && r.Enabled && r.FolderId is not null).ToList();
        if (rules.Count == 0) return;
        var item = await storage.ItemAsync(data.ItemId, CentralAuth.Service, ct);
        if (!item.IsSuccess) { LogUnreadable(data.ItemId, item.Status.ToString()); return; }
        if (item.Value.IsFolder) return;
        var queued = new List<SentDeposit>();
        foreach (var rule in rules)
        {
            if (!item.Value.Ancestors.Contains(rule.FolderId!.Value)) continue;
            if (!await AllowedAsync(RuleDto.From(rule), item.Value, ct)) continue;
            var (deposit, isNew) = await deposits.QueueAsync(data.ItemId, version, item.Value.Name, DepositRules.Folder, null, System, ct);
            if (isNew || deposit.State == SentState.Pending) queued.Add(deposit);
            break; // one deposit per file version, whichever rule saw it first
        }
        await SendAsync(queued, ct);
    }

    private bool Active() => guard.IsConnector && guard.CentralTenant is not null;

    /// <summary>
    /// A rule cannot queue a file it cannot read, and the queue is what "Send now" finds, so nothing is left to send. The usual cause is that the
    /// module's service client holds no Storage rights in this tenant (reading a file and making its export ticket need <c>storage.archive-read</c>): say so.
    /// </summary>
    private void LogUnreadable(Guid fileId, string status) =>
        log.LogWarning("Archiving: the service client could not read file {FileId} ({Status}), so no deposit was queued for it. In a publication it needs the Storage right storage.archive-read (the host grants it with the module; Storage must be new enough to have it) to read files and make export tickets.", fileId, status);

    /// <summary>The rule's size and licence filters (the licence is read from Media only when the rule filters on it).</summary>
    internal async Task<bool> AllowedAsync(RuleDto rule, OwnFile file, CancellationToken ct)
    {
        if (rule.MaxBytes is { } max && file.Size > max) return false;
        if (rule.Licences.Count == 0) return true;
        var meta = await media.ReadAsync(file.Id, CentralAuth.Service, ct);
        return meta?.Licence is { } licence && rule.Licences.Contains(licence, StringComparer.OrdinalIgnoreCase);
    }

    private async Task SendAsync(List<SentDeposit> queued, CancellationToken ct)
    {
        if (!guard.ServiceClientConfigured) return; // stays pending: a person sends it
        foreach (var deposit in queued.Take(Math.Max(0, options.Value.MaxDepositsPerEvent)))
        {
            await deposits.SendAsync(deposit, CentralAuth.Service, DepositOverrides.None, ct);
            if (deposit.State == SentState.Pending) break; // the centre is not taking the service client's calls now: do not ask again for each file
        }
    }
}

/// <summary>
/// The connector's handler of the events it subscribes to: Content's post events keep the post archive (<see cref="ContentPostHandler"/>)
/// and, in Connector mode, queue the deposits of the files a live post pins; Storage's new files and new file versions feed the folder rules.
/// One handler for every subscription, so the order is fixed: the archive first, the deposits after it.
/// </summary>
public sealed class ArchivingEventHandler(ContentPostHandler posts, RuleDeposits rules, RetentionEventHandler takedowns, ConnectorGuard guard, ILogger<ArchivingEventHandler> log) : IIntegrationEventHandler
{
    public async Task HandleAsync(IntegrationEnvelope envelope, CancellationToken ct)
    {
        switch (envelope.Type)
        {
            case ArchivingEvents.PostPublished or ArchivingEvents.PostUpdated:
                await posts.HandleAsync(envelope, ct);
                await Quietly(() => rules.OnPostLiveAsync(envelope.DataAs<PostPublicationData>(), ct), envelope, ct);
                break;
            case ArchivingEvents.PostUnpublished:
                await posts.HandleAsync(envelope, ct);
                break;
            case ArchivingEvents.FileCreated or ArchivingEvents.FileVersioned:
                await Quietly(() => rules.OnFileAddedAsync(envelope.DataAs<StorageFileData>(), ct), envelope, ct);
                break;
            case ArchivingEvents.FileWithdrawn:
                await Quietly(() => takedowns.OnFileWithdrawnAsync(envelope.DataAs<StorageWithdrawalData>(), ct), envelope, ct);
                break;
            case ArchivingEvents.FileReinstated:
                await Quietly(() => takedowns.OnFileReinstatedAsync(envelope.DataAs<StorageWithdrawalData>(), ct), envelope, ct);
                break;
        }
    }

    /// <summary>
    /// A deposit that cannot be queued or sent must never fail the event (the post archive's snapshot is saved with it, and a retry would
    /// do it twice): it is logged, and "Send now" finds what is left.
    /// </summary>
    private async Task Quietly(Func<Task> deposit, IntegrationEnvelope envelope, CancellationToken ct)
    {
        if (!guard.IsConnector) return;
        try { await deposit(); }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            log.LogWarning(e, "Archiving: the deposit rules could not handle {Type}; nothing is lost, 'Send now' sends what is queued.", envelope.Type);
        }
    }
}
