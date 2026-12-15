using Everest.Domain.Common;

namespace Everest.Domain.Treasury;

/// <summary>
/// The books are closed up to and including <see cref="Through"/>: nothing can be entered on or before it (R07-01).
/// Each close or reopening is a new row, so the history stays.
/// </summary>
public class TreasuryClose : Entity
{
    public DateOnly Through { get; private set; }

    public Guid ById { get; private set; }

    public DateTimeOffset At { get; private set; }

    public string? Note { get; private set; }

    private TreasuryClose()
    {
    }

    public TreasuryClose(DateOnly through, Guid byId, DateTimeOffset at, string? note)
    {
        Through = through;
        ById = byId;
        At = at;
        Note = Guard.Optional(note);
        if (Note is { Length: > CashMovement.MaxNoteLength })
        {
            throw new DomainException("The note is too long.");
        }
    }
}

/// <summary>
/// The approved monthly spending per currency, as the CEO set it: what liquidity is measured against (R08-03).
/// Every change is a new version. Until budgets exist (R08-02) this is entered by hand.
/// </summary>
public class SpendingPolicy : Entity
{
    public int Version { get; private set; }

    public Dictionary<Currency, decimal> Monthly { get; private set; } = [];

    public Guid SetById { get; private set; }

    public DateTimeOffset SetAt { get; private set; }

    private SpendingPolicy()
    {
    }

    public SpendingPolicy(int version, Dictionary<Currency, decimal> monthly, Guid setById, DateTimeOffset setAt)
    {
        if (monthly.Values.Any(v => v <= 0 || decimal.Round(v, 2) != v))
        {
            throw new DomainException("Each monthly amount must be above zero, with at most two decimals.");
        }

        Version = version;
        Monthly = new Dictionary<Currency, decimal>(monthly);
        SetById = setById;
        SetAt = setAt;
    }
}

/// <summary>
/// How long the available money lasts at the approved monthly spending (R08-03): 40000 ÷ 25000 = 1.6 months.
/// No spending set (or zero) means it can't be said, never a division by zero. Under two months warns.
/// </summary>
public readonly record struct LiquidityCover(decimal Available, decimal? MonthlySpending)
{
    public const decimal WarnBelowMonths = 2;

    /// <summary>Rounded down to a tenth, so it never looks better than it is.</summary>
    public decimal? Months => MonthlySpending is > 0 ? decimal.Floor(Available / MonthlySpending.Value * 10) / 10 : null;

    public bool Warning => MonthlySpending is > 0 && Available < WarnBelowMonths * MonthlySpending.Value;
}
