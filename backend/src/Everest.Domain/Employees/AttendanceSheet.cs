namespace Everest.Domain.Employees;

public enum AttendanceState
{
    /// <summary>Not a day they work, or no schedule was set.</summary>
    Off,
    Holiday,
    OnLeave,

    /// <summary>A shift that hasn't ended, with no check-in yet.</summary>
    Expected,
    Present,

    /// <summary>The shift ended with no check-in and no leave.</summary>
    Absent,
}

/// <summary>One line of an employee's attendance: the day against its shift, and what was asked and decided about it.</summary>
public sealed record AttendanceLine(
    DateOnly Day,
    AttendanceState State,
    ShiftDay? Shift,
    AttendanceDay? Record,
    LeaveRequest? Leave,
    IReadOnlyList<AttendanceRequest> Requests,
    /// <summary>They came but never checked out.</summary>
    bool MissingCheckOut)
{
    /// <summary>Whether something of this kind happened that day.</summary>
    public bool Has(AttendanceMatter matter) => matter switch
    {
        AttendanceMatter.Late => Record?.LateMinutes > 0,
        AttendanceMatter.EarlyLeave => Record?.EarlyMinutes > 0,
        AttendanceMatter.Overtime => Record?.OvertimeMinutes > 0,
        AttendanceMatter.Absence => State == AttendanceState.Absent,
        _ => true,
    };

    /// <summary>Lateness, early leave and absence nobody decided on: shown for review, with no effect (R09-01).</summary>
    public IEnumerable<AttendanceMatter> Undecided =>
        new[] { AttendanceMatter.Late, AttendanceMatter.EarlyLeave, AttendanceMatter.Absence }
            .Where(m => Has(m) && Requests.All(r => r.Matter != m || r.Status == AttendanceDecision.Pending));

    public bool NeedsReview => MissingCheckOut || Undecided.Any() || Requests.Any(r => r.Status == AttendanceDecision.Pending);
}

/// <summary>Puts an employee's schedules, records, leave and requests together, day by day.</summary>
public static class AttendanceSheet
{
    public static List<AttendanceLine> Build(
        Employee employee, IReadOnlyCollection<WorkSchedule> schedules, IReadOnlyCollection<AttendanceDay> records,
        IReadOnlyCollection<AttendanceRequest> requests, WorkCalendar calendar, DateOnly from, DateOnly to, DateTime now)
    {
        var lines = new List<AttendanceLine>();
        var first = from < employee.HiredOn ? employee.HiredOn : from;
        var last = employee.LeftOn is { } left && left < to ? left : to;
        for (var day = first; day <= last; day = day.AddDays(1))
        {
            var record = records.FirstOrDefault(r => r.Day == day);
            // What was recorded keeps its own shift; only a day with no record looks at the schedule.
            var shift = record is null
                ? WorkSchedule.InForce(schedules, day)?.On(day)
                : record is { ShiftStartsAt: { } start, ShiftEndsAt: { } end } ? new ShiftDay(day.DayOfWeek, start, end) : null;
            var leave = employee.LeaveOn(day);
            var state = record is not null ? AttendanceState.Present
                : leave is not null ? AttendanceState.OnLeave
                : shift is null ? AttendanceState.Off
                : calendar.IsHoliday(day) ? AttendanceState.Holiday
                : EndOf(day, shift) > now ? AttendanceState.Expected
                : AttendanceState.Absent;
            lines.Add(new AttendanceLine(
                day, state, shift, record, leave, requests.Where(r => r.Day == day).ToList(),
                MissingCheckOut: record is { CheckedOutAt: null } && !record.IsOpenAt(now)));
        }

        return lines;
    }

    /// <summary>
    /// The day a check-in now belongs to: today, or yesterday while its shift past midnight is still on and nobody
    /// checked in for it.
    /// </summary>
    public static DateOnly DayFor(IReadOnlyCollection<WorkSchedule> schedules, IReadOnlyCollection<AttendanceDay> records, DateTime now)
    {
        var today = DateOnly.FromDateTime(now);
        var yesterday = today.AddDays(-1);
        return WorkSchedule.InForce(schedules, yesterday)?.On(yesterday) is { } shift
            && EndOf(yesterday, shift) > now
            && records.All(r => r.Day != yesterday)
                ? yesterday
                : today;
    }

    private static DateTime EndOf(DateOnly day, ShiftDay shift) =>
        day.AddDays(shift.EndsAt <= shift.StartsAt ? 1 : 0).ToDateTime(shift.EndsAt);
}
