using Everest.Domain.Common;
using Everest.Domain.Universities;

namespace Everest.Domain.Tests;

public class ProgramTests
{
    private static readonly University Aydin = new("Istanbul Aydın University", "Turkey", "Istanbul");

    private static ProgramFees Usd(decimal annual, decimal? advance = null) =>
        new(Currency.USD, annual, advance, null, null, null);

    private static UniversityProgram Bachelor(ProgramFees? fees = null) =>
        new(Aydin, "Computer Engineering", Degree.Bachelor, StudyLanguage.English, fees ?? Usd(6500));

    private static void Update(UniversityProgram p, Degree degree, bool? thesis, ProgramFees? fees = null, string name = "Computer Engineering", string? faculty = null) =>
        p.Update(Aydin, name, faculty, degree, StudyLanguage.English, null, fees ?? Usd(6500), thesis,
            distance: false, evening: false, ProgramStatus.Available, null, null, null);

    [Fact]
    public void Thesis_is_only_for_masters()
    {
        var program = Bachelor();
        Assert.Throws<DomainException>(() => Update(program, Degree.Bachelor, thesis: true));

        Update(program, Degree.Master, thesis: true);
        Assert.True(program.Thesis);
    }

    [Fact]
    public void Annual_fee_must_be_positive()
    {
        Assert.Throws<DomainException>(() => Bachelor(Usd(0)));
    }

    [Fact]
    public void Advance_payment_cannot_exceed_annual_fee()
    {
        Assert.Throws<DomainException>(() => Bachelor(Usd(6500, 6600)));

        var program = Bachelor(Usd(6500, 5850));
        Assert.Equal(5850, program.EffectiveFee);
    }

    [Fact]
    public void Effective_fee_is_annual_without_advance()
    {
        Assert.Equal(6500, Bachelor().EffectiveFee);
    }

    [Fact]
    public void Name_and_faculty_are_trimmed()
    {
        var program = Bachelor();
        Update(program, Degree.Bachelor, null, name: "  Computer Engineering ", faculty: " Engineering ");
        Assert.Equal("Computer Engineering", program.Name);
        Assert.Equal("Engineering", program.Faculty);
    }

    [Fact]
    public void Fees_need_at_most_two_decimals()
    {
        Assert.Throws<DomainException>(() => Bachelor(new ProgramFees(Currency.USD, 6500, null, 100.001m, null, null)));
    }
}
