using soft.square.net.WebApi.Modules.Archiving.Core.ConnectorAggregate;

namespace soft.square.net.WebApi.Modules.Archiving.UseCases.Connector;

/// <summary>
/// The publication's deposit rules (<c>archiving.collection.manage</c>). Until the owner saves an on-publish rule, the built-in
/// default stands (D6a: pinned files go to the centre when a post is published); saving one replaces it, so it can be
/// narrowed or switched off.
/// </summary>
public sealed record ListRulesQuery : IQuery<Result<IReadOnlyList<RuleDto>>>;

public sealed class ListRulesHandler(IConnectorStore store, ConnectorGuard guard, ConnectorCaller caller) : IQueryHandler<ListRulesQuery, Result<IReadOnlyList<RuleDto>>>
{
    public async ValueTask<Result<IReadOnlyList<RuleDto>>> Handle(ListRulesQuery query, CancellationToken ct)
    {
        if (guard.NotConnector() is { } notConnector) return notConnector.As<IReadOnlyList<RuleDto>>();
        if (!await caller.HoldsAnyAsync(ct, ArchivingPermissions.CollectionManage, ArchivingPermissions.Deposit))
            return Result<IReadOnlyList<RuleDto>>.Forbidden(ConnectorMessages.Denied);
        return Result<IReadOnlyList<RuleDto>>.Success(await EffectiveAsync(store, ct));
    }

    /// <summary>The saved rules, with the default on-publish rule in front when none is saved.</summary>
    public static async Task<IReadOnlyList<RuleDto>> EffectiveAsync(IConnectorStore store, CancellationToken ct)
    {
        var saved = (await store.RulesAsync(ct)).Select(RuleDto.From).ToList();
        if (!saved.Any(r => r.Kind == DepositRules.OnPublish)) saved.Insert(0, RuleDto.Default);
        return saved;
    }
}

/// <summary>A rule to save: <see cref="Id"/> null or empty makes a new one (an on-publish rule is one per publication).</summary>
public sealed record SaveRuleRequest(Guid? Id, string Kind, bool Enabled, Guid? FolderId, string? FolderName, IReadOnlyList<string>? PostKinds, IReadOnlyList<string>? Licences, long? MaxBytes);

public sealed record SaveRuleCommand(SaveRuleRequest Request) : ICommand<Result<RuleDto>>;

public sealed class SaveRuleHandler(IConnectorStore store, ConnectorGuard guard, ConnectorCaller caller, ConnectorLogger log) : ICommandHandler<SaveRuleCommand, Result<RuleDto>>
{
    public async ValueTask<Result<RuleDto>> Handle(SaveRuleCommand command, CancellationToken ct)
    {
        if (guard.NotConnector() is { } notConnector) return notConnector.As<RuleDto>();
        if (!await caller.HoldsAsync(ArchivingPermissions.CollectionManage, ct)) return Result<RuleDto>.Forbidden(ConnectorMessages.Denied);
        var r = command.Request;
        var now = guard.Now;
        var by = caller.UserId;
        DepositRule? rule = null;
        if (r.Id is { } id && id != Guid.Empty)
        {
            rule = await store.RuleAsync(id, ct);
            if (rule is null) return Result<RuleDto>.NotFound("There is no such rule.");
        }
        else if (r.Kind == DepositRules.OnPublish)
        {
            rule = (await store.RulesAsync(ct)).FirstOrDefault(x => x.Kind == DepositRules.OnPublish); // one on-publish rule: saving the default edits it
        }
        try
        {
            if (rule is null)
            {
                rule = DepositRule.Create(r.Kind, r.Enabled, r.FolderId, r.FolderName, r.PostKinds, r.Licences, r.MaxBytes, by, now);
                store.Add(rule);
            }
            else rule.Change(r.Kind, r.Enabled, r.FolderId, r.FolderName, r.PostKinds, r.Licences, r.MaxBytes, by, now);
        }
        catch (DomainException e)
        {
            return Result<RuleDto>.Invalid(new ValidationError(e.Message));
        }
        log.Add(ConnectorKinds.RuleChanged, null, $"{rule.Kind} {(rule.Enabled ? "on" : "off")}{(rule.FolderName is { } f ? " " + f : "")}");
        await store.SaveAsync(ct);
        return RuleDto.From(rule);
    }
}

public sealed record DeleteRuleCommand(Guid Id) : ICommand<Result>;

public sealed class DeleteRuleHandler(IConnectorStore store, ConnectorGuard guard, ConnectorCaller caller, ConnectorLogger log) : ICommandHandler<DeleteRuleCommand, Result>
{
    public async ValueTask<Result> Handle(DeleteRuleCommand command, CancellationToken ct)
    {
        if (guard.NotConnector() is { } notConnector) return notConnector;
        if (!await caller.HoldsAsync(ArchivingPermissions.CollectionManage, ct)) return Result.Forbidden(ConnectorMessages.Denied);
        var rule = await store.RuleAsync(command.Id, ct);
        if (rule is null) return Result.NotFound("There is no such rule.");
        store.Remove(rule);
        log.Add(ConnectorKinds.RuleChanged, null, $"{rule.Kind} removed");
        await store.SaveAsync(ct);
        return Result.Success();
    }
}
