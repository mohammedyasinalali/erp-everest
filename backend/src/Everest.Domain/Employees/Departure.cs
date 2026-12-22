using Everest.Domain.Common;

namespace Everest.Domain.Employees;

public enum DepartureDecision
{
    /// <summary>Waiting for the management.</summary>
    Pending,

    /// <summary>The account stops at once.</summary>
    Stop,

    /// <summary>The account keeps a narrow scope until a set time, to hand the work over; then it stops.</summary>
    Handover,
}

public enum DepartureStatus
{
    Open,

    /// <summary>Everything was given back and settled; the employee is marked as left.</summary>
    Completed,

    /// <summary>The employee stays after all.</summary>
    Cancelled,
}

/// <summary>
/// An employee leaving (owner spec R09-04). The management decides what happens to their access: stopped at once,
/// or kept narrow and temporary for the handover. It closes only when what they hold is given back and settled. The
/// employee's record stays for everything they did.
/// </summary>
public class Departure : Entity
{
    public const int MaxTextLength = 1000;

    /// <summary>Longest a handover can keep the account open.</summary>
    public const int MaxHandoverDays = 30;

    private Departure()
    {
    }

    public Departure(Guid employeeId, DateOnly lastDay, string? reason, Guid openedById, DateTimeOffset at)
    {
        EmployeeId = employeeId;
        LastDay = lastDay;
        Reason = Text(reason, "The reason");
        OpenedById = openedById;
        OpenedAt = at;
    }

    public Guid EmployeeId { get; private set; }

    public DateOnly LastDay { get; private set; }

    public string? Reason { get; private set; }

    public Guid OpenedById { get; private set; }

    public DateTimeOffset OpenedAt { get; private set; }

    public DepartureStatus Status { get; private set; } = DepartureStatus.Open;

    public DepartureDecision Decision { get; private set; } = DepartureDecision.Pending;

    public Guid? DecidedById { get; private set; }

    public DateTimeOffset? DecidedAt { get; private set; }

    public string? DecisionNote { get; private set; }

    /// <summary>For a handover: when the account stops by itself.</summary>
    public DateTimeOffset? HandoverUntil { get; private set; }

    /// <summary>For a handover: all the account may still do (out of its position's permissions).</summary>
    public List<string> HandoverPermissions { get; private set; } = [];

    public Guid? ClosedById { get; private set; }

    public DateTimeOffset? ClosedAt { get; private set; }

    /// <summary>How it was settled (final pay, what was written off…), or why it was cancelled.</summary>
    public string? SettlementNote { get; private set; }

    public bool IsOpen => Status == DepartureStatus.Open;

    /// <summary>The account is in its handover time: open, decided as a handover, and not over.</summary>
    public bool InHandover(DateTimeOffset at) => IsOpen && Decision == DepartureDecision.Handover && at < HandoverUntil;

    /// <summary>The account must not work: stopped, or the handover time ran out.</summary>
    public bool BlocksAccess(DateTimeOffset at) =>
        IsOpen && (Decision == DepartureDecision.Stop || (Decision == DepartureDecision.Handover && at >= HandoverUntil));

    public void Stop(Guid byId, DateTimeOffset at, string? note)
    {
        Decide(byId, at, note);
        Decision = DepartureDecision.Stop;
        HandoverUntil = null;
        HandoverPermissions = [];
    }

    public void AllowHandover(Guid byId, DateTimeOffset at, DateTimeOffset until, IEnumerable<string> permissions, string? note)
    {
        if (until <= at)
        {
            throw new DomainException("The handover must end in the future.");
        }

        if (until > at.AddDays(MaxHandoverDays))
        {
            throw new DomainException($"A handover lasts {MaxHandoverDays} days at most.");
        }

        Decide(byId, at, note);
        Decision = DepartureDecision.Handover;
        HandoverUntil = until;
        HandoverPermissions = permissions.Distinct().Order().ToList();
    }

    public void Complete(Guid byId, DateTimeOffset at, string? settlementNote)
    {
        if (!IsOpen)
        {
            throw new DomainException("This departure is already closed.");
        }

        if (Decision == DepartureDecision.Pending)
        {
            throw new DomainException("The management decides on the account first.");
        }

        Close(DepartureStatus.Completed, byId, at, Text(settlementNote, "The note"));
    }

    public void Cancel(Guid byId, DateTimeOffset at, string? reason)
    {
        if (!IsOpen)
        {
            throw new DomainException("This departure is already closed.");
        }

        Close(DepartureStatus.Cancelled, byId, at, Text(Guard.Required(reason, "The reason", "note"), "The reason"));
    }

    private void Decide(Guid byId, DateTimeOffset at, string? note)
    {
        if (!IsOpen)
        {
            throw new DomainException("This departure is already closed.");
        }

        DecidedById = byId;
        DecidedAt = at;
        DecisionNote = Text(note, "The note");
    }

    private void Close(DepartureStatus status, Guid byId, DateTimeOffset at, string? note)
    {
        Status = status;
        ClosedById = byId;
        ClosedAt = at;
        SettlementNote = note;
    }

    private static string? Text(string? value, string name)
    {
        var text = Guard.Optional(value);
        return text is { Length: > MaxTextLength } ? throw new DomainException($"{name} is too long.") : text;
    }
}
