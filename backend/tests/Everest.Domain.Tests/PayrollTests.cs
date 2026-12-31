using Everest.Domain.Common;
using Everest.Domain.Payroll;

namespace Everest.Domain.Tests;

/// <summary>Payroll rules (owner spec R09-02, R09-03). Every figure here is made up.</summary>
public class PayrollTests
{
    private static readonly DateTimeOffset At = new(2026, 11, 16, 9, 0, 0, TimeSpan.Zero);
    private static readonly Guid Ceo = Guid.NewGuid();
    private static readonly Guid Employee = Guid.NewGuid();
    private static readonly DateOnly October = new(2026, 10, 1);

    private static PayContract Contract(decimal monthly, DateOnly from, bool approve = true, Currency currency = Currency.USD, int delay = 5)
    {
        var contract = new PayContract(Employee, from, monthly, currency, delay, null, Ceo);
        if (approve)
        {
            contract.Decide(true, Ceo, At, null);
        }

        return contract;
    }

    private static PayItem Item(PayItemKind kind, decimal amount, bool approve = true)
    {
        var item = new PayItem(Employee, October, kind, amount, Currency.USD, "made up", Ceo);
        if (approve)
        {
            item.Decide(true, Ceo, At, null);
        }

        return item;
    }

    [Fact]
    public void A_month_is_paid_on_its_actual_days()
    {
        // R09-02: a probation salary of 3100 for a 31-day month, starting on the 17th, gives 1500 for 15 days.
        var draft = PayCalculator.Draft(October, new DateOnly(2026, 10, 17), null, [Contract(3100, new DateOnly(2026, 10, 17))], [], [])!;
        Assert.Equal((31, 15, 1500m), (draft.DaysInMonth, draft.PaidDays, draft.Net));

        // A whole month is the monthly salary, whatever its length.
        var november = PayCalculator.Draft(new DateOnly(2026, 11, 1), new DateOnly(2026, 1, 1), null, [Contract(3000, new DateOnly(2026, 1, 1))], [], [])!;
        Assert.Equal((30, 3000m), (november.PaidDays, november.Net));
    }

    [Fact]
    public void Only_approved_contracts_count_and_a_new_version_takes_over_from_its_day()
    {
        Assert.Null(PayCalculator.Draft(October, new DateOnly(2026, 1, 1), null, [Contract(3100, new DateOnly(2026, 1, 1), approve: false)], [], []));

        // 3100 for the first 20 days, then 4650 for the last 11; the pending raise doesn't count.
        var draft = PayCalculator.Draft(October, new DateOnly(2026, 1, 1), null,
            [Contract(3100, new DateOnly(2026, 1, 1)), Contract(4650, new DateOnly(2026, 10, 21)), Contract(9999, new DateOnly(2026, 10, 25), approve: false)],
            [], [])!;
        Assert.Equal([2000m, 1650m], draft.Lines.Select(l => l.Amount));
        Assert.Equal([20, 11], draft.Lines.Select(l => l.Days!.Value));
        Assert.Equal(3650m, draft.Net);

        // Leaving on the 10th, with approved unpaid leave on the 3rd and 4th: 8 paid days.
        var leaving = PayCalculator.Draft(October, new DateOnly(2026, 1, 1), new DateOnly(2026, 10, 10), [Contract(3100, new DateOnly(2026, 1, 1))],
            [(new DateOnly(2026, 10, 3), new DateOnly(2026, 10, 4))], [])!;
        Assert.Equal((8, 800m), (leaving.PaidDays, leaving.Net));
    }

    [Fact]
    public void A_management_contract_keeps_salary_drawing_share_and_guarantee_apart()
    {
        PayContract Terms(decimal salary, decimal drawing, decimal? share, string? basis, decimal? guarantee) =>
            new(Employee, new DateOnly(2027, 1, 1), salary, Currency.USD, 5, null, Ceo, drawing, share, basis, guarantee);

        // A drawing or a guarantee is about a share, and a share says of what.
        Assert.Equal("sharePercent", Assert.Throws<DomainException>(() => Terms(3100, 500, null, null, null)).Field);
        Assert.Equal("sharePercent", Assert.Throws<DomainException>(() => Terms(3100, 0, null, null, 900)).Field);
        Assert.Equal("sharePercent", Assert.Throws<DomainException>(() => Terms(3100, 0, 101, "profit", null)).Field);
        Assert.Equal("shareBasis", Assert.Throws<DomainException>(() => Terms(3100, 0, 10, null, null)).Field);
        Assert.Equal("monthlyAmount", Assert.Throws<DomainException>(() => Terms(0, 0, null, null, null)).Field);
        Assert.Equal(0, Terms(0, 0, 10, "profit", null).MonthlyAmount);

        var contract = Terms(3100, 620, 10, "Season profit after costs", 2000);
        var (january, march, april) = (new DateOnly(2027, 1, 1), new DateOnly(2027, 3, 1), new DateOnly(2027, 4, 1));
        // Only an approved contract gives a share.
        Assert.Throws<DomainException>(() => contract.ShareOf(30000, january, march, 0));
        contract.Decide(true, Ceo, At, null);

        // Fifteen days of January: each on its own line.
        var draft = PayCalculator.Draft(january, new DateOnly(2027, 1, 17), null, [contract], [], [])!;
        Assert.Equal([(PayLineKind.Salary, 1500m), (PayLineKind.Drawing, 300m)], draft.Lines.Select(l => (l.Kind, l.Amount)));

        // 10% of 30000 less 1860 drawn; a poor season or a loss gives the guarantee.
        Assert.Equal((3000m, 1140m), (contract.ShareOf(30000, january, march, 1860).Share, contract.ShareOf(30000, january, march, 1860).Due));
        Assert.Equal((0m, 140m), (contract.ShareOf(-5000, january, march, 1860).Share, contract.ShareOf(-5000, january, march, 1860).Due));

        var share = PayItem.ShareOf(contract, april, contract.ShareOf(30000, january, march, 1860), "First quarter", Ceo);
        Assert.Equal((PayItemKind.Share, 1140m, 1140m), (share.Kind, share.Amount, share.Effect));
        Assert.Equal("shareTo", Assert.Throws<DomainException>(() => PayItem.ShareOf(contract, march, contract.ShareOf(30000, january, march, 0), "Q1", Ceo)).Field);
        Assert.Equal("profit", Assert.Throws<DomainException>(() => PayItem.ShareOf(contract, april, contract.ShareOf(10000, january, march, 2000), "Q1", Ceo)).Field);
        // Never typed in by hand.
        Assert.Equal("kind", Assert.Throws<DomainException>(() => new PayItem(Employee, april, PayItemKind.Share, 900, Currency.USD, "x", Ceo)).Field);
    }

    [Fact]
    public void A_contested_or_unapproved_item_is_never_carried()
    {
        var overtime = Item(PayItemKind.Overtime, 200);
        var incentive = Item(PayItemKind.Incentive, 500);
        incentive.Dispute("the target is contested");
        var pending = Item(PayItemKind.Incentive, 300, approve: false);
        var deduction = Item(PayItemKind.Deduction, 100);
        var draft = PayCalculator.Draft(October, new DateOnly(2026, 1, 1), null, [Contract(3100, new DateOnly(2026, 1, 1))], [],
            [overtime, incentive, pending, deduction])!;
        Assert.Equal((3300m, 100m, 3200m), (draft.Gross, draft.Deductions, draft.Net));
        Assert.DoesNotContain(draft.Lines, l => l.ItemId == incentive.Id || l.ItemId == pending.Id);

        // Settled and approved, it counts.
        incentive.SettleDispute();
        Assert.True(incentive.Counts);
        Assert.Throws<DomainException>(() => incentive.SettleDispute());
        Assert.Throws<DomainException>(() => pending.Decide(false, Ceo, At, " "));
    }

    [Fact]
    public void A_contested_item_moves_on_with_the_close_and_ends_settled_or_refused()
    {
        var november = October.AddMonths(1);
        var contract = Contract(3100, new DateOnly(2026, 1, 1));
        var incentive = Item(PayItemKind.Incentive, 500);

        // Only what's contested moves into the next month, and only forward.
        Assert.Throws<DomainException>(() => incentive.CarryTo(november));
        incentive.Dispute("the target is contested");
        Assert.Throws<DomainException>(() => incentive.CarryTo(October));
        Assert.Throws<DomainException>(() => incentive.CarryTo(new DateOnly(2026, 11, 2)));
        incentive.CarryTo(november);
        Assert.Equal((november, true, false), (incentive.Month, incentive.Disputed, incentive.Counts));

        // It was never paid with October; settled, it's paid with November.
        incentive.SettleDispute();
        var before = PayCalculator.Draft(October, new DateOnly(2026, 1, 1), null, [contract], [], [incentive])!;
        var after = PayCalculator.Draft(november, new DateOnly(2026, 1, 1), null, [contract], [], [incentive])!;
        Assert.Equal((3100m, 3600m), (before.Net, after.Net));

        // What was approved is refused only while it's contested, with a reason: that ends the dispute against it.
        var bonus = Item(PayItemKind.Incentive, 300);
        Assert.Throws<DomainException>(() => bonus.Decide(false, Ceo, At, "not due"));
        bonus.Dispute("the count is contested");
        Assert.Throws<DomainException>(() => bonus.Decide(true, Ceo, At, null));
        Assert.Equal("note", Assert.Throws<DomainException>(() => bonus.Decide(false, Ceo, At, " ")).Field);
        bonus.Decide(false, Ceo, At, "the target wasn't met");
        Assert.Equal((PayApproval.Rejected, false, false), (bonus.Approval, bonus.Disputed, bonus.Counts));

        // Refused, there's nothing left to contest or to carry.
        Assert.Throws<DomainException>(() => bonus.Dispute("again"));
        Assert.Throws<DomainException>(() => bonus.CarryTo(november));
    }

    [Fact]
    public void A_closed_payslip_never_changes_and_is_corrected_by_a_linked_adjustment()
    {
        var overtime = Item(PayItemKind.Overtime, 200);
        var draft = PayCalculator.Draft(October, new DateOnly(2026, 1, 1), null, [Contract(3100, new DateOnly(2026, 1, 1), delay: 10)], [], [overtime])!;
        var payslip = new Payslip(Employee, October, draft, [overtime], Ceo);
        Assert.Equal(new DateOnly(2026, 11, 10), payslip.DueOn);
        Assert.Equal(payslip.Id, overtime.PayslipId);
        // Posted items can't be decided, contested or settled again.
        Assert.Throws<DomainException>(() => overtime.Dispute("late"));

        var adjustment = new PayAdjustment(payslip, -150, "overtime was counted twice", Ceo);
        Assert.Equal(Currency.USD, adjustment.Currency);
        Assert.Throws<DomainException>(() => adjustment.LinkObligation(Guid.NewGuid()));
        adjustment.Decide(true, Ceo, At, null);
        adjustment.LinkObligation(Guid.NewGuid());
        Assert.Equal(3300m, payslip.Net);
        Assert.Throws<DomainException>(() => new PayAdjustment(payslip, 0, "nothing", Ceo));
    }

    [Fact]
    public void Contracts_and_months_check_their_rules()
    {
        Assert.Throws<DomainException>(() => new PayContract(Employee, October, 3000, Currency.USD, 0, null, Ceo));
        Assert.Throws<DomainException>(() => new PayContract(Employee, October, 3000, Currency.USD, 16, null, Ceo));
        Assert.Throws<DomainException>(() => new PayContract(Employee, October, 0, Currency.USD, 5, null, Ceo));

        // A month in one currency only.
        Assert.Throws<DomainException>(() => PayCalculator.Draft(October, new DateOnly(2026, 1, 1), null,
            [Contract(3100, new DateOnly(2026, 1, 1)), Contract(90000, new DateOnly(2026, 10, 15), currency: Currency.TRY)], [], []));

        // A month closes on its last day or after.
        Assert.Throws<DomainException>(() => new PayrollMonth(October, new DateOnly(2026, 10, 30), Ceo, At));
        Assert.Equal(October, new PayrollMonth(October, new DateOnly(2026, 10, 31), Ceo, At).Month);
    }
}
