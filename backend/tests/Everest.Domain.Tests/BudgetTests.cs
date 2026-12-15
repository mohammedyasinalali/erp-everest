using Everest.Domain.Common;
using Everest.Domain.Employees;
using Everest.Domain.Treasury;

namespace Everest.Domain.Tests;

/// <summary>Department budgets and cost centres (owner spec R08-02).</summary>
public class BudgetTests
{
    private static readonly DateOnly Month = new(2026, 11, 1);
    private static readonly DateTimeOffset At = new(2026, 11, 16, 9, 0, 0, TimeSpan.Zero);
    private static readonly Guid User = Guid.NewGuid();

    [Theory]
    [InlineData(100, 3)]
    [InlineData(1000, 7)]
    [InlineData(0.05, 3)]
    [InlineData(-10, 3)]
    [InlineData(2500.01, 1)]
    public void A_split_adds_back_to_the_amount_to_the_cent(decimal amount, int parts)
    {
        var shares = Budgets.Split(amount, parts);
        Assert.Equal(parts, shares.Length);
        Assert.Equal(amount, shares.Sum());
        Assert.All(shares, s => Assert.Equal(decimal.Round(s, 2), s));
        // The shares differ by a cent at most.
        Assert.True(shares.Max() - shares.Min() <= 0.01m);
    }

    [Fact]
    public void Nothing_is_spread_over_no_registrations() => Assert.Throws<DomainException>(() => Budgets.Split(100, 0));

    [Fact]
    public void The_use_of_a_budget_counts_spent_and_committed_and_approved_overruns()
    {
        var use = new BudgetUse(Budget: 1000, Overruns: 200, Spent: 700, Committed: 400);
        Assert.Equal((1200m, 1100m, 100m), (use.Limit!.Value, use.Used, use.Remaining!.Value));
        // Consumption is against the budget itself: 1100 of 1000.
        Assert.Equal(110m, use.Consumption);
        Assert.False(use.Over);
        Assert.Equal(0m, use.OverBy(100));
        Assert.Equal(50m, use.OverBy(150));

        // No budget: nothing to pass, and nothing to measure against.
        var none = new BudgetUse(null, 0, 500, 0);
        Assert.Equal((null, null, false, 0m), (none.Limit, none.Consumption, none.Over, none.OverBy(1_000_000)));

        // A budget of zero: any spending passes it.
        Assert.Equal(10m, new BudgetUse(0, 0, 0, 0).OverBy(10));
    }

    [Fact]
    public void A_proposed_budget_waits_for_the_ceo_and_the_ceo_s_own_is_in_force_at_once()
    {
        var proposed = new Budget(Guid.NewGuid(), Month, Currency.USD, 5000, "Fair season", User, At, approved: false);
        Assert.Equal(BudgetStatus.Proposed, proposed.Status);
        Assert.Throws<DomainException>(() => proposed.Reject(User, At, " "));
        proposed.Reject(User, At, "Too much");
        Assert.Throws<DomainException>(() => proposed.Approve(User, At));

        var ceo = new Budget(Guid.NewGuid(), Month, Currency.USD, 0, null, User, At, approved: true);
        Assert.Equal((BudgetStatus.Approved, User), (ceo.Status, ceo.DecidedById));

        Assert.Throws<DomainException>(() => new Budget(Guid.NewGuid(), new DateOnly(2026, 11, 2), Currency.USD, 1, null, User, At, false));
        Assert.Throws<DomainException>(() => new Budget(Guid.NewGuid(), Month, Currency.USD, -1, null, User, At, false));
        Assert.Throws<DomainException>(() => new Budget(Guid.NewGuid(), Month, Currency.USD, 1.001m, null, User, At, false));
    }

    [Fact]
    public void An_overrun_needs_a_reason_and_is_decided_once()
    {
        Assert.Throws<DomainException>(() => new BudgetOverrun(Guid.NewGuid(), Month, Currency.USD, 100, "", User, At));
        Assert.Throws<DomainException>(() => new BudgetOverrun(Guid.NewGuid(), Month, Currency.USD, 0, "Fair", User, At));
        var overrun = new BudgetOverrun(Guid.NewGuid(), Month, Currency.USD, 100, "Extra fair", User, At);
        overrun.Approve(User, At, null);
        Assert.Equal(OverrunStatus.Approved, overrun.Status);
        Assert.Throws<DomainException>(() => overrun.Reject(User, At, "No"));
    }

    [Fact]
    public void Only_a_payment_or_a_debt_the_company_owes_is_booked_as_spending_and_always_with_its_class()
    {
        var centre = Guid.NewGuid();
        var payment = new CashMovement(CashMovementKind.Payment, Guid.NewGuid(), null, 100, Currency.USD, null, null, null, Month, At, User,
            "Landlord", null, "Rent", Guid.NewGuid(), null);
        Assert.Throws<DomainException>(() => payment.BookTo(centre, null, null));
        Assert.Throws<DomainException>(() => payment.BookTo(null, SpendingClass.Fixed, null));
        Assert.Throws<DomainException>(() => payment.BookTo(null, null, Guid.NewGuid()));
        payment.BookTo(centre, SpendingClass.Fixed, null);
        Assert.Equal((centre, SpendingClass.Fixed), (payment.CostCentreId, payment.SpendingClass));

        var receipt = new CashMovement(CashMovementKind.Receipt, null, Guid.NewGuid(), 100, Currency.USD, null, null, null, Month, At, User,
            "Student", null, null, Guid.NewGuid(), null);
        Assert.Throws<DomainException>(() => receipt.BookTo(centre, SpendingClass.Variable, null));

        Obligation Owe(ObligationDirection direction, ObligationKind kind) =>
            new(kind, direction, PartyKind.Other, null, "Printer", 100, Currency.USD, Month, null, "Brochures", User);
        Owe(ObligationDirection.OwedByUs, ObligationKind.Debt).BookTo(centre, SpendingClass.Seasonal, Guid.NewGuid());
        Assert.Throws<DomainException>(() => Owe(ObligationDirection.OwedToUs, ObligationKind.Debt).BookTo(centre, SpendingClass.Variable, null));
        Assert.Throws<DomainException>(() => Owe(ObligationDirection.OwedByUs, ObligationKind.Advance).BookTo(centre, SpendingClass.Variable, null));
    }

    [Fact]
    public void A_cost_centre_has_a_code_a_name_and_a_rule()
    {
        var centre = new CostCentre(" mkt2 ", "Fairs", Department.Marketing, AllocationBase.NotAllocated);
        Assert.Equal(("MKT2", false), (centre.Code, centre.IsGeneral));
        Assert.True(new CostCentre("GEN2", "Office", null, AllocationBase.AllRegistrations).IsGeneral);
        Assert.Throws<DomainException>(() => centre.Update("", AllocationBase.AllRegistrations, true));
        Assert.Throws<DomainException>(() => centre.Update("Fairs", (AllocationBase)42, true));
        Assert.Throws<DomainException>(() => new CostCentre(new string('X', 21), "Too long", null, AllocationBase.NotAllocated));
    }
}
