using Everest.Domain.Common;

namespace Everest.Domain.Treasury;

public enum ObligationDirection
{
    /// <summary>Someone owes the company: a debt to collect, or an advance the company paid out.</summary>
    OwedToUs,

    /// <summary>The company owes someone: a debt to pay, or an advance someone paid the company ahead.</summary>
    OwedByUs,
}

public enum ObligationKind
{
    Debt,

    /// <summary>
    /// Money paid or received ahead of what it will be set against (R07-04). It stays open on its own, apart from any
    /// commission, until it's allocated, and allocating it never pays anything a second time.
    /// </summary>
    Advance,
}

/// <summary>Who an obligation is with. Everyone but <see cref="Other"/> points at a record in the system.</summary>
public enum PartyKind
{
    Agent,
    Partner,
    Student,
    Employee,
    Other,
}

public enum ObligationStatus
{
    Open,
    Settled,
    Cancelled,
}

/// <summary>An allocation would take more than what's left open on one side.</summary>
public sealed class AllocationExceedsBalance(decimal available)
    : DomainException($"Only {available:0.##} is left to allocate.")
{
    public decimal Available { get; } = available;
}

/// <summary>
/// What someone owes the company or the company owes them (a ذمة), or an open advance in either direction (R07-03,
/// R07-04). Its balance only goes down through allocations: cash that moved, or an offset against an obligation the
/// other way. The party who owes is recorded here, apart from whoever actually handed over or took the money.
/// </summary>
public class Obligation : Entity
{
    public const int MaxPartyLength = 200;
    public const int MaxLegacyRefLength = 80;

    public ObligationKind Kind { get; private set; }

    public ObligationDirection Direction { get; private set; }

    public PartyKind PartyKind { get; private set; }

    /// <summary>The agent, partner, student or employee (user); null for <see cref="PartyKind.Other"/>.</summary>
    public Guid? PartyId { get; private set; }

    /// <summary>The party's name when it was opened, so the record reads the same later.</summary>
    public string PartyName { get; private set; } = null!;

    public decimal Amount { get; private set; }

    public Currency Currency { get; private set; }

    /// <summary>How much of <see cref="Amount"/> allocations have settled.</summary>
    public decimal Settled { get; private set; }

    public DateOnly OpenedOn { get; private set; }

    public DateOnly? DueOn { get; private set; }

    public string Reason { get; private set; } = null!;

    /// <summary>Its reference in the old records, so an opening balance comes in once (R08-01).</summary>
    public string? LegacyRef { get; private set; }

    /// <summary>The posted payment or receipt it came from: an advance paid out, or money taken in ahead.</summary>
    public Guid? OriginMovementId { get; private set; }

    public Guid CreatedById { get; private set; }

    public DateTimeOffset? CancelledAt { get; private set; }

    public Guid? CancelledById { get; private set; }

    public string? CancelReason { get; private set; }

    /// <summary>The cost centre a debt the company owes is booked to (R08-02): spent as it's settled, committed until then.</summary>
    public Guid? CostCentreId { get; private set; }

    public SpendingClass? SpendingClass { get; private set; }

    /// <summary>A service for one student: booked to that registration alone (R08-02).</summary>
    public Guid? EnrollmentId { get; private set; }

    public decimal Balance => Amount - Settled;

    public ObligationStatus Status =>
        CancelledAt is not null ? ObligationStatus.Cancelled
        : Balance == 0 ? ObligationStatus.Settled
        : ObligationStatus.Open;

    private Obligation()
    {
    }

    public Obligation(
        ObligationKind kind,
        ObligationDirection direction,
        PartyKind partyKind,
        Guid? partyId,
        string? partyName,
        decimal amount,
        Currency currency,
        DateOnly openedOn,
        DateOnly? dueOn,
        string? reason,
        Guid createdById,
        string? legacyRef = null,
        CashMovement? origin = null,
        decimal originUsed = 0)
    {
        if ((partyKind == PartyKind.Other) != (partyId is null))
        {
            throw new DomainException(partyKind == PartyKind.Other
                ? "Someone outside the system is named, not linked."
                : "Choose who it is with.", partyKind == PartyKind.Other ? "partyName" : "partyId");
        }

        PartyName = Guard.Required(partyName, "Who it is with");
        if (PartyName.Length > MaxPartyLength)
        {
            throw new DomainException("The name is too long.", "partyName");
        }

        if (amount <= 0 || decimal.Round(amount, 2) != amount)
        {
            throw new DomainException("The amount must be above zero, with at most two decimals.", "amount");
        }

        if (dueOn is { } due && due < openedOn)
        {
            throw new DomainException("It can't fall due before it opens.", "dueOn");
        }

        Reason = Guard.Required(reason, "The reason");
        if (Reason.Length > CashMovement.MaxNoteLength)
        {
            throw new DomainException("The reason is too long.");
        }

        LegacyRef = Guard.Optional(legacyRef);
        if (LegacyRef?.Length > MaxLegacyRefLength)
        {
            throw new DomainException("The old reference is too long.", "legacyRef");
        }

        if (origin is not null)
        {
            Allocation.CheckCash(origin, originUsed, direction, currency, amount, opens: true);
            OriginMovementId = origin.Id;
        }

        Kind = kind;
        Direction = direction;
        PartyKind = partyKind;
        PartyId = partyId;
        Amount = amount;
        Currency = currency;
        OpenedOn = openedOn;
        DueOn = dueOn;
        CreatedById = createdById;
    }

    /// <summary>Books a debt the company owes as spending (R08-02).</summary>
    public void BookTo(Guid? costCentreId, SpendingClass? spendingClass, Guid? enrollmentId)
    {
        if (costCentreId is not null && (Direction != ObligationDirection.OwedByUs || Kind != ObligationKind.Debt))
        {
            throw new DomainException("Only a debt the company owes is booked as spending.", "costCentreId");
        }

        (CostCentreId, SpendingClass, EnrollmentId) = SpendingBooking.Check(costCentreId, spendingClass, enrollmentId);
    }

    /// <summary>The same agent, partner, student or employee, or the same outside name.</summary>
    public bool SamePartyAs(Obligation other) =>
        PartyKind == other.PartyKind
        && (PartyId is not null
            ? PartyId == other.PartyId
            : string.Equals(PartyName, other.PartyName, StringComparison.OrdinalIgnoreCase));

    /// <summary>Days past its due date while something is still open; null when it isn't late.</summary>
    public int? DaysOverdue(DateOnly today) =>
        Status == ObligationStatus.Open && DueOn is { } due && due < today ? today.DayNumber - due.DayNumber : null;

    internal void Settle(decimal amount)
    {
        if (CancelledAt is not null)
        {
            throw new DomainException("It was cancelled.");
        }

        if (amount > Balance)
        {
            throw new AllocationExceedsBalance(Balance);
        }

        Settled += amount;
    }

    internal void Unsettle(decimal amount)
    {
        if (amount > Settled)
        {
            throw new DomainException("More is being given back than was settled.");
        }

        Settled -= amount;
    }

    /// <summary>Withdraws one entered by mistake. Once anything was allocated to it, the allocations are reversed first.</summary>
    public void Cancel(Guid byId, DateTimeOffset at, string? reason)
    {
        if (CancelledAt is not null)
        {
            throw new DomainException("It's already cancelled.");
        }

        if (Settled != 0)
        {
            throw new DomainException("Reverse its allocations first.");
        }

        CancelReason = Guard.Required(reason, "The reason");
        if (CancelReason.Length > CashMovement.MaxNoteLength)
        {
            throw new DomainException("The reason is too long.");
        }

        CancelledAt = at;
        CancelledById = byId;
    }
}
