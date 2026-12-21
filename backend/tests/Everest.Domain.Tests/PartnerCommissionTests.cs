using Everest.Domain.Applications;
using Everest.Domain.Common;
using Everest.Domain.Partners;
using Everest.Domain.Students;
using Everest.Domain.Universities;

namespace Everest.Domain.Tests;

public class PartnerCommissionTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 15, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2026, 12, 15);
    private static readonly Guid Finance = Guid.NewGuid();
    private static readonly Guid Deputy = Guid.NewGuid();

    private static (StudentApplication Application, Agreement Agreement) Routed(decimal fee = 8000, decimal rate = 25)
    {
        var university = new University("جامعة", "Turkey");
        var partner = Partner.ForUniversity(university);
        var agreement = partner.NewDraft(Currency.USD, new DateOnly(2026, 1, 1));
        agreement.SetTerms(agreement.EffectiveFrom, EffectiveBasis.ApplicationDate, null, Currency.USD, CommissionBase.TuitionFee,
            RateKind.Percent, rate, [], [EligibilityCondition.PaymentProof, EligibilityCondition.EnrollmentConfirmed],
            CollectionType.Cash, [], null, null);
        partner.Activate(agreement, Deputy, Now);

        var program = new UniversityProgram(university, "Medicine", Degree.Bachelor, StudyLanguage.English,
            new ProgramFees(Currency.USD, fee, null, null, null, null));
        var application = new StudentApplication(new Student("طالب"), program, 2027, IntakeTerm.Fall, new Money(fee, Currency.USD), null, Now);
        return (application, agreement);
    }

    private static PartnerCommission Confirmed(decimal amount)
    {
        var (application, agreement) = Routed();
        var commission = PartnerCommission.Open(application, agreement);
        commission.SetConditions([EligibilityCondition.PaymentProof, EligibilityCondition.EnrollmentConfirmed]);
        commission.Confirm(amount, "حسب كشف الجامعة", Deputy, Now, Today);
        return commission;
    }

    [Fact]
    public void It_moves_from_expected_to_met_with_the_agreements_conditions()
    {
        var (application, agreement) = Routed();
        var commission = PartnerCommission.Open(application, agreement);

        Assert.Equal(2000, commission.Calculated); // 8000 × 25%
        Assert.Equal(2000, commission.Total);
        Assert.Equal(PartnerCommissionStatus.Expected, commission.Status);

        commission.SetConditions([EligibilityCondition.PaymentProof]);
        Assert.Equal(PartnerCommissionStatus.Conditional, commission.Status);

        Assert.Throws<DomainException>(() => commission.Confirm(null, null, Deputy, Now, Today));
        Assert.Throws<DomainException>(() => commission.SetConditions([EligibilityCondition.LanguagePassed]));

        commission.SetConditions([EligibilityCondition.EnrollmentConfirmed, EligibilityCondition.PaymentProof]);
        Assert.Equal(PartnerCommissionStatus.Met, commission.Status);

        commission.Confirm(null, null, Deputy, Now, Today);
        Assert.Equal(PartnerCommissionStatus.Confirmed, commission.Status);
        Assert.Equal(2000, commission.ConfirmedAmount);

        // Confirmed means locked: the conditions and amounts can't move any more.
        Assert.Throws<DomainException>(() => commission.SetConditions([]));
        Assert.Throws<DomainException>(() => commission.SetAmounts(1, 0, 0, null, "x", Finance, Now, Today));
    }

    [Fact]
    public void An_amount_different_from_the_agreement_keeps_the_difference_the_reason_and_who()
    {
        var (application, agreement) = Routed(4000);
        var commission = PartnerCommission.Open(application, agreement);
        Assert.Equal(1000, commission.Calculated);

        // R05-01: entering something other than the agreement needs a reason.
        Assert.Throws<CommissionReasonRequired>(() => commission.SetAmounts(1200, 0, 0, null, null, Finance, Now, Today));

        // The spec's example: 4000 × 25% = 1000, then the 10% tax taken off ÷ 1.10 = 909.09.
        commission.SetAmounts(1000, 90.91m, 0, new DateOnly(2027, 3, 1), null, Finance, Now, Today);
        Assert.Equal(909.09m, commission.Total);
        Assert.Null(commission.ExceptionReason);
        Assert.Equal(Finance, commission.EnteredById);

        commission.SetAmounts(1100, 0, 0, null, "اتفاق خاص مع الجامعة لهالطالب", Finance, Now, Today);
        Assert.Equal(1000, commission.Calculated);
        Assert.Equal(1100, commission.Gross);
        Assert.Equal("اتفاق خاص مع الجامعة لهالطالب", commission.ExceptionReason);

        Assert.Throws<DomainException>(() => commission.SetAmounts(100, 200, 0, null, "x", Finance, Now, Today));
    }

    [Fact]
    public void A_lower_entitlement_keeps_the_date_it_went_down()
    {
        var (application, agreement) = Routed();
        var commission = PartnerCommission.Open(application, agreement);
        commission.SetAmounts(2000, 0, 300, null, null, Finance, Now, Today);
        Assert.Null(commission.ReducedOn);

        commission.SetAmounts(1500, 0, 0, null, "الجامعة خفضت النسبة", Finance, Now, new DateOnly(2027, 2, 1));
        Assert.Equal(2300, commission.ReducedFrom);
        Assert.Equal(new DateOnly(2027, 2, 1), commission.ReducedOn);
    }

    [Fact]
    public void Collections_in_cash_and_scholarships_count_once_and_never_go_past_what_is_owed()
    {
        // R05-03: a 2000 claim, 800 collected in cash and 700 as a scholarship: 500 remains.
        var commission = Confirmed(2000);
        commission.Invoice("INV-27-001", Today);
        Assert.Equal(PartnerCommissionStatus.Invoiced, commission.Status);

        commission.Collect(CollectionType.Cash, 800, Today, null, Finance, Now);
        Assert.Equal(PartnerCommissionStatus.PartlyCollected, commission.Status);
        commission.Collect(CollectionType.Scholarships, 700, Today, "منحة 50%", Finance, Now);

        Assert.Equal(500, commission.Outstanding);
        Assert.Equal(800, commission.Collections.Where(c => c.Kind == CollectionType.Cash).Sum(c => c.Amount));

        Assert.Throws<DomainException>(() => commission.Collect(CollectionType.Cash, 600, Today, null, Finance, Now));

        commission.Collect(CollectionType.RestrictedBalance, 500, Today, null, Finance, Now);
        Assert.Equal(PartnerCommissionStatus.Collected, commission.Status);
        Assert.Equal(0, commission.Outstanding);
    }

    [Fact]
    public void A_refusal_opens_a_claim_and_only_a_decision_settles_it()
    {
        var commission = Confirmed(2000);
        commission.Collect(CollectionType.Cash, 500, Today, null, Finance, Now);

        var claim = commission.OpenReview(ClaimReason.PartnerRejected, "الجامعة رفضت دفع الباقي: الطالب انسحب", Finance, Now);
        Assert.Equal(PartnerCommissionStatus.UnderReview, commission.Status);
        Assert.Throws<DomainException>(() => commission.Collect(CollectionType.Cash, 100, Today, null, Finance, Now));
        Assert.Throws<DomainException>(() => commission.OpenReview(ClaimReason.PartnerDisputed, "مرة تانية", Finance, Now));

        // The loss can't be more than what is still outstanding, and a decision needs a note.
        Assert.Throws<DomainException>(() => commission.Decide(claim, ClaimDecision.LossApproved, 1600, false, "x", Deputy, Now));
        Assert.Throws<DomainException>(() => commission.Decide(claim, ClaimDecision.LossApproved, 1500, false, null, Deputy, Now));

        commission.Decide(claim, ClaimDecision.LossApproved, 1500, true, "خسارة معتمدة، تسترد من الوكيل حسب الاتفاق", Deputy, Now);
        Assert.Equal(PartnerCommissionStatus.Closed, commission.Status);
        Assert.Equal(1500, commission.Losses);
        Assert.Equal(0, commission.Outstanding);
        Assert.True(claim.RecoverFromAgent);
    }

    [Fact]
    public void A_restored_claim_puts_the_commission_back_where_it_was()
    {
        var commission = Confirmed(2000);
        commission.Collect(CollectionType.Cash, 500, Today, null, Finance, Now);
        var claim = commission.OpenReview(ClaimReason.PartnerDisputed, "الجامعة بتقول النسبة 20%", Finance, Now);

        commission.Decide(claim, ClaimDecision.Restored, null, false, "الاتفاقية واضحة: 25%", Deputy, Now);
        Assert.Equal(PartnerCommissionStatus.PartlyCollected, commission.Status);
        Assert.Null(claim.ApprovedLoss);
        Assert.Equal(1500, commission.Outstanding);
    }

    [Fact]
    public void A_new_route_prices_it_again_until_the_deputy_confirms()
    {
        var (application, agreement) = Routed();
        var commission = PartnerCommission.Open(application, agreement);
        commission.SetConditions([EligibilityCondition.PaymentProof]);

        var (_, other) = Routed(rate: 10);
        commission.Reroute(other, application.Fee, null, Today);
        Assert.Equal(800, commission.Total);
        Assert.Equal(PartnerCommissionStatus.Conditional, commission.Status); // the met condition still counts
        Assert.Equal(2000, commission.ReducedFrom);

        commission.Reprice(new Money(9000, Currency.USD), null, Today);
        Assert.Equal(900, commission.Total);

        commission.SetConditions([EligibilityCondition.PaymentProof, EligibilityCondition.EnrollmentConfirmed]);
        commission.Confirm(null, null, Deputy, Now, Today);
        Assert.Throws<DomainException>(() => commission.Reroute(agreement, application.Fee, null, Today));
        commission.Reprice(new Money(4000, Currency.USD), null, Today);
        Assert.Equal(900, commission.Entitlement); // a confirmed amount doesn't follow the fee
    }
}
