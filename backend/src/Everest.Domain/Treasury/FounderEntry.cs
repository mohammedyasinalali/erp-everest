using Everest.Domain.Common;

namespace Everest.Domain.Treasury;

public enum FounderEntryKind
{
    /// <summary>رأس المال: put into the company, or taken back out of it.</summary>
    Capital,

    /// <summary>قرض: lent to the company, or paid back. A debt, unlike capital.</summary>
    Loan,

    /// <summary>What the company owes the founder for a month's work, when it isn't on the payroll.</summary>
    Salary,

    Commission,

    /// <summary>Profit given to the founder (توزيع).</summary>
    Distribution,

    /// <summary>Money the founder took (سحب), against what is owed to them.</summary>
    Drawing,
}

/// <summary>What an entry moves: capital and loans are kept apart from the founder's running account (R08-03).</summary>
public enum FounderBalance
{
    Capital,
    Loans,
    Current,
}

/// <summary>
/// One line of the founder's account with the company (R08-01, R08-03), seen by the CEO alone. Capital, loans and drawings
/// are cash: each has its movement in the treasury, or an old reference when it's an opening balance. Salary, commission
/// and distributions are credited without cash; drawings take from them.
/// </summary>
public class FounderEntry : Entity
{
    public const int MaxNoteLength = 500;

    public FounderEntryKind Kind { get; private set; }

    /// <summary>To the founder; otherwise from them, or credited to them.</summary>
    public bool Out { get; private set; }

    public decimal Amount { get; private set; }

    public Currency Currency { get; private set; }

    public DateOnly On { get; private set; }

    /// <summary>Its reference in the old records, so an opening balance comes in once (R08-01).</summary>
    public string? LegacyRef { get; private set; }

    /// <summary>The cash behind it. Undone by reversing the movement.</summary>
    public Guid? MovementId { get; private set; }

    public string? Note { get; private set; }

    public Guid RecordedById { get; private set; }

    public DateTimeOffset RecordedAt { get; private set; }

    public DateTimeOffset? CancelledAt { get; private set; }

    public string? CancelReason { get; private set; }

    public decimal Effect => Out ? -Amount : Amount;

    public FounderBalance Balance => Kind switch
    {
        FounderEntryKind.Capital => FounderBalance.Capital,
        FounderEntryKind.Loan => FounderBalance.Loans,
        _ => FounderBalance.Current,
    };

    private FounderEntry()
    {
    }

    public FounderEntry(
        FounderEntryKind kind, bool toFounder, decimal amount, Currency currency, DateOnly on, string? legacyRef, CashMovement? movement,
        string? note, Guid recordedById, DateTimeOffset recordedAt)
    {
        if (!Enum.IsDefined(kind))
        {
            throw new DomainException("Choose what it is.", "kind");
        }

        if (amount <= 0 || decimal.Round(amount, 2) != amount)
        {
            throw new DomainException("The amount must be above zero, with at most two decimals.", "amount");
        }

        LegacyRef = Guard.Optional(legacyRef);
        if (LegacyRef?.Length > Obligation.MaxLegacyRefLength)
        {
            throw new DomainException("The old reference is too long.", "legacyRef");
        }

        if (IsCash(kind) ? (movement is null) == (LegacyRef is null) : movement is not null)
        {
            throw new DomainException(IsCash(kind)
                ? "Say which safe or account it went through, or give its old reference."
                : "It's credited without cash: a drawing records the money taken.", "locationId");
        }

        if (movement is not null && (movement.Amount != amount || movement.Currency != currency
            || movement.Kind != (toFounder ? CashMovementKind.Payment : CashMovementKind.Receipt)))
        {
            throw new DomainException("The movement isn't for this amount.");
        }

        Note = Guard.Optional(note);
        if (Note?.Length > MaxNoteLength)
        {
            throw new DomainException("The note is too long.", "note");
        }

        Kind = kind;
        // Only capital and loans go both ways.
        Out = kind == FounderEntryKind.Drawing || (kind is FounderEntryKind.Capital or FounderEntryKind.Loan && toFounder);
        Amount = amount;
        Currency = currency;
        On = on;
        MovementId = movement?.Id;
        RecordedById = recordedById;
        RecordedAt = recordedAt;
    }

    public static bool IsCash(FounderEntryKind kind) => kind is FounderEntryKind.Capital or FounderEntryKind.Loan or FounderEntryKind.Drawing;

    /// <summary>Withdraws one entered by mistake.</summary>
    public void Cancel(DateTimeOffset at, string? reason)
    {
        if (CancelledAt is not null)
        {
            throw new DomainException("It's already cancelled.");
        }

        if (MovementId is not null)
        {
            throw new DomainException("Reverse its movement in the treasury instead.");
        }

        CancelReason = Guard.Required(reason, "The reason");
        if (CancelReason.Length > MaxNoteLength)
        {
            throw new DomainException("The reason is too long.", "reason");
        }

        CancelledAt = at;
    }
}
