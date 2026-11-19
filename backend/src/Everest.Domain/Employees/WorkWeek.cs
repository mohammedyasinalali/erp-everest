using Everest.Domain.Common;

namespace Everest.Domain.Employees;

/// <summary>The company's weekly days off (one row for the whole company).</summary>
public class WorkWeek : Entity
{
    public List<DayOfWeek> WeekendDays { get; private set; } = [DayOfWeek.Saturday, DayOfWeek.Sunday];

    public void SetWeekend(IEnumerable<DayOfWeek> days)
    {
        var distinct = days.Distinct().OrderBy(d => d).ToList();
        if (distinct.Count >= 7)
        {
            throw new DomainException("At least one day of the week must be a working day.");
        }

        WeekendDays = distinct;
    }
}
