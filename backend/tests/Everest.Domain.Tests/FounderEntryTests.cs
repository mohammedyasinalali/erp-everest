using Everest.Domain.Common;
using Everest.Domain.Treasury;

namespace Everest.Domain.Tests;

public class FounderEntryTests
{
    private static readonly Guid Ceo = Guid.NewGuid();
    private static readonly DateOnly Day = new(2026, 12, 1);
    private static readonly DateTimeOffset At = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

    private static FounderEntry Entry(FounderEntryKind kind, bool toFounder, string? legacy = null, CashMovement? movement = null) =>
        new(kind, toFounder, 500, Currency.USD, Day, legacy, movement, null, Ceo, At);

    private static CashMovement Cash(CashMovementKind kind) =>
        new(kind, kind == CashMovementKind.Payment ? Guid.NewGuid() : null, kind == CashMovementKind.Payment ? null : Guid.NewGuid(), 500,
            Currency.USD, null, null, null, Day, At, Ceo, "Founder", null, null, null, "no paper");

    [Fact]
    public void Cash_has_its_movement_or_an_old_reference_and_a_credit_has_neither()
    {
        Assert.Throws<DomainException>(() => Entry(FounderEntryKind.Loan, false));
        Assert.Throws<DomainException>(() => Entry(FounderEntryKind.Loan, false, "OLD-1", Cash(CashMovementKind.Receipt)));
        // Money in is a receipt, money out a payment.
        Assert.Throws<DomainException>(() => Entry(FounderEntryKind.Loan, false, null, Cash(CashMovementKind.Payment)));
        Assert.Throws<DomainException>(() => Entry(FounderEntryKind.Salary, false, null, Cash(CashMovementKind.Receipt)));

        Assert.Equal((500m, FounderBalance.Loans), (Entry(FounderEntryKind.Loan, false, "OLD-1").Effect, Entry(FounderEntryKind.Loan, false, "OLD-1").Balance));
        Assert.Equal(-500, Entry(FounderEntryKind.Capital, true, null, Cash(CashMovementKind.Payment)).Effect);
        // A drawing is always out, a credit always in.
        Assert.Equal((-500m, FounderBalance.Current), (Entry(FounderEntryKind.Drawing, false, "OLD-2").Effect, Entry(FounderEntryKind.Drawing, false, "OLD-2").Balance));
        Assert.Equal((500m, FounderBalance.Current), (Entry(FounderEntryKind.Distribution, true).Effect, Entry(FounderEntryKind.Distribution, true).Balance));
    }

    [Fact]
    public void Only_an_entry_without_cash_is_cancelled()
    {
        var cash = Entry(FounderEntryKind.Loan, false, null, Cash(CashMovementKind.Receipt));
        Assert.Throws<DomainException>(() => cash.Cancel(At, "mistake"));
        var salary = Entry(FounderEntryKind.Salary, false);
        Assert.Throws<DomainException>(() => salary.Cancel(At, " "));
        salary.Cancel(At, "Twice");
        Assert.Throws<DomainException>(() => salary.Cancel(At, "again"));
    }
}
