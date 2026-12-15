using Everest.Domain.Common;

namespace Everest.Domain.Treasury;

public enum AllocationKind
{
    /// <summary>Part of a posted receipt or payment settles an obligation: the cash already moved once.</summary>
    Cash,

    /// <summary>Two obligations of the same party set against each other, such as an advance against what's owed to them.</summary>
    Offset,

    /// <summary>
    /// Two obligations of two different parties set against each other with a signed authorization, such as a partner
    /// paying an agent directly what it owes the company (R07-03). No cash moves through the treasury.
    /// </summary>
    Settlement,
}

/// <summary>
/// Settles part of an obligation (R07-03, R07-04). One movement can carry many allocations, and an advance can be
/// allocated many times, but never past what's left on either side. Undone by reversal, never deleted.
/// </summary>
public class Allocation : Entity
{
    public AllocationKind Kind { get; private set; }

    /// <summary>The receipt or payment, for <see cref="AllocationKind.Cash"/>.</summary>
    public Guid? MovementId { get; private set; }

    /// <summary>The obligation the other way, for an offset or a settlement.</summary>
    public Guid? SourceId { get; private set; }

    public Guid TargetId { get; private set; }

    public decimal Amount { get; private set; }

    public Currency Currency { get; private set; }

    public DateOnly On { get; private set; }

    public Guid ById { get; private set; }

    public DateTimeOffset At { get; private set; }

    public string? Note { get; private set; }

    /// <summary>The third party's signed authorization, which a settlement between two parties needs.</summary>
    public Guid? AuthorizationFileId { get; private set; }

    public DateTimeOffset? ReversedAt { get; private set; }

    public Guid? ReversedById { get; private set; }

    public string? ReverseReason { get; private set; }

    private Allocation()
    {
    }

    private Allocation(AllocationKind kind, Guid? movementId, Guid? sourceId, Obligation target, decimal amount, DateOnly on, Guid byId,
        DateTimeOffset at, string? note, Guid? authorizationFileId)
    {
        if (amount <= 0 || decimal.Round(amount, 2) != amount)
        {
            throw new DomainException("The amount must be above zero, with at most two decimals.");
        }

        if (on < target.OpenedOn)
        {
            throw new DomainException("It can't be allocated before it opened.");
        }

        Note = Guard.Optional(note);
        if (Note?.Length > CashMovement.MaxNoteLength)
        {
            throw new DomainException("The note is too long.");
        }

        Kind = kind;
        MovementId = movementId;
        SourceId = sourceId;
        TargetId = target.Id;
        Amount = amount;
        Currency = target.Currency;
        On = on;
        ById = byId;
        At = at;
        AuthorizationFileId = authorizationFileId;
    }

    /// <summary>
    /// Whether a posted movement can settle an obligation in that direction: money in settles what's owed to the
    /// company, money out what it owes, in the same currency, and no more than the movement has left. Opening one is
    /// the other way round: money paid out ahead is owed back to the company, money taken in ahead is owed by it.
    /// </summary>
    public static void CheckCash(CashMovement movement, decimal used, ObligationDirection direction, Currency currency, decimal amount,
        bool opens = false)
    {
        if (movement.Status != CashMovementStatus.Posted)
        {
            throw new DomainException("Only a posted movement can be allocated.");
        }

        var settles = movement.Kind switch
        {
            CashMovementKind.Receipt => ObligationDirection.OwedToUs,
            CashMovementKind.Payment => ObligationDirection.OwedByUs,
            // An employee's own money only opens what the company owes them back; it settles nothing.
            CashMovementKind.PersonalFunding when opens => ObligationDirection.OwedToUs,
            _ => throw new DomainException("Only a receipt or a payment can be allocated."),
        };
        var fits = opens ? direction != settles : direction == settles;
        if (!fits)
        {
            throw new DomainException(opens
                ? "Money paid out opens what's owed to the company; money taken in what it owes."
                : "Money in settles what's owed to the company; money out what the company owes.");
        }

        if (movement.Currency != currency)
        {
            throw new DomainException("The movement is in another currency.");
        }

        var left = movement.Amount - used;
        if (amount > left)
        {
            throw new AllocationExceedsBalance(left);
        }
    }

    /// <summary>Part of a posted receipt or payment settles <paramref name="target"/>; <paramref name="used"/> is what the movement already carries.</summary>
    public static Allocation FromCash(CashMovement movement, decimal used, Obligation target, decimal amount, DateOnly on, Guid byId,
        DateTimeOffset at, string? note)
    {
        CheckCash(movement, used, target.Direction, target.Currency, amount);
        if (on < movement.OperationOn)
        {
            throw new DomainException("It can't be allocated before the money moved.");
        }

        var allocation = new Allocation(AllocationKind.Cash, movement.Id, null, target, amount, on, byId, at, note, null);
        target.Settle(amount);
        return allocation;
    }

    /// <summary>
    /// Sets <paramref name="source"/> and <paramref name="target"/>, owed opposite ways, against each other: both go down
    /// by the amount and the treasury doesn't change. Between two different parties it's a settlement, which needs the
    /// third party's authorization.
    /// </summary>
    public static Allocation Between(Obligation source, Obligation target, decimal amount, DateOnly on, Guid byId, DateTimeOffset at,
        string? note, Guid? authorizationFileId)
    {
        if (source.Id == target.Id || source.Direction == target.Direction)
        {
            throw new DomainException("Only an obligation owed the other way can be set against it.");
        }

        if (source.Currency != target.Currency)
        {
            throw new DomainException("Both must be in the same currency.");
        }

        if (on < source.OpenedOn)
        {
            throw new DomainException("It can't be allocated before it opened.");
        }

        var kind = source.SamePartyAs(target) ? AllocationKind.Offset : AllocationKind.Settlement;
        if (kind == AllocationKind.Settlement && authorizationFileId is null)
        {
            throw new AuthorizationRequired();
        }

        // Check both before touching either, so a refusal leaves neither half-settled.
        if (source.CancelledAt is not null || target.CancelledAt is not null)
        {
            throw new DomainException("It was cancelled.");
        }

        var left = Math.Min(source.Balance, target.Balance);
        if (amount > left)
        {
            throw new AllocationExceedsBalance(left);
        }

        var allocation = new Allocation(kind, null, source.Id, target, amount, on, byId, at, note, authorizationFileId);
        source.Settle(amount);
        target.Settle(amount);
        return allocation;
    }

    /// <summary>Undoes it: what it settled is open again on every side it touched.</summary>
    public void Reverse(Obligation target, Obligation? source, Guid byId, DateTimeOffset at, string? reason)
    {
        if (ReversedAt is not null)
        {
            throw new DomainException("It's already reversed.");
        }

        if (target.Id != TargetId || source?.Id != SourceId)
        {
            throw new DomainException("Those aren't the obligations it settled.");
        }

        ReverseReason = Guard.Required(reason, "The reason");
        if (ReverseReason.Length > CashMovement.MaxNoteLength)
        {
            throw new DomainException("The reason is too long.");
        }

        target.Unsettle(Amount);
        source?.Unsettle(Amount);
        ReversedAt = at;
        ReversedById = byId;
    }
}

public sealed class AuthorizationRequired()
    : DomainException("Settling between two different parties needs the signed authorization.");
