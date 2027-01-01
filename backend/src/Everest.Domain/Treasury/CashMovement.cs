using Everest.Domain.Common;

namespace Everest.Domain.Treasury;

public enum CashMovementKind
{
    /// <summary>Money coming in from outside the company.</summary>
    Receipt,

    /// <summary>Money leaving the company.</summary>
    Payment,

    /// <summary>From one location to another in the same currency. On its way until the receiver confirms (R07-02).</summary>
    Transfer,

    /// <summary>Changing money from one currency to another, between two locations. Also confirmed by the receiver.</summary>
    Exchange,

    /// <summary>An employee putting their own money into their custody: owed back to them, so it needs approval (R07-02).</summary>
    PersonalFunding,

    /// <summary>Undoes a posted movement, the way mistakes are corrected (R07-05). Nothing is ever deleted.</summary>
    Reversal,
}

public enum CashMovementStatus
{
    /// <summary>Sent and already out of the sender's balance; not yet in the receiver's.</summary>
    InTransit,

    /// <summary>Personal funding waiting for the deputy or the CEO.</summary>
    AwaitingApproval,

    Posted,

    /// <summary>Declined by the receiver or rejected: as if it never moved.</summary>
    Cancelled,
}

/// <summary>
/// One movement of company money (R07-01). It records the amount and currency, the rate to the dollar, the day it
/// happened and the day it was entered, who it was for and who actually took it, and the proof, or the reason there's
/// none, which keeps it flagged until proof is attached.
/// </summary>
public class CashMovement : Entity
{
    public const int MaxTextLength = 200;
    public const int MaxNoteLength = 500;

    public CashMovementKind Kind { get; private set; }

    public Guid? FromId { get; private set; }

    public Guid? ToId { get; private set; }

    /// <summary>What left <see cref="FromId"/>, or arrived when there's no sender, in <see cref="Currency"/>.</summary>
    public decimal Amount { get; private set; }

    public Currency Currency { get; private set; }

    /// <summary>For an exchange: what arrived, in <see cref="ToCurrency"/>.</summary>
    public decimal? ToAmount { get; private set; }

    public Currency? ToCurrency { get; private set; }

    /// <summary>Units of <see cref="Currency"/> to one dollar for this operation (1 for dollars).</summary>
    public decimal UsdRate { get; private set; }

    /// <summary>The day the money moved.</summary>
    public DateOnly OperationOn { get; private set; }

    /// <summary>When it was entered.</summary>
    public DateTimeOffset RecordedAt { get; private set; }

    public Guid RecordedById { get; private set; }

    /// <summary>Who the money is for or from: the party it's owed by or to. A payment always names it (R07-01).</summary>
    public string? Counterparty { get; private set; }

    /// <summary>Who actually handed over or took the money, when it isn't the counterparty (R07-03).</summary>
    public string? ActualRecipient { get; private set; }

    public string? Description { get; private set; }

    public Guid? EvidenceFileId { get; private set; }

    /// <summary>Why there's no proof. Kept even after proof arrives, as a record of the exception.</summary>
    public string? ExceptionReason { get; private set; }

    public CashMovementStatus Status { get; private set; }

    public DateTimeOffset? DecidedAt { get; private set; }

    public Guid? DecidedById { get; private set; }

    public string? DeclineReason { get; private set; }

    public Guid? ReversalOfId { get; private set; }

    /// <summary>The reversal that undid this one.</summary>
    public Guid? ReversedById { get; private set; }

    /// <summary>The cost centre a payment is booked to (R08-02); payments only.</summary>
    public Guid? CostCentreId { get; private set; }

    public SpendingClass? SpendingClass { get; private set; }

    /// <summary>A service for one student: booked to that registration alone, never spread (R08-02).</summary>
    public Guid? EnrollmentId { get; private set; }

    /// <summary>Entered without proof: stays on the follow-up list until a file is attached.</summary>
    public bool NeedsEvidence => EvidenceFileId is null && Kind != CashMovementKind.Reversal;

    /// <summary>The dollar equivalent: the amount ÷ the operation's rate.</summary>
    public decimal UsdEquivalent => decimal.Round(Amount / UsdRate, 2);

    /// <summary>Moves between two company locations: left out of the company's money in and out.</summary>
    public bool Internal => Kind is CashMovementKind.Transfer or CashMovementKind.Exchange;

    private CashMovement()
    {
    }

    /// <param name="currency">The sender's currency, or the receiver's when nothing is sent.</param>
    /// <param name="toCurrency">The receiver's currency, for a movement between two locations.</param>
    public CashMovement(
        CashMovementKind kind,
        Guid? fromId,
        Guid? toId,
        decimal amount,
        Currency currency,
        decimal? toAmount,
        Currency? toCurrency,
        decimal? usdRate,
        DateOnly operationOn,
        DateTimeOffset recordedAt,
        Guid recordedById,
        string? counterparty,
        string? actualRecipient,
        string? description,
        Guid? evidenceFileId,
        string? exceptionReason)
    {
        if (kind == CashMovementKind.Reversal)
        {
            throw new DomainException("A reversal is made from the movement it undoes.");
        }

        var (needsFrom, needsTo) = kind switch
        {
            CashMovementKind.Receipt or CashMovementKind.PersonalFunding => (false, true),
            CashMovementKind.Payment => (true, false),
            _ => (true, true),
        };
        if ((fromId is not null) != needsFrom || (toId is not null) != needsTo)
        {
            throw new DomainException($"A {kind} needs {(needsFrom ? "a sender" : "no sender")} and {(needsTo ? "a receiver" : "no receiver")}.",
                (fromId is not null) != needsFrom ? "fromId" : "toId");
        }

        if (fromId is not null && fromId == toId)
        {
            throw new DomainException("Money can't move to where it already is.", "toId");
        }

        CheckAmount(amount, "amount");
        if (kind == CashMovementKind.Transfer && toCurrency != currency)
        {
            throw new DomainException("A transfer stays in one currency: use an exchange to change it.", "toId");
        }

        if (kind == CashMovementKind.Exchange)
        {
            if (toCurrency is null || toCurrency == currency)
            {
                throw new DomainException("An exchange is between two different currencies.", "toId");
            }

            CheckAmount(toAmount ?? 0, "toAmount");
            ToAmount = toAmount;
            ToCurrency = toCurrency;
        }
        else if (toAmount is not null)
        {
            throw new DomainException("Only an exchange has a received amount of its own.", "toAmount");
        }

        Kind = kind;
        FromId = fromId;
        ToId = toId;
        Amount = amount;
        Currency = currency;
        if (kind == CashMovementKind.Transfer)
        {
            ToCurrency = currency;
        }

        UsdRate = RateFor(currency, usdRate, kind == CashMovementKind.Exchange ? (toCurrency, toAmount) : null, amount);
        OperationOn = operationOn;
        RecordedAt = recordedAt;
        RecordedById = recordedById;
        Counterparty = Text(counterparty, MaxTextLength);
        // R07-01: money that goes out names who it is to.
        if (kind == CashMovementKind.Payment && Counterparty is null)
        {
            throw new DomainException("Say who the payment is to.", "counterparty");
        }

        // R07-03: kept only when it is someone else.
        ActualRecipient = Text(actualRecipient, MaxTextLength);
        if (string.Equals(ActualRecipient, Counterparty, StringComparison.OrdinalIgnoreCase))
        {
            ActualRecipient = null;
        }

        Description = Text(description, MaxNoteLength);
        EvidenceFileId = evidenceFileId;
        ExceptionReason = Text(exceptionReason, MaxNoteLength);
        if (EvidenceFileId is null && ExceptionReason is null)
        {
            throw new DomainException("Attach the proof, or say why there's none.", "exceptionReason");
        }

        Status = kind switch
        {
            CashMovementKind.Transfer or CashMovementKind.Exchange => CashMovementStatus.InTransit,
            CashMovementKind.PersonalFunding => CashMovementStatus.AwaitingApproval,
            _ => CashMovementStatus.Posted,
        };
    }

    /// <summary>Books a payment as spending (R08-02): its cost centre and class, and the registration when it's for one student.</summary>
    public void BookTo(Guid? costCentreId, SpendingClass? spendingClass, Guid? enrollmentId)
    {
        if (Kind != CashMovementKind.Payment)
        {
            throw new DomainException("Only a payment is booked as spending.");
        }

        (CostCentreId, SpendingClass, EnrollmentId) = SpendingBooking.Check(costCentreId, spendingClass, enrollmentId);
    }

    /// <summary>The receiver confirms the money arrived.</summary>
    public void Confirm(Guid byId, DateTimeOffset at)
    {
        Decide(CashMovementStatus.InTransit, "Only money on its way can be confirmed.", byId, at);
        Status = CashMovementStatus.Posted;
    }

    /// <summary>The deputy or the CEO accepts an employee's own money into their custody.</summary>
    public void Approve(Guid byId, DateTimeOffset at)
    {
        Decide(CashMovementStatus.AwaitingApproval, "Only personal funding waiting for approval can be approved.", byId, at);
        Status = CashMovementStatus.Posted;
    }

    /// <summary>Refuses money on its way, or personal funding: it goes back to where it was.</summary>
    public void Decline(Guid byId, DateTimeOffset at, string? reason)
    {
        if (Status is not (CashMovementStatus.InTransit or CashMovementStatus.AwaitingApproval))
        {
            throw new DomainException("Only money on its way or waiting for approval can be refused.");
        }

        DeclineReason = Text(reason, MaxNoteLength) ?? throw new DomainException("Say why it's refused.");
        DecidedById = byId;
        DecidedAt = at;
        Status = CashMovementStatus.Cancelled;
    }

    public void AttachEvidence(Guid fileId)
    {
        if (Kind == CashMovementKind.Reversal)
        {
            throw new DomainException("A reversal carries its reason, not proof of its own.");
        }

        // Proof is never replaced (R10-02): a wrong movement is reversed, with its proof kept.
        if (EvidenceFileId is not null)
        {
            throw new DomainException("This movement already has its proof.");
        }

        EvidenceFileId = fileId;
    }

    /// <summary>
    /// The opposite movement, posted at once: back from where the money went to where it came from. The original stays,
    /// marked as reversed.
    /// </summary>
    public CashMovement Reverse(Guid byId, DateTimeOffset at, DateOnly on, string? reason)
    {
        if (Kind == CashMovementKind.Reversal)
        {
            throw new DomainException("A reversal can't be reversed: enter the movement again instead.");
        }

        if (Status != CashMovementStatus.Posted)
        {
            throw new DomainException("Only a posted movement can be reversed.");
        }

        if (ReversedById is not null)
        {
            throw new DomainException("It's already reversed.");
        }

        var reversal = new CashMovement
        {
            Kind = CashMovementKind.Reversal,
            FromId = ToId,
            ToId = FromId,
            Amount = ToAmount ?? Amount,
            Currency = ToCurrency ?? Currency,
            ToAmount = Kind == CashMovementKind.Exchange ? Amount : null,
            ToCurrency = FromId is null || ToId is null ? null : Currency,
            UsdRate = Kind == CashMovementKind.Exchange ? decimal.Round(ToAmount!.Value / UsdEquivalent, 6) : UsdRate,
            OperationOn = on,
            RecordedAt = at,
            RecordedById = byId,
            Counterparty = Counterparty,
            Description = Text(reason, MaxNoteLength) ?? throw new DomainException("Say why it's reversed."),
            Status = CashMovementStatus.Posted,
            ReversalOfId = Id,
        };
        ReversedById = reversal.Id;
        return reversal;
    }

    private void Decide(CashMovementStatus from, string error, Guid byId, DateTimeOffset at)
    {
        if (Status != from)
        {
            throw new DomainException(error);
        }

        DecidedById = byId;
        DecidedAt = at;
    }

    private static decimal RateFor(Currency currency, decimal? given, (Currency? Currency, decimal? Amount)? exchangedTo, decimal amount)
    {
        if (currency == Currency.USD)
        {
            return 1;
        }

        // Changing to or from dollars sets its own rate: what was given for each dollar received.
        if (exchangedTo is { Currency: Currency.USD, Amount: > 0 } usd)
        {
            return decimal.Round(amount / usd.Amount!.Value, 6);
        }

        if (given is not > 0)
        {
            throw new DomainException($"Give the {currency} rate to the dollar for this operation.", "usdRate");
        }

        return given.Value;
    }

    private static void CheckAmount(decimal amount, string field)
    {
        if (amount <= 0 || decimal.Round(amount, 2) != amount)
        {
            throw new DomainException("The amount must be above zero, with at most two decimals.", field);
        }
    }

    private static string? Text(string? value, int max)
    {
        var text = Guard.Optional(value);
        return text is { Length: var n } && n > max ? throw new DomainException("The text is too long.") : text;
    }
}
