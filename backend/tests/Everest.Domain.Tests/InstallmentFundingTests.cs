using Everest.Domain.Common;
using Everest.Domain.Students;

namespace Everest.Domain.Tests;

/// <summary>How an installment is covered (owner spec R02-04).</summary>
public class InstallmentFundingTests
{
    private static readonly DateOnly Day = new(2026, 12, 1);
    private static readonly Guid Finance = Guid.NewGuid();

    private static Installment Installment(decimal amount = 1500) => TestData.Enrollment().AddInstallment(TestData.Usd(amount), Day);

    private static InstallmentFunding Split(Installment installment, decimal student, decimal cashback, decimal advance, DateOnly? due = null) =>
        new(installment, Guid.NewGuid(), student, cashback, advance, due ?? (advance > 0 ? Day.AddDays(30) : null), null, null, null, Finance);

    [Fact]
    public void The_university_is_owed_what_the_student_the_cashback_and_the_advance_leave()
    {
        // R02-04 acceptance: 500 + 200 cashback + 300 advance on 1500: Everest is owed 300, the university 500.
        var installment = Installment();
        var split = Split(installment, 500, 200, 300);
        Assert.Equal((300m, 500m), (split.Advance, split.UniversityRemaining(installment.Amount.Amount)));
        Assert.Equal(Currency.USD, split.Currency);
    }

    [Fact]
    public void The_parts_never_pass_the_installment_and_an_advance_needs_its_day()
    {
        var installment = Installment();
        Assert.Throws<DomainException>(() => Split(installment, 1000, 200, 301));
        Assert.Throws<DomainException>(() => Split(installment, -1, 0, 0));
        Assert.Throws<DomainException>(() => Split(installment, 0.001m, 0, 0));
        Assert.Throws<DomainException>(() => new InstallmentFunding(installment, Guid.NewGuid(), 0, 0, 300, null, null, null, null, Finance));
        Assert.Equal(0m, Split(installment, 1000, 200, 300).UniversityRemaining(1500));
    }

    [Fact]
    public void An_owed_advance_is_fixed_but_the_rest_can_change()
    {
        var installment = Installment();
        var split = Split(installment, 500, 200, 300);
        split.Owe(Guid.NewGuid());
        Assert.Throws<DomainException>(() => split.Owe(Guid.NewGuid()));
        Assert.Throws<DomainException>(() => split.Update(1500, 500, 200, 400, split.AdvanceDueOn, null, null, null));
        Assert.Throws<DomainException>(() => split.Update(1500, 500, 200, 300, Day.AddDays(60), null, null, null));

        // Moving the student's part and the cashback around in one go is checked on the end result.
        split.Update(1500, 900, 0, 300, split.AdvanceDueOn, null, "أبو أحمد", null);
        Assert.Equal((900m, 0m, 300m, "أبو أحمد"), (split.StudentShare, split.Cashback, split.UniversityRemaining(1500), split.Guarantors));
        Assert.Throws<DomainException>(() => Split(installment, 500, 0, 0).Owe(Guid.NewGuid()));
    }

    [Fact]
    public void A_late_advance_is_alerted_once_a_day()
    {
        var split = Split(Installment(), 0, 0, 300, Day);
        Assert.False(split.AdvanceLate(Day));
        Assert.True(split.AdvanceLate(Day.AddDays(1)));
        Assert.True(split.MarkAlerted(Day.AddDays(1)));
        Assert.False(split.MarkAlerted(Day.AddDays(1)));
        Assert.True(split.MarkAlerted(Day.AddDays(2)));
    }
}
