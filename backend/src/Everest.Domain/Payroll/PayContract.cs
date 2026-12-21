using Everest.Domain.Common;

namespace Everest.Domain.Payroll;

/// <summary>Nothing with a financial effect counts until the CEO approves it (R09-01, R09-03).</summary>
public enum PayApproval
{
    Pending,
    Approved,
    Rejected,
}

/// <summary>
/// One version of an employee's pay contract (R09-02, R09-03): the monthly salary from a day on, and how many days
/// after the month is due it's paid (1 to 15). Payroll is worked out from approved versions only; a newer version
/// takes over from its day, and nothing changes a month that was already closed.
/// </summary>
public class PayContract : Entity
{
    public const int MaxNoteLength = 500;

    public Guid EmployeeId { get; private set; }

    public DateOnly EffectiveFrom { get; private set; }

    public decimal MonthlyAmount { get; private set; }

    public Currency Currency { get; private set; }

    /// <summary>Days after the end of the month the salary is paid: 1 to 15, per the contract (R09-02).</summary>
    public int PayDelayDays { get; private set; }

    public string? Note { get; private set; }

    public PayApproval Approval { get; private set; }

    public Guid CreatedById { get; private set; }

    public Guid? DecidedById { get; private set; }

    public DateTimeOffset? DecidedAt { get; private set; }

    public string? DecisionNote { get; private set; }

    private PayContract()
    {
    }

    public PayContract(Guid employeeId, DateOnly effectiveFrom, decimal monthlyAmount, Currency currency, int payDelayDays, string? note,
        Guid createdById)
    {
        if (monthlyAmount <= 0 || decimal.Round(monthlyAmount, 2) != monthlyAmount)
        {
            throw new DomainException("The monthly salary must be above zero, with at most two decimals.", "monthlyAmount");
        }

        if (payDelayDays is < 1 or > 15)
        {
            throw new DomainException("It's paid between 1 and 15 days after the month.", "payDelayDays");
        }

        Note = Guard.Optional(note);
        if (Note?.Length > MaxNoteLength)
        {
            throw new DomainException("The note is too long.", "note");
        }

        EmployeeId = employeeId;
        EffectiveFrom = effectiveFrom;
        MonthlyAmount = monthlyAmount;
        Currency = currency;
        PayDelayDays = payDelayDays;
        CreatedById = createdById;
        Approval = PayApproval.Pending;
    }

    public void Decide(bool approve, Guid byId, DateTimeOffset at, string? note)
    {
        PayDecision.Check(Approval, approve, note);
        Approval = approve ? PayApproval.Approved : PayApproval.Rejected;
        DecidedById = byId;
        DecidedAt = at;
        DecisionNote = Guard.Optional(note);
    }
}

internal static class PayDecision
{
    public static void Check(PayApproval current, bool approve, string? note)
    {
        if (current != PayApproval.Pending)
        {
            throw new DomainException("It was already decided.");
        }

        if (!approve && string.IsNullOrWhiteSpace(note))
        {
            throw new DomainException("Say why it's refused.", "note");
        }

        if (note?.Trim().Length > PayContract.MaxNoteLength)
        {
            throw new DomainException("The note is too long.", "note");
        }
    }
}
