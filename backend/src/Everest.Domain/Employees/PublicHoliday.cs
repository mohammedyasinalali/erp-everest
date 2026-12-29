using Everest.Domain.Common;

namespace Everest.Domain.Employees;

/// <summary>An official holiday (one day or a few, e.g. a three-day Eid). Not counted as working days.</summary>
public class PublicHoliday : Entity
{
    public string Name { get; private set; } = null!;

    public DateOnly StartsOn { get; private set; }

    public DateOnly EndsOn { get; private set; }

    private PublicHoliday()
    {
    }

    public PublicHoliday(string name, DateOnly startsOn, DateOnly endsOn)
    {
        if (endsOn < startsOn)
        {
            throw new DomainException("A holiday must end on or after its first day.", "endsOn");
        }

        if (endsOn.DayNumber - startsOn.DayNumber >= 31)
        {
            throw new DomainException("A holiday can't be longer than a month.", "endsOn");
        }

        Name = Guard.Required(name, nameof(Name));
        StartsOn = startsOn;
        EndsOn = endsOn;
    }

    public IEnumerable<DateOnly> Days()
    {
        for (var day = StartsOn; day <= EndsOn; day = day.AddDays(1))
        {
            yield return day;
        }
    }
}
