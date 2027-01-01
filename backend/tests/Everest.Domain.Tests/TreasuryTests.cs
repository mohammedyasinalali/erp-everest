using Everest.Domain.Common;
using Everest.Domain.Treasury;

namespace Everest.Domain.Tests;

/// <summary>Treasury rules that don't need the database (owner spec R07, R08-03).</summary>
public class TreasuryTests
{
    private static readonly DateOnly Day = new(2026, 11, 16);
    private static readonly DateTimeOffset At = new(2026, 11, 16, 9, 0, 0, TimeSpan.Zero);
    private static readonly Guid User = Guid.NewGuid();

    private static CashMovement Move(
        CashMovementKind kind, Guid? from, Guid? to, decimal amount, Currency currency = Currency.USD, decimal? toAmount = null,
        Currency? toCurrency = null, decimal? rate = null, string? exception = "no receipt yet", Guid? evidence = null) =>
        new(kind, from, to, amount, currency, toAmount, toCurrency, rate, Day, At, User, "Someone", null, null, evidence, exception);

    [Fact]
    public void Liquidity_is_months_of_approved_spending_and_warns_under_two()
    {
        var cover = new LiquidityCover(40000, 25000);
        Assert.Equal(1.6m, cover.Months);
        Assert.True(cover.Warning);

        Assert.False(new LiquidityCover(50000, 25000).Warning);
        // It never looks better than it is: 1.99 months shows 1.9.
        Assert.Equal(1.9m, new LiquidityCover(49750, 25000).Months);
        // No approved spending, or zero: not a division by zero, just not known.
        Assert.Null(new LiquidityCover(40000, null).Months);
        Assert.Null(new LiquidityCover(40000, 0).Months);
        Assert.False(new LiquidityCover(40000, 0).Warning);
    }

    [Fact]
    public void A_movement_needs_proof_or_a_reason_and_keeps_its_dollar_value()
    {
        Assert.Throws<DomainException>(() => Move(CashMovementKind.Payment, Guid.NewGuid(), null, 100, exception: null));
        var flagged = Move(CashMovementKind.Payment, Guid.NewGuid(), null, 100);
        Assert.True(flagged.NeedsEvidence);
        flagged.AttachEvidence(Guid.NewGuid());
        Assert.False(flagged.NeedsEvidence);
        Assert.Equal("no receipt yet", flagged.ExceptionReason);

        // The dollar equivalent = lira ÷ the operation's lira per dollar: 100000 ÷ 42 = 2380.95.
        var lira = Move(CashMovementKind.Receipt, null, Guid.NewGuid(), 100000, Currency.TRY, rate: 42);
        Assert.Equal(2380.95m, lira.UsdEquivalent);
        Assert.Throws<DomainException>(() => Move(CashMovementKind.Receipt, null, Guid.NewGuid(), 100000, Currency.TRY));

        // Changing dollars into lira sets its own rate.
        var exchange = Move(CashMovementKind.Exchange, Guid.NewGuid(), Guid.NewGuid(), 42000, Currency.TRY, 1000, Currency.USD);
        Assert.Equal(42m, exchange.UsdRate);
        Assert.Equal(CashMovementStatus.InTransit, exchange.Status);
    }

    [Fact]
    public void A_payment_names_who_it_is_to_and_who_took_it_when_that_is_someone_else()
    {
        static CashMovement Out(string? to, string? takenBy = null) => new(
            CashMovementKind.Payment, Guid.NewGuid(), null, 100, Currency.USD, null, null, null, Day, At, User, to, takenBy, null, null, "no receipt yet");

        // R07-01: money that goes out names who it is to.
        Assert.Equal("counterparty", Assert.Throws<DomainException>(() => Out(null)).Field);
        Assert.Equal("counterparty", Assert.Throws<DomainException>(() => Out("   ")).Field);
        Assert.Equal("Agent North", Out(" Agent North ").Counterparty);
        // Money that comes in may say who it is from; a move between two of the company's own places names nobody.
        Assert.Null(new CashMovement(
            CashMovementKind.Receipt, null, Guid.NewGuid(), 100, Currency.USD, null, null, null, Day, At, User, null, null, null, null, "no receipt yet").Counterparty);

        // R07-03: who took it in hand is kept when that is someone else.
        Assert.Equal("His brother", Out("Agent North", "  His brother ").ActualRecipient);
        Assert.Null(Out("Agent North").ActualRecipient);
        Assert.Null(Out("Agent North", "agent north").ActualRecipient);
    }

    [Fact]
    public void Each_kind_has_its_own_ends()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        Assert.Throws<DomainException>(() => Move(CashMovementKind.Payment, null, a, 10));
        Assert.Throws<DomainException>(() => Move(CashMovementKind.Receipt, a, null, 10));
        Assert.Throws<DomainException>(() => Move(CashMovementKind.Transfer, a, a, 10, toCurrency: Currency.USD));
        Assert.Throws<DomainException>(() => Move(CashMovementKind.Transfer, a, b, 10, toCurrency: Currency.TRY));
        Assert.Throws<DomainException>(() => Move(CashMovementKind.Exchange, a, b, 10, toAmount: 10, toCurrency: Currency.USD));
        Assert.Throws<DomainException>(() => Move(CashMovementKind.Payment, a, null, 10.005m));
        Assert.Equal(CashMovementStatus.InTransit, Move(CashMovementKind.Transfer, a, b, 10, toCurrency: Currency.USD).Status);
        Assert.Equal(CashMovementStatus.AwaitingApproval, Move(CashMovementKind.PersonalFunding, null, a, 10).Status);
        Assert.Equal(CashMovementStatus.Posted, Move(CashMovementKind.Receipt, null, a, 10).Status);
    }

    [Fact]
    public void A_reversal_runs_the_other_way_once_and_can_not_itself_be_reversed()
    {
        var safe = Guid.NewGuid();
        var bank = Guid.NewGuid();
        var exchange = Move(CashMovementKind.Exchange, safe, bank, 1000, Currency.USD, 42000, Currency.TRY);
        Assert.Throws<DomainException>(() => exchange.Reverse(User, At, Day, "wrong rate"));
        exchange.Confirm(User, At);

        var back = exchange.Reverse(User, At, Day, "wrong rate");
        Assert.Equal((bank, safe), (back.FromId!.Value, back.ToId!.Value));
        Assert.Equal((42000m, Currency.TRY, 1000m, (Currency?)Currency.USD), (back.Amount, back.Currency, back.ToAmount, back.ToCurrency));
        Assert.Equal(1000m, back.UsdEquivalent);
        Assert.Equal(CashMovementStatus.Posted, back.Status);
        Assert.Equal(exchange.Id, back.ReversalOfId);
        Assert.False(back.NeedsEvidence);
        Assert.Throws<DomainException>(() => exchange.Reverse(User, At, Day, "again"));
        Assert.Throws<DomainException>(() => back.Reverse(User, At, Day, "undo"));
        Assert.Throws<DomainException>(() => Move(CashMovementKind.Receipt, null, safe, 5).Reverse(User, At, Day, " "));

        var receipt = Move(CashMovementKind.Receipt, null, safe, 5);
        var undone = receipt.Reverse(User, At, Day, "entered twice");
        Assert.Equal((safe, (Guid?)null, (Currency?)null), (undone.FromId!.Value, undone.ToId, undone.ToCurrency));
    }

    [Fact]
    public void A_count_keeps_the_difference_open_without_touching_anything()
    {
        var count = new CashCount(Guid.NewGuid(), Day, At, User, expected: 10000, counted: 9950);
        Assert.Equal((-50m, CashCountStatus.Open), (count.Difference, count.Status));
        Assert.Throws<DomainException>(() => count.Resolve(User, At, " "));
        count.Resolve(User, At, "Found the 50 in the drawer");
        Assert.Equal(CashCountStatus.Resolved, count.Status);
        Assert.Throws<DomainException>(() => count.Resolve(User, At, "again"));

        Assert.Equal(CashCountStatus.Matched, new CashCount(Guid.NewGuid(), Day, At, User, 10000, 10000).Status);
    }

    [Fact]
    public void Refusing_needs_a_reason_and_only_works_while_pending()
    {
        var transfer = Move(CashMovementKind.Transfer, Guid.NewGuid(), Guid.NewGuid(), 10, toCurrency: Currency.USD);
        Assert.Throws<DomainException>(() => transfer.Decline(User, At, ""));
        transfer.Decline(User, At, "Not received");
        Assert.Equal(CashMovementStatus.Cancelled, transfer.Status);
        Assert.Throws<DomainException>(() => transfer.Confirm(User, At));
        Assert.Throws<DomainException>(() => new SpendingPolicy(1, new() { [Currency.USD] = 0 }, User, At));
    }
}
