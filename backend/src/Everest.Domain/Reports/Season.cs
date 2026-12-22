using Everest.Domain.Common;

namespace Everest.Domain.Reports;

/// <summary>
/// A recruiting season and its target (R12-01, R12-02). Its dates and whether the target counts people or registrations
/// are still for the CEO to decide, so both are set here and the dashboard shows both measures side by side.
/// </summary>
public class Season : Entity
{
    public const int MaxNameLength = 60;

    public string Name { get; private set; } = null!;

    public DateOnly StartsOn { get; private set; }

    /// <summary>The last day of the season, inclusive.</summary>
    public DateOnly EndsOn { get; private set; }

    /// <summary>How many to register this season, e.g. 4000.</summary>
    public int Target { get; private set; }

    private Season()
    {
    }

    public Season(string name, DateOnly startsOn, DateOnly endsOn, int target) => Set(name, startsOn, endsOn, target);

    public void Update(string name, DateOnly startsOn, DateOnly endsOn, int target) => Set(name, startsOn, endsOn, target);

    /// <summary>Days from the start up to and including <paramref name="day"/>, never beyond the season.</summary>
    public int DaysElapsed(DateOnly day) =>
        day < StartsOn ? 0 : Math.Min(day.DayNumber, EndsOn.DayNumber) - StartsOn.DayNumber + 1;

    /// <summary>Days left after <paramref name="day"/>, counting it as already worked when it falls in the season.</summary>
    public int DaysLeft(DateOnly day) => day >= EndsOn ? 0 : EndsOn.DayNumber - Math.Max(day.DayNumber, StartsOn.DayNumber - 1);

    public bool Overlaps(DateOnly startsOn, DateOnly endsOn) => startsOn <= EndsOn && endsOn >= StartsOn;

    private void Set(string name, DateOnly startsOn, DateOnly endsOn, int target)
    {
        name = Guard.Required(name, nameof(Name));
        if (name.Length > MaxNameLength)
        {
            throw new DomainException("The season's name is too long.", "name");
        }

        if (endsOn <= startsOn)
        {
            throw new DomainException("A season ends after it starts.", "endsOn");
        }

        if (target <= 0)
        {
            throw new DomainException("The target must be above zero.", "target");
        }

        Name = name;
        StartsOn = startsOn;
        EndsOn = endsOn;
        Target = target;
    }
}

/// <summary>
/// The daily registrations still needed to reach a target (the spec's "التسجيل اليومي" rule): the positive remainder
/// divided by the days left, rounded up. Zero once reached; once the season is over, the shortfall instead.
/// </summary>
public readonly record struct TargetPace(int Target, int Achieved, int DaysLeft)
{
    public int Remaining => Math.Max(0, Target - Achieved);

    public bool Reached => Achieved >= Target;

    public bool Ended => DaysLeft <= 0;

    /// <summary>Null after the season ended: there's no daily rate, only <see cref="Shortfall"/>.</summary>
    public int? RequiredDaily => Reached ? 0 : Ended ? null : (Remaining + DaysLeft - 1) / DaysLeft;

    public int Shortfall => Ended ? Remaining : 0;
}
