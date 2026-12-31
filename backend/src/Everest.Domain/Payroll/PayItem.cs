using Everest.Domain.Common;

namespace Everest.Domain.Payroll;

public enum PayItemKind
{
    /// <summary>إضافي</summary>
    Overtime,

    /// <summary>حافز: the management's own, never an agent's incentive (R09-03).</summary>
    Incentive,

    /// <summary>A deduction from the month's pay.</summary>
    Deduction,

    /// <summary>حصة: the contract's share of a period's profit, worked out and never typed (R09-03).</summary>
    Share,
}

/// <summary>
/// Something added to or taken from one employee's month besides the salary. It counts only once approved, and an
/// incentive under dispute is never carried into a payslip (R09-03): when its month closes it moves into the next one,
/// still contested, until it's settled or refused.
/// </summary>
public class PayItem : Entity
{
    public Guid EmployeeId { get; private set; }

    /// <summary>The first day of the month it's paid with: the one it was entered for, or a later one it was carried into.</summary>
    public DateOnly Month { get; private set; }

    public PayItemKind Kind { get; private set; }

    public decimal Amount { get; private set; }

    public Currency Currency { get; private set; }

    public string Note { get; private set; } = null!;

    public PayApproval Approval { get; private set; }

    /// <summary>Contested: held out of the payslip until settled, then approved or refused.</summary>
    public bool Disputed { get; private set; }

    public string? DisputeNote { get; private set; }

    public Guid CreatedById { get; private set; }

    public Guid? DecidedById { get; private set; }

    public DateTimeOffset? DecidedAt { get; private set; }

    public string? DecisionNote { get; private set; }

    /// <summary>For a share: how it was worked out.</summary>
    public ShareCalculation? Calculation { get; private set; }

    /// <summary>The payslip it went into, once the month closed.</summary>
    public Guid? PayslipId { get; private set; }

    public bool Counts => Approval == PayApproval.Approved && !Disputed;

    private PayItem()
    {
    }

    /// <summary>A period's share, paid in a later month than the last it covers.</summary>
    public static PayItem ShareOf(PayContract contract, DateOnly month, ShareCalculation calculation, string? note, Guid createdById)
    {
        if (calculation.To >= month)
        {
            throw new DomainException("A share is paid in a month after its period.", "shareTo");
        }

        if (calculation.Due <= 0)
        {
            throw new DomainException("What was drawn already covers the share.", "profit");
        }

        return new PayItem(contract.EmployeeId, month, PayItemKind.Share, calculation.Due, contract.Currency, note, createdById, calculation);
    }

    public PayItem(Guid employeeId, DateOnly month, PayItemKind kind, decimal amount, Currency currency, string? note, Guid createdById)
        : this(employeeId, month, kind, amount, currency, note, createdById, null)
    {
    }

    private PayItem(
        Guid employeeId, DateOnly month, PayItemKind kind, decimal amount, Currency currency, string? note, Guid createdById,
        ShareCalculation? calculation)
    {
        if ((kind == PayItemKind.Share) != (calculation is not null))
        {
            throw new DomainException("A share is worked out from the contract.", "kind");
        }

        Calculation = calculation;
        if (month.Day != 1)
        {
            throw new DomainException("A month starts on its first day.");
        }

        if (amount <= 0 || decimal.Round(amount, 2) != amount)
        {
            throw new DomainException("The amount must be above zero, with at most two decimals.", "amount");
        }

        Note = Guard.Required(note, "What it's for");
        if (Note.Length > PayContract.MaxNoteLength)
        {
            throw new DomainException("The note is too long.", "note");
        }

        EmployeeId = employeeId;
        Month = month;
        Kind = kind;
        Amount = amount;
        Currency = currency;
        CreatedById = createdById;
        Approval = PayApproval.Pending;
    }

    /// <summary>The signed effect on the month's pay.</summary>
    public decimal Effect => Kind == PayItemKind.Deduction ? -Amount : Amount;

    /// <summary>
    /// Approves or refuses it. What was approved and then contested can still be refused: that is how a dispute ends
    /// against it, instead of staying contested for good.
    /// </summary>
    public void Decide(bool approve, Guid byId, DateTimeOffset at, string? note)
    {
        EnsureOpen();
        var takenBack = !approve && Disputed && Approval == PayApproval.Approved;
        PayDecision.Check(takenBack ? PayApproval.Pending : Approval, approve, note);
        Approval = approve ? PayApproval.Approved : PayApproval.Rejected;
        DecidedById = byId;
        DecidedAt = at;
        DecisionNote = Guard.Optional(note);
        if (!approve)
        {
            // A refusal ends the dispute too: nothing is left to hold out of a payslip.
            Disputed = false;
        }
    }

    /// <summary>Holds it out of the payslip while it's contested.</summary>
    public void Dispute(string? note)
    {
        EnsureOpen();
        if (Approval == PayApproval.Rejected)
        {
            throw new DomainException("It was refused: there's nothing left to contest.");
        }

        DisputeNote = Guard.Required(note, "What's contested");
        if (DisputeNote.Length > PayContract.MaxNoteLength)
        {
            throw new DomainException("The note is too long.", "note");
        }

        Disputed = true;
    }

    public void SettleDispute()
    {
        EnsureOpen();
        if (!Disputed)
        {
            throw new DomainException("It isn't contested.");
        }

        Disputed = false;
    }

    /// <summary>
    /// Moves a contested item into the next month when its own closes (R09-03). It was never paid, and it isn't left in a
    /// month nothing can change any more: it stays open there until it's settled or refused.
    /// </summary>
    public void CarryTo(DateOnly month)
    {
        EnsureOpen();
        if (!Disputed || Approval == PayApproval.Rejected)
        {
            throw new DomainException("Only a contested item is carried into the next month.");
        }

        if (month.Day != 1 || month <= Month)
        {
            throw new DomainException("An item is carried into a later month.");
        }

        Month = month;
    }

    internal void PostTo(Guid payslipId)
    {
        if (!Counts)
        {
            throw new DomainException("Only an approved, uncontested item goes into a payslip.");
        }

        PayslipId = payslipId;
    }

    private void EnsureOpen()
    {
        if (PayslipId is not null)
        {
            throw new DomainException("It's in a closed payslip: correct it with an adjustment.");
        }
    }
}
