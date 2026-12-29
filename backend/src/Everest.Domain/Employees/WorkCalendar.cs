namespace Everest.Domain.Employees;

/// <summary>
/// Which days count as working days: everything except the weekly days off and public holidays.
/// Admins and HR change it in the settings; leave is counted with it.
/// </summary>
public sealed class WorkCalendar
{
    /// <summary>Saturday and Sunday off, no holidays: the Turkish office week, used until settings say otherwise.</summary>
    public static readonly WorkCalendar Default = new([DayOfWeek.Saturday, DayOfWeek.Sunday], []);

    private readonly HashSet<DayOfWeek> _weekend;
    private readonly HashSet<DateOnly> _holidays;

    public WorkCalendar(IEnumerable<DayOfWeek> weekendDays, IEnumerable<DateOnly> holidays)
    {
        _weekend = [.. weekendDays];
        _holidays = [.. holidays];
    }

    public IReadOnlySet<DayOfWeek> WeekendDays => _weekend;

    public bool IsHoliday(DateOnly day) => _holidays.Contains(day);

    public bool IsWorkingDay(DateOnly day) => !_weekend.Contains(day.DayOfWeek) && !_holidays.Contains(day);

    /// <summary>Working days from <paramref name="from"/> to <paramref name="to"/>, both included.</summary>
    public int Between(DateOnly from, DateOnly to)
    {
        var count = 0;
        for (var day = from; day <= to; day = day.AddDays(1))
        {
            if (IsWorkingDay(day))
            {
                count++;
            }
        }

        return count;
    }
}
