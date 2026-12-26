using Everest.Domain.Common;

namespace Everest.Domain.Employees;

/// <summary>What an attendance decision is about.</summary>
public enum AttendanceMatter
{
    Late,
    EarlyLeave,
    Absence,
    Overtime,

    /// <summary>The recorded times are wrong or missing: approving it writes the times asked for.</summary>
    Correction,
}

public enum AttendanceDecision
{
    Pending,

    /// <summary>The excuse was accepted, the overtime confirmed or the times corrected.</summary>
    Approved,

    Rejected,
}

/// <summary>
/// An employee's excuse or request about one day, or their manager's decision on it without one. Nothing about a day
/// counts before a decision, and none of it touches pay: that is entered and approved in payroll (R09-01).
/// </summary>
public class AttendanceRequest : Entity
{
    public Guid EmployeeId { get; private set; }

    public DateOnly Day { get; private set; }

    public AttendanceMatter Matter { get; private set; }

    /// <summary>What the employee wrote; null when the manager decided without a request.</summary>
    public string? Excuse { get; private set; }

    public DateTime? CheckedInAt { get; private set; }

    public DateTime? CheckedOutAt { get; private set; }

    public int? BreakMinutes { get; private set; }

    public AttendanceDecision Status { get; private set; }

    public Guid? DecidedById { get; private set; }

    public DateTimeOffset? DecidedAt { get; private set; }

    public string? DecisionNote { get; private set; }

    private AttendanceRequest()
    {
    }

    /// <summary>The employee explains a lateness, an early leave, an absence or overtime.</summary>
    public AttendanceRequest(Guid employeeId, DateOnly day, AttendanceMatter matter, string? excuse)
    {
        if (matter == AttendanceMatter.Correction)
        {
            throw new DomainException("A correction needs the right times.", "matter");
        }

        EmployeeId = employeeId;
        Day = day;
        Matter = matter;
        Excuse = Text(excuse, "excuse");
    }

    /// <summary>The employee asks to correct the day's times.</summary>
    public static AttendanceRequest Correction(
        Guid employeeId, DateOnly day, DateTime checkedInAt, DateTime? checkedOutAt, int breakMinutes, string? excuse, DateTime now)
    {
        AttendanceDay.CheckTimes(day, checkedInAt, checkedOutAt, breakMinutes, now);
        return new AttendanceRequest
        {
            EmployeeId = employeeId,
            Day = day,
            Matter = AttendanceMatter.Correction,
            CheckedInAt = AttendanceDay.Minute(checkedInAt),
            CheckedOutAt = checkedOutAt is { } left ? AttendanceDay.Minute(left) : null,
            BreakMinutes = breakMinutes,
            Excuse = Text(excuse, "excuse"),
        };
    }

    /// <summary>For a manager's decision on something the employee didn't write about.</summary>
    public static AttendanceRequest WithoutExcuse(Guid employeeId, DateOnly day, AttendanceMatter matter) =>
        new() { EmployeeId = employeeId, Day = day, Matter = matter };

    /// <summary>Turning down what the employee wrote needs a reason.</summary>
    public void Decide(bool approve, Guid byId, DateTimeOffset at, string? note)
    {
        if (Status != AttendanceDecision.Pending)
        {
            throw new DomainException("This was already decided.");
        }

        DecisionNote = !approve && Excuse is not null ? Text(note, "note") : Guard.Optional(note);
        Status = approve ? AttendanceDecision.Approved : AttendanceDecision.Rejected;
        DecidedById = byId;
        DecidedAt = at;
    }

    private static string Text(string? value, string field) =>
        string.IsNullOrWhiteSpace(value)
            ? throw new DomainException("Write the reason.", field)
            : value.Trim().Length <= AttendanceDay.MaxNoteLength
                ? value.Trim()
                : throw new DomainException("The reason is too long.", field);
}
