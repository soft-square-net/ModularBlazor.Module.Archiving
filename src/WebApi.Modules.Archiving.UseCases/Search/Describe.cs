using soft.square.net.WebApi.Modules.Archiving.Core.CentralAggregate;
using soft.square.net.WebApi.Modules.Archiving.UseCases.Central;

namespace soft.square.net.WebApi.Modules.Archiving.UseCases.Search;

// AI assistance for curation. The curator asks the Ai module's "describe" job (Media's Suggest with AI) about a stored file; what comes back is
// only ever a SUGGESTION: it is shown next to what the file has, nothing is saved, and a separate accept call applies only what the curator
// picked, filling empty fields (never overwriting a curator's text) and mapping keyword names to the archive's keys.

/// <summary>What the file has now in one language, sent to Ai so it proposes only what is empty (Media's <c>texts</c>: the title is the caption).</summary>
public sealed record DescribeSource(string Language, string? Title, string? Description, string? Credit);

public sealed record DescribeStarted(string JobId, string? ServedBy, string? Note);

/// <summary>One proposed text of Ai's, as it came: <c>Field</c> is Media's (<c>caption</c>, <c>description</c>, <c>altText</c>, <c>credit</c>), <c>Basis</c> <c>translation</c> or <c>draft</c>.</summary>
public sealed record AiText(string Field, string Language, string Value, string? Basis);

/// <summary>A keyword name Ai proposed, in the language it was asked in.</summary>
public sealed record AiKeyword(string Name, string Language);

/// <summary>What a describe job is: <c>running</c>, <c>done</c> (with texts and keywords) or <c>failed</c>.</summary>
public sealed record AiOutcome(string Status, string? Message, string? ServedBy, IReadOnlyList<AiText> Texts, IReadOnlyList<AiKeyword> Keywords)
{
    public const string Running = "running";
    public const string Done = "done";
    public const string Failed = "failed";
}

/// <summary>The Ai module's media describe job, called as the curator (Ai reads the file from Media as the caller and needs <c>ai.use</c>).</summary>
public interface IAssetDescriber
{
    Task<Result<DescribeStarted>> StartAsync(Guid fileId, string culture, IReadOnlyList<DescribeSource> current, CancellationToken ct);

    Task<Result<AiOutcome>> OutcomeAsync(string jobId, CancellationToken ct);
}

/// <summary>A proposed title or description for one language; only fields the file has no text for are proposed.</summary>
public sealed record SuggestedText(string Language, string Field, string Value, string? Basis);

/// <summary>A proposed keyword: <c>ArchiveKey</c> is set when the archive already has it (accepting adds it), else accepting makes a new key flagged for curation.</summary>
public sealed record SuggestedKeyword(string Name, string Language, string? ArchiveKey, bool Known);

public sealed record DescribeSuggestion(string Status, string? Message, string? ServedBy, IReadOnlyList<SuggestedText> Texts, IReadOnlyList<SuggestedKeyword> Keywords);

public static class DescribeFields
{
    public const string Title = "title";
    public const string Description = "description";
}

/// <summary>Starts a describe job for a stored file (<c>archiving.central.curate</c> or <c>.manage</c>): nothing is changed.</summary>
public sealed record StartDescribeCommand(Guid Id, string? Culture) : ICommand<Result<DescribeStarted>>;

public sealed class StartDescribeHandler(ICentralStore store, CentralGuard guard, ArchiveCaller caller, IAssetDescriber describer)
    : ICommandHandler<StartDescribeCommand, Result<DescribeStarted>>
{
    public async ValueTask<Result<DescribeStarted>> Handle(StartDescribeCommand command, CancellationToken ct)
    {
        if (guard.NotCentral() is { } notCentral) return notCentral.As<DescribeStarted>();
        if (!await caller.HoldsAnyAsync(ct, ArchivingPermissions.CentralCurate, ArchivingPermissions.CentralManage)) return Result<DescribeStarted>.Forbidden(CentralMessages.Denied);
        var asset = await store.AssetAsync(command.Id, ct);
        if (asset is null) return Result<DescribeStarted>.NotFound(CentralMessages.NoSuchAsset);
        if (asset.State != AssetState.Stored || asset.StorageItemId is not { } fileId)
            return Result<DescribeStarted>.Conflict("The file is not stored yet: only a stored file can be described.");
        var culture = string.IsNullOrWhiteSpace(command.Culture) ? "ar" : command.Culture.Trim().ToLowerInvariant();

        var titles = asset.Titles();
        var descriptions = asset.Descriptions();
        var current = titles.Keys.Concat(descriptions.Keys).Distinct().Append(culture).Distinct()
            .Select(l => new DescribeSource(l, titles.GetValueOrDefault(l), descriptions.GetValueOrDefault(l), asset.Credit)).ToList();
        return await describer.StartAsync(fileId, culture, current, ct);
    }
}

/// <summary>The suggestion of a job started for this file (<c>archiving.central.curate</c> or <c>.manage</c>); while it runs the status says so.</summary>
public sealed record GetDescribeQuery(Guid Id, string JobId) : IQuery<Result<DescribeSuggestion>>;

public sealed class GetDescribeHandler(ICentralStore store, CentralGuard guard, ArchiveCaller caller, IAssetDescriber describer)
    : IQueryHandler<GetDescribeQuery, Result<DescribeSuggestion>>
{
    public async ValueTask<Result<DescribeSuggestion>> Handle(GetDescribeQuery query, CancellationToken ct)
    {
        if (guard.NotCentral() is { } notCentral) return notCentral.As<DescribeSuggestion>();
        if (!await caller.HoldsAnyAsync(ct, ArchivingPermissions.CentralCurate, ArchivingPermissions.CentralManage)) return Result<DescribeSuggestion>.Forbidden(CentralMessages.Denied);
        var asset = await store.AssetAsync(query.Id, ct);
        if (asset is null) return Result<DescribeSuggestion>.NotFound(CentralMessages.NoSuchAsset);

        var outcome = await describer.OutcomeAsync(query.JobId, ct);
        if (!outcome.IsSuccess) return outcome.As<DescribeSuggestion>();
        if (outcome.Value.Status != AiOutcome.Done)
            return new DescribeSuggestion(outcome.Value.Status, outcome.Value.Message, outcome.Value.ServedBy, [], []);
        return new DescribeSuggestion(AiOutcome.Done, outcome.Value.Message, outcome.Value.ServedBy, Texts(asset, outcome.Value.Texts), await KeywordsAsync(asset, outcome.Value.Keywords, ct));
    }

    /// <summary>Title and description proposals for fields that are empty now (Media's caption is the archive's title; alt text and credit are not the archive's to suggest).</summary>
    private static List<SuggestedText> Texts(ArchiveAsset asset, IReadOnlyList<AiText> proposals)
    {
        var titles = asset.Titles();
        var descriptions = asset.Descriptions();
        var list = new List<SuggestedText>();
        foreach (var p in proposals.Where(p => !string.IsNullOrWhiteSpace(p.Value) && !string.IsNullOrWhiteSpace(p.Language)))
        {
            var language = p.Language.Trim().ToLowerInvariant();
            var field = p.Field.ToLowerInvariant() switch { "caption" => DescribeFields.Title, "description" => DescribeFields.Description, _ => null };
            if (field is null) continue;
            var has = field == DescribeFields.Title ? titles.ContainsKey(language) : descriptions.ContainsKey(language);
            if (has || list.Any(s => s.Language == language && s.Field == field)) continue;
            list.Add(new SuggestedText(language, field, p.Value.Trim(), p.Basis));
        }
        return list;
    }

    /// <summary>The proposed keyword names the file does not carry, each with the archive's key when its mapping exists.</summary>
    private async Task<List<SuggestedKeyword>> KeywordsAsync(ArchiveAsset asset, IReadOnlyList<AiKeyword> proposals, CancellationToken ct)
    {
        var carried = asset.KeywordList.ToHashSet(StringComparer.Ordinal);
        var list = new List<SuggestedKeyword>();
        foreach (var p in proposals.Where(p => !string.IsNullOrWhiteSpace(p.Name)).Take(20))
        {
            var language = string.IsNullOrWhiteSpace(p.Language) ? "und" : p.Language.Trim().ToLowerInvariant();
            var mapping = await store.FindMappingAsync(MappingKinds.Keyword, [], TermMapping.NameKeyOf(p.Name), language, ct);
            if (mapping is not null && carried.Contains(mapping.ArchiveKey)) continue;
            if (list.Any(k => k.Name.Equals(p.Name, StringComparison.OrdinalIgnoreCase) && k.Language == language)) continue;
            list.Add(new SuggestedKeyword(p.Name.Trim(), language, mapping?.ArchiveKey, mapping is not null));
        }
        return list;
    }
}

/// <summary>One text the curator accepted: the title and/or description of a language.</summary>
public sealed record AcceptedText(string Language, string? Title, string? Description);

/// <summary>
/// Applies the proposals a curator picked (<c>archiving.central.curate</c> or <c>.manage</c>). Only gaps are filled: a title or description
/// that the file has already is kept, whatever the request says, so a late or replayed accept cannot overwrite a curator's work; a
/// description needs a title in its language. Keyword names are mapped to the archive's keys (a new name makes a key flagged for
/// the archivists, as a deposit does). The activity log says the text came from a suggestion.
/// </summary>
public sealed record AcceptSuggestionCommand(Guid Id, IReadOnlyList<AcceptedText>? Texts, IReadOnlyList<NamedConcept>? Keywords) : ICommand<Result<AssetDetail>>;

public sealed class AcceptSuggestionHandler(ICentralStore store, CentralGuard guard, ArchiveCaller caller, TermMapper mapper, ActivityLog log)
    : ICommandHandler<AcceptSuggestionCommand, Result<AssetDetail>>
{
    public async ValueTask<Result<AssetDetail>> Handle(AcceptSuggestionCommand command, CancellationToken ct)
    {
        if (guard.NotCentral() is { } notCentral) return notCentral.As<AssetDetail>();
        if (!await caller.HoldsAnyAsync(ct, ArchivingPermissions.CentralCurate, ArchivingPermissions.CentralManage)) return Result<AssetDetail>.Forbidden(CentralMessages.Denied);
        var asset = await store.AssetAsync(command.Id, ct);
        if (asset is null) return Result<AssetDetail>.NotFound(CentralMessages.NoSuchAsset);

        var titles = asset.Titles().ToDictionary(p => p.Key, p => p.Value);
        var descriptions = asset.Descriptions().ToDictionary(p => p.Key, p => p.Value);
        var applied = 0;
        foreach (var text in command.Texts ?? [])
        {
            if (string.IsNullOrWhiteSpace(text.Language)) continue;
            var language = text.Language.Trim().ToLowerInvariant();
            if (!string.IsNullOrWhiteSpace(text.Title) && !titles.ContainsKey(language)) { titles[language] = text.Title.Trim(); applied++; }
            if (!string.IsNullOrWhiteSpace(text.Description) && !descriptions.ContainsKey(language))
            {
                if (!titles.ContainsKey(language)) return Result<AssetDetail>.Invalid(new ValidationError($"A description needs a title in '{language}'."));
                descriptions[language] = text.Description.Trim();
                applied++;
            }
        }

        var keys = asset.KeywordList.ToList();
        var before = keys.Count;
        foreach (var key in await mapper.MapAsync(MappingKinds.Keyword, command.Keywords, caller.ArchiveTenant, ct))
            if (!keys.Contains(key, StringComparer.Ordinal)) keys.Add(key);
        applied += keys.Count - before;

        if (applied > 0)
        {
            var texts = titles.Select(t => new ArchiveAsset.Text(t.Key, t.Value, descriptions.GetValueOrDefault(t.Key))).ToList();
            asset.Curate(texts, asset.Credit, keys, asset.TermList, guard.Now);
            log.Add(ActivityKinds.Curated, asset.CollectionId, asset.Id, "accepted an AI suggestion");
            await store.SaveAsync(ct);
        }
        return AssetDetail.From(asset, asset.State == AssetState.Stored);
    }
}
