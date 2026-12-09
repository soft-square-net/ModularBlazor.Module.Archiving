namespace soft.square.net.WebApi.Modules.Archiving.Core.RequestAggregate;

/// <summary>
/// The publication's side of "someone was told": one row per access request of this publication that has reached the person who asked
/// (the record behind a My work item, <c>archiving:access-decided:{id}</c>). The centre cannot reach a publication's users, so the
/// connector raises the item the first time it reads the request's decision, and closes it when the grant is over.
/// </summary>
public sealed class RequestNotice : AggregateRoot<Guid>, ITenantOwned
{
    public const int NameLength = 300;
    public const int PersonLength = 128;
    public const int StateLength = 20;

    private RequestNotice() { } // EF Core

    /// <summary>The publication's tenant.</summary>
    public string TenantId { get; set; } = "";
    /// <summary>The user who asked: the one who is told.</summary>
    public string UserId { get; private set; } = "";
    public string FileName { get; private set; } = "";
    /// <summary>The request's state when the person was told (<c>Approved</c>, <c>Denied</c>, <c>Revoked</c>).</summary>
    public string State { get; private set; } = "";
    public DateTimeOffset? ValidTo { get; private set; }
    public bool Open { get; private set; }
    /// <summary>Grows with every change; the work-item events carry it.</summary>
    public long Sequence { get; private set; }
    public DateTimeOffset ChangedAt { get; private set; }

    /// <summary>The work item's id: the request.</summary>
    public string WorkItemId => Id.ToString("D");

    /// <summary>The id is the central request's.</summary>
    public static RequestNotice Raise(Guid requestId, string userId, string fileName, string state, DateTimeOffset? validTo, DateTimeOffset now) => new()
    {
        Id = requestId,
        UserId = Clip(userId, PersonLength) ?? "",
        FileName = Clip(fileName, NameLength) ?? "",
        State = Clip(state, StateLength) ?? "",
        ValidTo = validTo,
        Open = true,
        Sequence = 1,
        ChangedAt = now
    };

    /// <summary>The request moved on (a grant revoked): told again. False when nothing changed.</summary>
    public bool Update(string state, DateTimeOffset? validTo, DateTimeOffset now)
    {
        if (State == state && ValidTo == validTo) return false;
        State = Clip(state, StateLength) ?? State;
        ValidTo = validTo;
        Open = true;
        Sequence++;
        ChangedAt = now;
        return true;
    }

    /// <summary>The grant is over (it ran out, or the request was denied and read): false when it was closed already.</summary>
    public bool Close(DateTimeOffset now)
    {
        if (!Open) return false;
        Open = false;
        Sequence++;
        ChangedAt = now;
        return true;
    }

    private static string? Clip(string? value, int length)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var text = value.Trim();
        return text.Length <= length ? text : text[..length];
    }
}
