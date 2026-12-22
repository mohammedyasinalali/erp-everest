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
}

/// <summary>
/// Something added to or taken from one employee's month besides the salary. It counts only once approved, and an
/// incentive under dispute is never carried into a payslip (R09-03).
/// </summary>
public class PayItem : Entity
{
    public Guid EmployeeId { get; private set; }

    /// <summary>The first day of the month it belongs to.</summary>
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

    /// <summary>The payslip it went into, once the month closed.</summary>
    public Guid? PayslipId { get; private set; }

    public bool Counts => Approval == PayApproval.Approved && !Disputed;

    private PayItem()
    {
    }

    public PayItem(Guid employeeId, DateOnly month, PayItemKind kind, decimal amount, Currency currency, string? note, Guid createdById)
    {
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

    public void Decide(bool approve, Guid byId, DateTimeOffset at, string? note)
    {
        EnsureOpen();
        PayDecision.Check(Approval, approve, note);
        Approval = approve ? PayApproval.Approved : PayApproval.Rejected;
        DecidedById = byId;
        DecidedAt = at;
        DecisionNote = Guard.Optional(note);
    }

    /// <summary>Holds it out of the payslip while it's contested.</summary>
    public void Dispute(string? note)
    {
        EnsureOpen();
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
