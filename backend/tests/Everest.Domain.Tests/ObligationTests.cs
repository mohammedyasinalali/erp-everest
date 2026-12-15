using Everest.Domain.Common;
using Everest.Domain.Treasury;

namespace Everest.Domain.Tests;

/// <summary>Obligations, advances and allocations (owner spec R07-03, R07-04).</summary>
public class ObligationTests
{
    private static readonly DateOnly Day = new(2026, 11, 16);
    private static readonly DateTimeOffset At = new(2026, 11, 16, 9, 0, 0, TimeSpan.Zero);
    private static readonly Guid User = Guid.NewGuid();
    private static readonly Guid AgentA = Guid.NewGuid();
    private static readonly Guid PartnerB = Guid.NewGuid();

    private static Obligation Owe(
        ObligationDirection direction, decimal amount, ObligationKind kind = ObligationKind.Debt, PartyKind party = PartyKind.Agent,
        Guid? partyId = null, string name = "Agent A", Currency currency = Currency.USD, CashMovement? origin = null, decimal used = 0) =>
        new(kind, direction, party, party == PartyKind.Other ? null : partyId ?? AgentA, name, amount, currency, Day, null, "made up",
            User, origin: origin, originUsed: used);

    private static CashMovement Cash(CashMovementKind kind, decimal amount, Currency currency = Currency.USD) =>
        new(kind, kind == CashMovementKind.Payment ? Guid.NewGuid() : null, kind == CashMovementKind.Receipt ? Guid.NewGuid() : null,
            amount, currency, null, null, currency == Currency.USD ? null : 0.9m, Day, At, User, "Someone", null, null, Guid.NewGuid(), null);

    [Fact]
    public void An_advance_is_allocated_only_up_to_what_is_left()
    {
        // R07-04: an advance of 20000 with 1500, 2000 and 1000 allocated leaves 15500; more than that is refused.
        var advance = Owe(ObligationDirection.OwedToUs, 20000, ObligationKind.Advance);
        foreach (var part in new[] { 1500m, 2000m, 1000m })
        {
            Allocation.Between(advance, Owe(ObligationDirection.OwedByUs, part), part, Day, User, At, null, null);
        }

        Assert.Equal(15500m, advance.Balance);
        var big = Owe(ObligationDirection.OwedByUs, 20000);
        var refused = Assert.Throws<AllocationExceedsBalance>(() => Allocation.Between(advance, big, 16000, Day, User, At, null, null));
        Assert.Equal(15500m, refused.Available);
        // Refused means untouched on both sides.
        Assert.Equal(15500m, advance.Balance);
        Assert.Equal(20000m, big.Balance);

        // Setting the advance against what the company owes the same agent is an offset: no paperwork, no cash.
        var offset = Allocation.Between(advance, big, 15500, Day, User, At, null, null);
        Assert.Equal(AllocationKind.Offset, offset.Kind);
        Assert.Null(offset.MovementId);
        Assert.Equal(ObligationStatus.Settled, advance.Status);
        Assert.Equal(4500m, big.Balance);
    }

    [Fact]
    public void A_settlement_between_two_parties_needs_the_authorization_and_reduces_both()
    {
        // R07-03: a two-party settlement of 15000 brings both obligations down by 15000, with an authorization.
        var partnerOwesUs = Owe(ObligationDirection.OwedToUs, 15000, party: PartyKind.Partner, partyId: PartnerB, name: "Partner B");
        var weOweAgent = Owe(ObligationDirection.OwedByUs, 15000);
        Assert.Throws<AuthorizationRequired>(() => Allocation.Between(partnerOwesUs, weOweAgent, 15000, Day, User, At, null, null));
        Assert.Equal(15000m, partnerOwesUs.Balance);

        var settlement = Allocation.Between(partnerOwesUs, weOweAgent, 15000, Day, User, At, "B pays A directly", Guid.NewGuid());
        Assert.Equal(AllocationKind.Settlement, settlement.Kind);
        Assert.Equal(0m, partnerOwesUs.Balance);
        Assert.Equal(0m, weOweAgent.Balance);

        // Reversing gives both back.
        Assert.Throws<DomainException>(() => settlement.Reverse(weOweAgent, partnerOwesUs, User, At, null));
        settlement.Reverse(weOweAgent, partnerOwesUs, User, At, "wrong partner");
        Assert.Equal(15000m, partnerOwesUs.Balance);
        Assert.Equal(15000m, weOweAgent.Balance);
        Assert.Throws<DomainException>(() => settlement.Reverse(weOweAgent, partnerOwesUs, User, At, "again"));
    }

    [Fact]
    public void Only_obligations_owed_opposite_ways_in_one_currency_offset()
    {
        var a = Owe(ObligationDirection.OwedToUs, 100);
        Assert.Throws<DomainException>(() => Allocation.Between(a, Owe(ObligationDirection.OwedToUs, 100), 50, Day, User, At, null, null));
        Assert.Throws<DomainException>(() => Allocation.Between(a, a, 50, Day, User, At, null, null));
        Assert.Throws<DomainException>(() =>
            Allocation.Between(a, Owe(ObligationDirection.OwedByUs, 100, currency: Currency.EUR), 50, Day, User, At, null, null));

        // Someone outside the system is matched by name.
        var outside = Owe(ObligationDirection.OwedToUs, 100, party: PartyKind.Other, name: "Ahmad Trading");
        var same = Owe(ObligationDirection.OwedByUs, 100, party: PartyKind.Other, name: "ahmad trading");
        Assert.Equal(AllocationKind.Offset, Allocation.Between(outside, same, 40, Day, User, At, null, null).Kind);
        // An agent, partner, student or employee is linked, not just named.
        Assert.Throws<DomainException>(() => new Obligation(ObligationKind.Debt, ObligationDirection.OwedToUs, PartyKind.Agent, null,
            "x", 100, Currency.USD, Day, null, "r", User));
    }

    [Fact]
    public void One_receipt_carries_many_allocations_and_never_more_than_it_brought_in()
    {
        var receipt = Cash(CashMovementKind.Receipt, 1000);
        var first = Owe(ObligationDirection.OwedToUs, 600);
        var second = Owe(ObligationDirection.OwedToUs, 700, party: PartyKind.Student, partyId: Guid.NewGuid(), name: "Student S");
        Allocation.FromCash(receipt, 0, first, 600, Day, User, At, null);
        Assert.Equal(ObligationStatus.Settled, first.Status);
        // 400 of the receipt is left.
        Assert.Equal(400m, Assert.Throws<AllocationExceedsBalance>(() => Allocation.FromCash(receipt, 600, second, 500, Day, User, At, null)).Available);
        var part = Allocation.FromCash(receipt, 600, second, 400, Day, User, At, null);
        Assert.Equal(AllocationKind.Cash, part.Kind);
        Assert.Equal(300m, second.Balance);

        // Money in settles what's owed to the company, not what it owes; and only posted money counts.
        Assert.Throws<DomainException>(() => Allocation.FromCash(receipt, 0, Owe(ObligationDirection.OwedByUs, 10), 10, Day, User, At, null));
        Assert.Throws<DomainException>(() =>
            Allocation.FromCash(Cash(CashMovementKind.Payment, 10, Currency.EUR), 0, Owe(ObligationDirection.OwedByUs, 10), 10, Day, User, At, null));
    }

    [Fact]
    public void An_advance_paid_out_opens_from_its_payment_without_paying_twice()
    {
        var payment = Cash(CashMovementKind.Payment, 20000);
        var advance = Owe(ObligationDirection.OwedToUs, 20000, ObligationKind.Advance, origin: payment);
        Assert.Equal(payment.Id, advance.OriginMovementId);
        // The payment is fully used by the advance it opened.
        Assert.Throws<AllocationExceedsBalance>(() => Owe(ObligationDirection.OwedToUs, 1, origin: payment, used: 20000));
        // A payment can't open something owed by the company.
        Assert.Throws<DomainException>(() => Owe(ObligationDirection.OwedByUs, 100, origin: payment));
    }

    [Fact]
    public void An_obligation_is_cancelled_only_while_nothing_settled_it()
    {
        var debt = Owe(ObligationDirection.OwedToUs, 500);
        var other = Owe(ObligationDirection.OwedByUs, 500);
        var offset = Allocation.Between(debt, other, 100, Day, User, At, null, null);
        Assert.Throws<DomainException>(() => debt.Cancel(User, At, "typo"));
        offset.Reverse(other, debt, User, At, "typo");
        Assert.Throws<DomainException>(() => debt.Cancel(User, At, " "));
        debt.Cancel(User, At, "typo");
        Assert.Equal(ObligationStatus.Cancelled, debt.Status);
        Assert.Throws<DomainException>(() => Allocation.Between(debt, other, 1, Day, User, At, null, null));

        var due = new Obligation(ObligationKind.Debt, ObligationDirection.OwedToUs, PartyKind.Other, null, "Someone", 50, Currency.USD,
            Day, Day.AddDays(10), "loan", User);
        Assert.Null(due.DaysOverdue(Day.AddDays(10)));
        Assert.Equal(5, due.DaysOverdue(Day.AddDays(15)));
    }
}
