using Everest.Domain.Common;

namespace Everest.Domain.Employees;

/// <summary>One weekday's shift. One that ends at or before its start runs past midnight.</summary>
public sealed record ShiftDay(DayOfWeek Day, TimeOnly StartsAt, TimeOnly EndsAt)
{
    public int Minutes => (int)(EndsAt - StartsAt).TotalMinutes;
}

/// <summary>
/// An employee's weekly shifts from a date on (R09-01). Changing the shifts adds another one from its own date, so the
/// days before it keep the shifts they had.
/// </summary>
public class WorkSchedule : Entity
{
    public const int MaxBreakMinutes = 240;

    public Guid EmployeeId { get; private set; }

    public DateOnly EffectiveFrom { get; private set; }

    /// <summary>The days worked, Sunday first; a weekday left out is off.</summary>
    public List<ShiftDay> Days { get; private set; } = [];

    /// <summary>The break allowed in a shift.</summary>
    public int BreakMinutes { get; private set; }

    /// <summary>Who set it, or changed it last.</summary>
    public Guid SetById { get; private set; }

    private WorkSchedule()
    {
    }

    public WorkSchedule(Guid employeeId, DateOnly effectiveFrom, IEnumerable<ShiftDay> days, int breakMinutes, Guid setById, DateOnly today)
    {
        EmployeeId = employeeId;
        EffectiveFrom = effectiveFrom;
        Change(days, breakMinutes, setById, today);
    }

    /// <summary>Only a schedule that hasn't started before today: a past one is history.</summary>
    public void Change(IEnumerable<ShiftDay> days, int breakMinutes, Guid setById, DateOnly today)
    {
        if (EffectiveFrom < today)
        {
            throw new DomainException("A schedule starts today or later: past days keep the shifts they had.", "effectiveFrom");
        }

        var list = days.OrderBy(d => d.Day).ToList();
        if (list.Select(d => d.Day).Distinct().Count() != list.Count)
        {
            throw new DomainException("Each weekday can have one shift.", "days");
        }

        if (list.Any(d => d.StartsAt == d.EndsAt))
        {
            throw new DomainException("A shift can't start and end at the same time.", "days");
        }

        if (breakMinutes is < 0 or > MaxBreakMinutes || list.Any(d => d.Minutes <= breakMinutes))
        {
            throw new DomainException($"The break must be at most {MaxBreakMinutes} minutes and shorter than every shift.", "breakMinutes");
        }

        Days = list;
        BreakMinutes = breakMinutes;
        SetById = setById;
    }

    public ShiftDay? On(DateOnly day) => Days.FirstOrDefault(d => d.Day == day.DayOfWeek);

    /// <summary>The schedule in force on a day, among one employee's.</summary>
    public static WorkSchedule? InForce(IEnumerable<WorkSchedule> schedules, DateOnly day) =>
        schedules.Where(s => s.EffectiveFrom <= day).MaxBy(s => s.EffectiveFrom);
}
