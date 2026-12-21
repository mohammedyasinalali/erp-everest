using Everest.Domain.Common;

namespace Everest.Domain.Access;

public enum DelegationStatus
{
    /// <summary>Waiting for the deputy (or the CEO).</summary>
    Pending,
    Approved,
    Rejected,

    /// <summary>Ended early by the manager or the management.</summary>
    Revoked,
}

/// <summary>
/// A manager lends part of what their position may do to an employee, for a set time (owner spec R11-03). It works
/// only once the deputy (or the CEO) approved it, only for the named permissions, and stops by itself at its end.
/// The request, the decision and their reasons are kept.
/// </summary>
public class Delegation : Entity
{
    public const int MaxTextLength = 1000;

    /// <summary>Longest a delegation can run.</summary>
    public const int MaxDays = 90;

    private Delegation()
    {
    }

    public Delegation(
        Guid delegatorId, Guid delegateId, IEnumerable<string> permissions, string? reason,
        DateTimeOffset startsAt, DateTimeOffset endsAt, DateTimeOffset at)
    {
        if (delegatorId == delegateId)
        {
            throw new DomainException("You can't delegate to yourself.", "delegateId");
        }

        Permissions = permissions.Distinct().Order().ToList();
        if (Permissions.Count == 0)
        {
            throw new DomainException("Choose what to delegate.", "permissions");
        }

        if (endsAt <= at || endsAt <= startsAt)
        {
            throw new DomainException("The delegation must end in the future, after it starts.", "endsAt");
        }

        if (endsAt > startsAt.AddDays(MaxDays))
        {
            throw new DomainException($"A delegation runs for {MaxDays} days at most.", "endsAt");
        }

        DelegatorId = delegatorId;
        DelegateId = delegateId;
        Reason = Text(Guard.Required(reason, "The reason"), "The reason", "reason")!;
        StartsAt = startsAt;
        EndsAt = endsAt;
        RequestedAt = at;
        Status = DelegationStatus.Pending;
    }

    /// <summary>The request's number, given by the database: shown as DLG-000012.</summary>
    public int Number { get; private set; }

    /// <summary>The manager whose permissions are lent.</summary>
    public Guid DelegatorId { get; private set; }

    public Guid DelegateId { get; private set; }

    /// <summary>The scope: only these, out of what the manager's position holds.</summary>
    public List<string> Permissions { get; private set; } = [];

    public string Reason { get; private set; } = null!;

    public DateTimeOffset StartsAt { get; private set; }

    public DateTimeOffset EndsAt { get; private set; }

    public DelegationStatus Status { get; private set; }

    public DateTimeOffset RequestedAt { get; private set; }

    public Guid? DecidedById { get; private set; }

    public DateTimeOffset? DecidedAt { get; private set; }

    public string? DecisionNote { get; private set; }

    public Guid? RevokedById { get; private set; }

    public DateTimeOffset? RevokedAt { get; private set; }

    public string Code => $"DLG-{Number:D6}";

    /// <summary>In force at this moment: approved, started and not over.</summary>
    public bool IsActive(DateTimeOffset at) => Status == DelegationStatus.Approved && StartsAt <= at && at < EndsAt;

    /// <summary>Someone other than the two people involved decides.</summary>
    public void Approve(Guid byId, DateTimeOffset at, string? note)
    {
        Decide(byId, at);
        if (at >= EndsAt)
        {
            throw new DomainException("The delegation's time is already over.");
        }

        DecisionNote = Text(Guard.Optional(note), "The note", "note");
        Status = DelegationStatus.Approved;
    }

    public void Reject(Guid byId, DateTimeOffset at, string? reason)
    {
        Decide(byId, at);
        DecisionNote = Text(Guard.Required(reason, "The reason for refusing", "note"), "The reason", "note");
        Status = DelegationStatus.Rejected;
    }

    /// <summary>Ends it before its time (or withdraws a request not decided yet).</summary>
    public void Revoke(Guid byId, DateTimeOffset at)
    {
        if (Status is not (DelegationStatus.Pending or DelegationStatus.Approved))
        {
            throw new DomainException("This delegation is already closed.");
        }

        Status = DelegationStatus.Revoked;
        RevokedById = byId;
        RevokedAt = at;
    }

    private void Decide(Guid byId, DateTimeOffset at)
    {
        if (Status != DelegationStatus.Pending)
        {
            throw new DomainException("This delegation was already decided.");
        }

        if (byId == DelegatorId || byId == DelegateId)
        {
            throw new DomainException("Someone else decides a delegation you are part of.");
        }

        DecidedById = byId;
        DecidedAt = at;
    }

    private static string? Text(string? value, string name, string field) =>
        value is { Length: > MaxTextLength } ? throw new DomainException($"{name} is too long.", field) : value;
}
