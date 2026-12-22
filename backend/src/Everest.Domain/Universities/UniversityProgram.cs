using Everest.Domain.Common;

namespace Everest.Domain.Universities;

/// <summary>
/// A major taught at a university, with its fees: one row of the fees catalog agents browse.
/// The same major in two languages (or evening / distance variants) is two programs.
/// </summary>
public class UniversityProgram : Entity
{
    public Guid UniversityId { get; private set; }

    public University University { get; private set; } = null!;

    public string Name { get; private set; } = null!;

    public string? Faculty { get; private set; }

    public Degree Degree { get; private set; }

    public StudyLanguage Language { get; private set; }

    /// <summary>Extra detail shown after the title, e.g. "70%TR-30%EN".</summary>
    public string? LanguageNote { get; private set; }

    public Currency Currency { get; private set; }

    public decimal AnnualFee { get; private set; }

    public decimal? AdvancePaymentFee { get; private set; }

    public decimal? PrepSchoolFee { get; private set; }

    public decimal? Deposit { get; private set; }

    public string? FeesNote { get; private set; }

    /// <summary>Masters only: with a thesis (true) or without (false). Null for other degrees.</summary>
    public bool? Thesis { get; private set; }

    public bool Distance { get; private set; }

    public bool Evening { get; private set; }

    public ProgramStatus Status { get; private set; } = ProgramStatus.Available;

    public decimal? DurationYears { get; private set; }

    public string? AcademicYear { get; private set; }

    /// <summary>Staff only; never shown to agents.</summary>
    public string? Notes { get; private set; }

    /// <summary>What the student pays: the advance-payment price when there is one.</summary>
    public decimal EffectiveFee => AdvancePaymentFee ?? AnnualFee;

    /// <summary>The lowest price sales may offer without the sales manager's approval (R02-02). None: the fee itself.</summary>
    public decimal? SalesFloor { get; private set; }

    /// <summary>The floor in force: never above the fee.</summary>
    public decimal MinimumPrice => Math.Min(SalesFloor ?? EffectiveFee, EffectiveFee);

    public void SetSalesFloor(decimal? floor)
    {
        if (floor is { } value)
        {
            _ = new Money(value, Currency);
            if (value <= 0 || value > EffectiveFee)
            {
                throw new DomainException("The minimum price must be more than zero and not above the fee.");
            }
        }

        SalesFloor = floor;
    }

    public ProgramFees Fees => new(Currency, AnnualFee, AdvancePaymentFee, PrepSchoolFee, Deposit, FeesNote);

    private UniversityProgram()
    {
    }

    public UniversityProgram(University university, string name, Degree degree, StudyLanguage language, ProgramFees fees)
    {
        Update(university, name, null, degree, language, null, fees, null, false, false, ProgramStatus.Available, null, null, null);
    }

    public void Update(
        University university,
        string name,
        string? faculty,
        Degree degree,
        StudyLanguage language,
        string? languageNote,
        ProgramFees fees,
        bool? thesis,
        bool distance,
        bool evening,
        ProgramStatus status,
        decimal? durationYears,
        string? academicYear,
        string? notes)
    {
        fees.Validate();
        if (thesis is not null && degree != Degree.Master)
        {
            throw new DomainException("Thesis / non-thesis only applies to master's programs.", "thesis");
        }

        if (durationYears is <= 0 or > 10)
        {
            throw new DomainException("Duration must be between 0 and 10 years.", "durationYears");
        }

        University = university;
        UniversityId = university.Id;
        Name = Guard.Required(name, nameof(Name));
        Faculty = Guard.Optional(faculty);
        Degree = degree;
        Language = language;
        LanguageNote = Guard.Optional(languageNote);
        Currency = fees.Currency;
        AnnualFee = fees.AnnualFee;
        AdvancePaymentFee = fees.AdvancePayment;
        PrepSchoolFee = fees.PrepSchool;
        Deposit = fees.Deposit;
        FeesNote = Guard.Optional(fees.Note);
        Thesis = thesis;
        Distance = distance;
        Evening = evening;
        Status = status;
        DurationYears = durationYears;
        AcademicYear = Guard.Optional(academicYear);
        Notes = Guard.Optional(notes);
    }
}
