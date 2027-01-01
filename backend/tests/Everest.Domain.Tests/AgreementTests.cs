using Everest.Domain.Applications;
using Everest.Domain.Common;
using Everest.Domain.Partners;
using Everest.Domain.Universities;

namespace Everest.Domain.Tests;

public class AgreementTests
{
    private static readonly DateOnly Jan1 = new(2027, 1, 1);
    private static readonly DateTimeOffset Now = new(2026, 12, 15, 9, 0, 0, TimeSpan.Zero);

    private static Agreement Terms(Agreement a, decimal rate = 15, RateKind kind = RateKind.Percent,
        CommissionBase basis = CommissionBase.TuitionFee, IEnumerable<AgreementDiscount>? discounts = null,
        IEnumerable<Guid>? universities = null, DateOnly? from = null, IEnumerable<AgreementRule>? rules = null)
    {
        a.SetTerms(from ?? a.EffectiveFrom, EffectiveBasis.ApplicationDate, null, Currency.USD, basis, kind, rate,
            rules ?? [], false, discounts ?? [], [EligibilityCondition.PaymentProof], CollectionType.Cash, universities ?? [], null, null);
        return a;
    }

    private static readonly AgreementSubject Syrian = new("SY", Degree.Bachelor, "Engineering", StudyLanguage.English, IntakeTerm.Fall, Guid.NewGuid());

    private static AgreementRule Rule(decimal rate, string[]? nationalities = null, Degree[]? degrees = null, string[]? faculties = null,
        StudyLanguage[]? languages = null, IntakeTerm[]? terms = null, RateKind kind = RateKind.Percent, Guid[]? universities = null) =>
        new([.. nationalities ?? []], [.. degrees ?? []], [.. faculties ?? []], [.. languages ?? []], [.. terms ?? []], kind, rate,
            [.. universities ?? []]);

    [Fact]
    public void The_first_rule_that_fits_the_student_decides_and_without_one_nothing_is_worked_out()
    {
        var partner = Partner.ForUniversity(new University("جامعة", "Turkey"));
        var fee = new Money(6000, Currency.USD);
        var a = Terms(partner.NewDraft(Currency.USD, Jan1), 15, rules:
        [
            Rule(900, nationalities: ["sy ", "IQ"], degrees: [Degree.Master], kind: RateKind.FixedAmount),
            Rule(20, faculties: ["engineering"], languages: [StudyLanguage.English], terms: [IntakeTerm.Fall]),
            Rule(10, degrees: [Degree.Bachelor]),
        ]);

        Assert.Equal(["SY", "IQ"], a.Rules[0].Nationalities);
        Assert.Equal(0, a.Rate); // the rules alone decide
        Assert.Equal(1200, a.Calculate(fee, null, Syrian)!.Amount);
        Assert.Equal(900, a.Calculate(fee, null, Syrian with { Degree = Degree.Master })!.Amount);
        Assert.Equal(600, a.Calculate(fee, null, Syrian with { Term = IntakeTerm.Spring })!.Amount);
        Assert.Equal(600, a.Calculate(fee, null, Syrian with { Faculty = null })!.Amount);

        // R04-02: no rule fits, so nothing is automatic.
        var other = new AgreementSubject(null, Degree.PhD, "Law", StudyLanguage.Turkish, IntakeTerm.Fall, Guid.NewGuid());
        Assert.False(a.Fits(other));
        Assert.Null(a.Calculate(fee, null, other));
        Assert.Equal((900m, 1200m), (a.Example(fee)!.Amount, a.Example(fee, 1)!.Amount));
    }

    [Fact]
    public void A_companys_rule_can_be_for_some_of_its_universities_only()
    {
        var company = Partner.Company("شركة", "Turkey");
        var (first, second, third) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var fee = new Money(6000, Currency.USD);
        var terms = Terms(company.NewDraft(Currency.USD, Jan1), 0, universities: [first, second, third], rules:
        [
            Rule(20, universities: [first, first]),
            Rule(900, degrees: [Degree.Master], kind: RateKind.FixedAmount, universities: [second]),
            Rule(10),
        ]);

        // R04-02: one company, a different commission at each university. The first rule that fits still decides.
        Assert.Equal([first], terms.Rules[0].Universities);
        Assert.Equal(1200, terms.Calculate(fee, null, Syrian with { UniversityId = first })!.Amount);
        Assert.Equal(900, terms.Calculate(fee, null, Syrian with { UniversityId = second, Degree = Degree.Master })!.Amount);
        Assert.Equal(600, terms.Calculate(fee, null, Syrian with { UniversityId = second })!.Amount);
        Assert.Equal(600, terms.Calculate(fee, null, Syrian with { UniversityId = third })!.Amount);

        // With no rule for the rest, a university it covers and names in no rule is worked out by hand.
        Terms(terms, 0, universities: [first, second], rules: [Rule(20, universities: [first])]);
        Assert.False(terms.Fits(Syrian with { UniversityId = second }));
        Assert.Null(terms.Calculate(fee, null, Syrian with { UniversityId = second }));

        // A rule names only universities the version covers. A university's own agreement is about one, and names none.
        Assert.Equal("rules[0].universities",
            Assert.Throws<DomainException>(() => Terms(terms, 0, universities: [first], rules: [Rule(20, universities: [second])])).Field);
        var own = Partner.ForUniversity(new University("جامعة", "Turkey"));
        Assert.Equal("rules[0].universities",
            Assert.Throws<DomainException>(() => Terms(own.NewDraft(Currency.USD, Jan1), 0, rules: [Rule(20, universities: [first])])).Field);

        // A rule written before universities could be named is about all of them.
        Assert.True(new AgreementRule([], [], [], [], [], RateKind.Percent, 10).Fits(Syrian with { UniversityId = third }));
    }

    [Fact]
    public void Every_rule_needs_its_commission_before_the_version_is_in_force()
    {
        var partner = Partner.ForUniversity(new University("جامعة", "Turkey"));
        var draft = partner.NewDraft(Currency.USD, Jan1);
        Terms(draft, 0, rules: [Rule(10), Rule(0, degrees: [Degree.PhD])]);
        Assert.Equal("rules[1].rate", Assert.Throws<DomainException>(() => partner.Activate(draft, Guid.NewGuid(), Now)).Field);
        Assert.Equal("rules[0].rate", Assert.Throws<DomainException>(() => Terms(draft, 0, rules: [Rule(101)])).Field);
        Assert.Equal("rules[0].nationalities", Assert.Throws<DomainException>(() => Terms(draft, 0, rules: [Rule(10, ["Syria"])])).Field);

        Terms(draft, 0, rules: [Rule(10)]);
        partner.Activate(draft, Guid.NewGuid(), Now);
        Assert.Equal(10, partner.NewDraft(Currency.USD, new DateOnly(2027, 9, 1)).Rules.Single().Rate); // copied with the rest
    }

    [Fact]
    public void Discounts_come_off_in_order_then_the_rate_applies()
    {
        var partner = Partner.ForUniversity(new University("جامعة", "Turkey"));
        var a = Terms(partner.NewDraft(Currency.USD, Jan1), discounts:
        [
            new AgreementDiscount("خصم مبكر", RateKind.Percent, 10),
            new AgreementDiscount("رسوم", RateKind.FixedAmount, 500),
        ]);

        // 10000 − 10% = 9000, − 500 = 8500, × 15% = 1275.
        Assert.Equal(new Money(1275, Currency.USD), a.Calculate(new Money(10000, Currency.USD), null, Syrian));
        Assert.Null(a.Calculate(new Money(10000, Currency.EUR), null, Syrian));
    }

    [Fact]
    public void A_fixed_amount_or_a_share_of_what_was_paid()
    {
        var partner = Partner.ForUniversity(new University("جامعة", "Turkey"));
        var fixedRate = Terms(partner.NewDraft(Currency.USD, Jan1), 1200, RateKind.FixedAmount);
        Assert.Equal(new Money(1200, Currency.USD), fixedRate.Calculate(new Money(9000, Currency.USD), null, Syrian));

        var other = Partner.ForUniversity(new University("جامعة 2", "Turkey"));
        var onPaid = Terms(other.NewDraft(Currency.USD, Jan1), 20, basis: CommissionBase.AmountPaid);
        Assert.Null(onPaid.Calculate(new Money(9000, Currency.USD), null, Syrian));
        Assert.Equal(new Money(600, Currency.USD), onPaid.Calculate(new Money(9000, Currency.USD), new Money(3000, Currency.USD), Syrian));
    }

    [Fact]
    public void A_version_in_force_is_locked_and_the_next_one_takes_over_the_day_after()
    {
        var partner = Partner.ForUniversity(new University("جامعة", "Turkey"));
        var v1 = Terms(partner.NewDraft(Currency.USD, Jan1));
        partner.Activate(v1, Guid.NewGuid(), Now);
        Assert.Equal(AgreementStatus.Active, v1.Status);
        Assert.Throws<DomainException>(() => Terms(v1, 20));

        var v2 = partner.NewDraft(Currency.USD, new DateOnly(2027, 9, 1));
        Assert.Equal(2, v2.Version);
        Assert.Equal(15, v2.Rate); // a copy of the terms to change
        Assert.Throws<DomainException>(() => partner.NewDraft(Currency.USD, Jan1));
        Terms(v2, 18);
        partner.Activate(v2, Guid.NewGuid(), Now);

        Assert.Equal(AgreementStatus.Ended, v1.Status);
        Assert.Equal(new DateOnly(2027, 8, 31), v1.EndsOn);
        Assert.Same(v2, partner.ActiveAgreement);
        Assert.Throws<DomainException>(() => partner.DeleteDraft(v1));
    }

    [Fact]
    public void A_version_needs_its_commission_and_a_company_its_universities()
    {
        var university = new University("جامعة", "Turkey");
        var company = Partner.Company("شركة وسيطة", "Turkey");
        var draft = company.NewDraft(Currency.USD, Jan1);
        Assert.Throws<DomainException>(() => company.Activate(draft, Guid.NewGuid(), Now));

        Terms(draft, 10);
        Assert.Throws<DomainException>(() => company.Activate(draft, Guid.NewGuid(), Now));
        Terms(draft, 10, universities: [university.Id]);
        company.Activate(draft, Guid.NewGuid(), Now);
        Assert.True(company.Covers(draft, university.Id));
        Assert.False(company.Covers(draft, Guid.NewGuid()));

        Assert.Throws<DomainException>(() => Terms(company.NewDraft(Currency.USD, Jan1.AddYears(1)), 120));
    }
}
