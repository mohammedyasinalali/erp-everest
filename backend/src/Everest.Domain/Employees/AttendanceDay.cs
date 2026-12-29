using Everest.Domain.Common;

namespace Everest.Domain.Employees;

/// <summary>
/// One day an employee came to work: when they came, left and took a break, in the company's local time. It keeps the
/// shift of that day, so changing the schedule later doesn't change what is recorded (R09-01).
/// </summary>
public class AttendanceDay : Entity
{
    public const int MaxNoteLength = 500;

    /// <summary>How long after the shift a forgotten check-out can still be pressed.</summary>
    private static readonly TimeSpan LateCheckOut = TimeSpan.FromHours(4);

    public Guid EmployeeId { get; private set; }

    public DateOnly Day { get; private set; }

    /// <summary>The shift they had that day; null when none was set.</summary>
    public TimeOnly? ShiftStartsAt { get; private set; }

    public TimeOnly? ShiftEndsAt { get; private set; }

    public int ShiftBreakMinutes { get; private set; }

    public DateTime CheckedInAt { get; private set; }

    public DateTime? CheckedOutAt { get; private set; }

    public int BreakMinutes { get; private set; }

    /// <summary>Set while they are on a break.</summary>
    public DateTime? BreakStartedAt { get; private set; }

    /// <summary>Who entered or corrected the times by hand; null when the employee pressed the buttons.</summary>
    public Guid? EnteredById { get; private set; }

    /// <summary>Why it was entered by hand.</summary>
    public string? Note { get; private set; }

    private AttendanceDay()
    {
    }

    /// <summary>The employee checks in.</summary>
    public AttendanceDay(Guid employeeId, DateOnly day, WorkSchedule? schedule, DateTime at)
    {
        EmployeeId = employeeId;
        Day = day;
        var shift = schedule?.On(day);
        ShiftStartsAt = shift?.StartsAt;
        ShiftEndsAt = shift?.EndsAt;
        ShiftBreakMinutes = shift is null ? 0 : schedule!.BreakMinutes;
        CheckedInAt = Minute(at);
    }

    /// <summary>Entered by hand for a day with no record.</summary>
    public static AttendanceDay ByHand(
        Guid employeeId, DateOnly day, WorkSchedule? schedule, DateTime checkedInAt, DateTime? checkedOutAt, int breakMinutes, string? note,
        Guid byId, DateTime now)
    {
        var record = new AttendanceDay(employeeId, day, schedule, checkedInAt);
        record.Correct(checkedInAt, checkedOutAt, breakMinutes, note, byId, now);
        return record;
    }

    public DateTime? ShiftStart => ShiftStartsAt is { } at ? Day.ToDateTime(at) : null;

    public DateTime? ShiftEnd => ShiftEndsAt is { } at ? Day.AddDays(at <= ShiftStartsAt ? 1 : 0).ToDateTime(at) : null;

    public int LateMinutes => Over(ShiftStart, CheckedInAt);

    public int EarlyMinutes => CheckedOutAt is { } left ? Over(left, ShiftEnd) : 0;

    /// <summary>Time after the shift; on a day with no shift, all of the time worked.</summary>
    public int OvertimeMinutes => ShiftEnd is { } end ? Over(end, CheckedOutAt) : WorkedMinutes ?? 0;

    public int? WorkedMinutes => CheckedOutAt is { } left ? Math.Max(0, Over(CheckedInAt, left) - BreakMinutes) : null;

    /// <summary>Whether they are still at work at <paramref name="now"/>, rather than having forgotten to check out.</summary>
    public bool IsOpenAt(DateTime now) =>
        CheckedOutAt is null
        && (DateOnly.FromDateTime(now) == Day || now <= (ShiftEnd ?? CheckedInAt.AddHours(9)) + LateCheckOut);

    public void CheckOut(DateTime at)
    {
        if (CheckedOutAt is not null)
        {
            throw new DomainException("You already checked out.");
        }

        if (BreakStartedAt is not null)
        {
            EndBreak(at);
        }

        CheckedOutAt = Minute(at);
    }

    public void StartBreak(DateTime at)
    {
        if (CheckedOutAt is not null || BreakStartedAt is not null)
        {
            throw new DomainException("A break starts while at work, and one at a time.");
        }

        BreakStartedAt = Minute(at);
    }

    public void EndBreak(DateTime at)
    {
        if (BreakStartedAt is not { } started)
        {
            throw new DomainException("No break was started.");
        }

        BreakMinutes += Over(started, Minute(at));
        BreakStartedAt = null;
    }

    /// <summary>Sets the times by hand, for whoever forgot a button or had none (R09-01).</summary>
    public void Correct(DateTime checkedInAt, DateTime? checkedOutAt, int breakMinutes, string? note, Guid byId, DateTime now)
    {
        CheckTimes(Day, checkedInAt, checkedOutAt, breakMinutes, now);
        CheckedInAt = Minute(checkedInAt);
        CheckedOutAt = checkedOutAt is { } left ? Minute(left) : null;
        BreakMinutes = breakMinutes;
        BreakStartedAt = null;
        Note = Reason(note);
        EnteredById = byId;
    }

    internal static string Reason(string? note)
    {
        var text = Guard.Required(note, "The reason");
        return text.Length <= MaxNoteLength ? text : throw new DomainException("The reason is too long.", "note");
    }

    internal static void CheckTimes(DateOnly day, DateTime checkedInAt, DateTime? checkedOutAt, int breakMinutes, DateTime now)
    {
        if (DateOnly.FromDateTime(checkedInAt) != day && DateOnly.FromDateTime(checkedInAt) != day.AddDays(1))
        {
            throw new DomainException("The check-in must be on that day.", "checkedInAt");
        }

        if (checkedInAt > now)
        {
            throw new DomainException("The check-in can't be in the future.", "checkedInAt");
        }

        if (checkedOutAt is { } left && (left <= checkedInAt || left > now || left - checkedInAt > TimeSpan.FromHours(24)))
        {
            throw new DomainException("The check-out must be after the check-in, within a day and not in the future.", "checkedOutAt");
        }

        if (breakMinutes < 0 || breakMinutes > WorkSchedule.MaxBreakMinutes
            || (checkedOutAt is { } end && breakMinutes >= (end - checkedInAt).TotalMinutes))
        {
            throw new DomainException("The break must be shorter than the time at work.", "breakMinutes");
        }
    }

    internal static DateTime Minute(DateTime at) => new(at.Year, at.Month, at.Day, at.Hour, at.Minute, 0);

    private static int Over(DateTime? from, DateTime? to) => from is { } a && to is { } b && b > a ? (int)(b - a).TotalMinutes : 0;
}
