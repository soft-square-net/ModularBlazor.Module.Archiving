using soft.square.net.WebApi.Modules.Archiving.Core.ConnectorAggregate;

namespace soft.square.net.WebApi.Modules.Archiving.UseCases.Connector;

/// <summary>A rule as the Deposits page shows and edits it. <see cref="Id"/> empty: the built-in default (on publish, every pinned file), not saved yet.</summary>
public sealed record RuleDto(Guid Id, string Kind, bool Enabled, Guid? FolderId, string? FolderName, IReadOnlyList<string> PostKinds, IReadOnlyList<string> Licences,
    long? MaxBytes, bool IsDefault, string? UpdatedBy, DateTimeOffset? UpdatedAt)
{
    public static RuleDto From(DepositRule r) => new(r.Id, r.Kind, r.Enabled, r.FolderId, r.FolderName, r.PostKindList, r.LicenceList, r.MaxBytes, false, r.UpdatedBy, r.UpdatedAt);

    /// <summary>The default: pinned files go to the centre when a post is published, whatever the post's kind or the file's licence.</summary>
    public static RuleDto Default { get; } = new(Guid.Empty, DepositRules.OnPublish, true, null, null, [], [], null, true, null, null);
}

public sealed record SentDepositDto(Guid Id, string FileId, int Version, string FileName, string Rule, int? PostId, string State, Guid? AssetId, Guid? CollectionId,
    long Size, int Attempts, string? LastError, string RequestedBy, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt)
{
    public static SentDepositDto From(SentDeposit d) => new(d.Id, d.SourceFileId, d.SourceVersion, d.FileName, d.Rule, d.PostId, d.State.ToString(), d.AssetId, d.CollectionId,
        d.Size, d.Attempts, d.LastError, d.RequestedBy, d.CreatedAt, d.UpdatedAt);

    /// <summary>The code of <see cref="LastError"/> when the module knows it (<see cref="MessageCodes"/>): the screens translate it.</summary>
    public string? LastErrorCode => MessageCodes.Of(LastError)?.Code;

    /// <summary>What goes into the translated text.</summary>
    public IReadOnlyList<string>? LastErrorArgs => MessageCodes.Of(LastError)?.Args;
}

public sealed record SentDepositPage(IReadOnlyList<SentDepositDto> Deposits, int Total, int Page, int PageSize);

/// <summary>The deposit state of one file (its latest version deposited), for the Explorer's badge: "archived centrally, version N".</summary>
public sealed record FileDepositStatus(string FileId, int Version, string State, Guid? AssetId, string? LastError)
{
    /// <summary>The code of <see cref="LastError"/> when the module knows it (<see cref="MessageCodes"/>): the screens translate it.</summary>
    public string? LastErrorCode => MessageCodes.Of(LastError)?.Code;

    /// <summary>What goes into the translated text.</summary>
    public IReadOnlyList<string>? LastErrorArgs => MessageCodes.Of(LastError)?.Args;
}

/// <summary>A file to deposit: its id and, when not the current one, the version.</summary>
public sealed record DepositFileRef(Guid FileId, int? Version = null);

/// <summary>Deposit one or more files (or folders: their files) now. The overrides apply to every file of this request.</summary>
public sealed record DepositFilesRequest(IReadOnlyList<DepositFileRef> Files, string? Licence = null, string? Visibility = null, IReadOnlyList<string>? AllowedTenants = null,
    bool? OriginalsOpen = null);

public sealed record DepositOutcome(string FileId, string FileName, int Version, string State, string? Message, Guid? AssetId)
{
    /// <summary>The code of <see cref="Message"/> when the module knows it (<see cref="MessageCodes"/>).</summary>
    public string? MessageCode => MessageCodes.Of(Message)?.Code;

    public IReadOnlyList<string>? MessageArgs => MessageCodes.Of(Message)?.Args;
}

public sealed record DepositFilesResult(IReadOnlyList<DepositOutcome> Outcomes, int Sent, int Waiting, int Refused);

public sealed record CopyDto(Guid Id, Guid AssetId, Guid? CollectionId, string FileName, Guid? LocalItemId, Guid? FolderId, int? PostId, string State, string? Failure,
    bool Flagged, string? FlagReason, DateTimeOffset? FlaggedAt, string CreatedBy, DateTimeOffset CreatedAt)
{
    public static CopyDto From(CentralCopy c) => new(c.Id, c.AssetId, c.CollectionId, c.FileName, c.LocalItemId, c.FolderId, c.PostId, c.State.ToString(), c.Failure,
        c.Flagged, c.FlagReason, c.FlaggedAt, c.CreatedBy, c.CreatedAt);
}

public sealed record UseInPostRequest(Guid FolderId, int? PostId = null);

public sealed record ConnectorLogDto(Guid Id, DateTimeOffset At, string Kind, Guid? AssetId, string? UserId, string? ActingUserId, string? Detail)
{
    public static ConnectorLogDto From(ConnectorLog l) => new(l.Id, l.At, l.Kind, l.AssetId, l.UserId, l.ActingUserId, l.Detail);
}

public sealed record ConnectorLogPage(IReadOnlyList<ConnectorLogDto> Entries, int Total, int Page, int PageSize);

/// <summary>What the connector says about itself: where it stands and what the caller may do (the pages and the Explorer place read it).</summary>
public sealed record ConnectorStatus(string Mode, bool IsConnector, bool Configured, string? CentralTenant, bool ServiceClientConfigured, int Pending, int Sent, int Stored,
    int Refused, int FlaggedCopies, bool CanDeposit, bool CanBrowse, bool CanDownload, bool CanManage);
