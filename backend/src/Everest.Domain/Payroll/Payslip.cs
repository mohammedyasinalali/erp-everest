using Everest.Domain.Common;

namespace Everest.Domain.Payroll;

public enum PayLineKind
{
    Salary,
    Overtime,
    Incentive,
    Deduction,

    /// <summary>On account of the contract's share (السحب).</summary>
    Drawing,
    Share,
}

/// <summary>One line of a payslip. A salary or drawing line covers the days one contract version paid.</summary>
public sealed record PayLine(
    PayLineKind Kind, decimal Amount, int? Days = null, DateOnly? From = null, DateOnly? To = null, decimal? MonthlyAmount = null,
    Guid? ItemId = null, string? Note = null);

/// <summary>A month's pay worked out but not yet closed.</summary>
public sealed record PayDraft(Currency Currency, int DaysInMonth, int PaidDays, int PayDelayDays, IReadOnlyList<PayLine> Lines)
{
    public decimal Gross => Lines.Where(l => l.Amount > 0).Sum(l => l.Amount);

    public decimal Deductions => -Lines.Where(l => l.Amount < 0).Sum(l => l.Amount);

    public decimal Net => Lines.Sum(l => l.Amount);
}

/// <summary>
/// Works out a month's pay from approved contract versions only (R09-02, R09-03): each day the employee was employed,
/// under an approved contract and not on approved unpaid leave earns the monthly salary ÷ the month's actual days. A
/// probation salary of 3100 in a 31-day month, starting on the 17th, gives 1500 for 15 days.
/// </summary>
public static class PayCalculator
{
    public static PayDraft? Draft(
        DateOnly month,
        DateOnly hiredOn,
        DateOnly? leftOn,
        IEnumerable<PayContract> contracts,
        IEnumerable<(DateOnly From, DateOnly To)> unpaidLeave,
        IEnumerable<PayItem> items)
    {
        if (month.Day != 1)
        {
            throw new DomainException("A month starts on its first day.");
        }

        var approved = contracts.Where(c => c.Approval == PayApproval.Approved).OrderBy(c => c.EffectiveFrom).ThenBy(c => c.DecidedAt).ToList();
        var leave = unpaidLeave.ToList();
        var daysInMonth = DateTime.DaysInMonth(month.Year, month.Month);
        var end = month.AddDays(daysInMonth - 1);

        // Which contract version paid each day; null when nothing was due that day.
        var paid = new List<(DateOnly Day, PayContract Contract)>();
        for (var day = month; day <= end; day = day.AddDays(1))
        {
            var d = day;
            if (d < hiredOn || (leftOn is { } left && d > left) || leave.Any(l => l.From <= d && d <= l.To))
            {
                continue;
            }

            if (approved.LastOrDefault(c => c.EffectiveFrom <= d) is { } contract)
            {
                paid.Add((d, contract));
            }
        }

        var counting = items.Where(i => i.Counts && i.Month == month).ToList();
        if (paid.Count == 0 && counting.Count == 0)
        {
            return null;
        }

        var inForce = approved.LastOrDefault(c => c.EffectiveFrom <= end) ?? paid.LastOrDefault().Contract;
        var currency = paid.Count > 0 ? paid[0].Contract.Currency : inForce?.Currency ?? counting[0].Currency;
        if (paid.Any(p => p.Contract.Currency != currency) || counting.Any(i => i.Currency != currency))
        {
            throw new DomainException("A month is paid in one currency.");
        }

        var lines = paid
            .GroupBy(p => p.Contract.Id)
            .SelectMany(g =>
            {
                var contract = g.First().Contract;
                PayLine Line(PayLineKind kind, decimal monthly) => new(
                    kind, decimal.Round(monthly * g.Count() / daysInMonth, 2, MidpointRounding.AwayFromZero), g.Count(),
                    g.Min(p => p.Day), g.Max(p => p.Day), monthly);
                return new[] { Line(PayLineKind.Salary, contract.MonthlyAmount), Line(PayLineKind.Drawing, contract.MonthlyDrawing) };
            })
            .Where(l => l.MonthlyAmount > 0)
            .ToList();
        lines.AddRange(counting.OrderBy(i => i.Kind).Select(i => new PayLine(
            i.Kind switch
            {
                PayItemKind.Overtime => PayLineKind.Overtime,
                PayItemKind.Incentive => PayLineKind.Incentive,
                PayItemKind.Share => PayLineKind.Share,
                _ => PayLineKind.Deduction,
            },
            i.Effect, ItemId: i.Id, Note: i.Note)));

        return new PayDraft(currency, daysInMonth, paid.Count, inForce?.PayDelayDays ?? 1, lines);
    }
}

/// <summary>
/// A closed month's pay for one employee (R09-02). It never changes once closed: a correction is an adjustment linked
/// to it (R09-03). What's paid is tracked on the obligation it opened in the treasury.
/// </summary>
public class Payslip : Entity
{
    private List<PayLine> _lines = [];

    public Guid EmployeeId { get; private set; }

    public DateOnly Month { get; private set; }

    public Currency Currency { get; private set; }

    public int DaysInMonth { get; private set; }

    public int PaidDays { get; private set; }

    public decimal Gross { get; private set; }

    public decimal Deductions { get; private set; }

    public decimal Net { get; private set; }

    /// <summary>The end of the month plus the contract's delay.</summary>
    public DateOnly DueOn { get; private set; }

    /// <summary>What the company owes for it (or is owed, when deductions exceed the pay).</summary>
    public Guid? ObligationId { get; private set; }

    public Guid ClosedById { get; private set; }

    public IReadOnlyList<PayLine> Lines => _lines;

    private Payslip()
    {
    }

    public Payslip(Guid employeeId, DateOnly month, PayDraft draft, IEnumerable<PayItem> items, Guid closedById)
    {
        EmployeeId = employeeId;
        Month = month;
        Currency = draft.Currency;
        DaysInMonth = draft.DaysInMonth;
        PaidDays = draft.PaidDays;
        Gross = draft.Gross;
        Deductions = draft.Deductions;
        Net = draft.Net;
        DueOn = month.AddDays(draft.DaysInMonth - 1 + draft.PayDelayDays);
        ClosedById = closedById;
        _lines.AddRange(draft.Lines);

        var posted = draft.Lines.Where(l => l.ItemId is not null).Select(l => l.ItemId!.Value).ToHashSet();
        foreach (var item in items.Where(i => posted.Contains(i.Id)))
        {
            item.PostTo(Id);
        }
    }

    public void LinkObligation(Guid obligationId)
    {
        if (ObligationId is not null)
        {
            throw new DomainException("It's already linked.");
        }

        ObligationId = obligationId;
    }
}

/// <summary>
/// Corrects a closed payslip without touching it (R09-03): positive when more is owed to the employee, negative when
/// they were paid too much. It counts once approved, as its own obligation linked to the payslip.
/// </summary>
public class PayAdjustment : Entity
{
    public Guid PayslipId { get; private set; }

    public decimal Amount { get; private set; }

    public Currency Currency { get; private set; }

    public string Reason { get; private set; } = null!;

    public PayApproval Approval { get; private set; }

    public Guid CreatedById { get; private set; }

    public Guid? DecidedById { get; private set; }

    public DateTimeOffset? DecidedAt { get; private set; }

    public string? DecisionNote { get; private set; }

    public Guid? ObligationId { get; private set; }

    private PayAdjustment()
    {
    }

    public PayAdjustment(Payslip payslip, decimal amount, string? reason, Guid createdById)
    {
        if (amount == 0 || decimal.Round(amount, 2) != amount)
        {
            throw new DomainException("The adjustment can't be zero, and has at most two decimals.", "amount");
        }

        Reason = Guard.Required(reason, "The reason");
        if (Reason.Length > PayContract.MaxNoteLength)
        {
            throw new DomainException("The reason is too long.", "reason");
        }

        PayslipId = payslip.Id;
        Amount = amount;
        Currency = payslip.Currency;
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

    public void LinkObligation(Guid obligationId)
    {
        if (Approval != PayApproval.Approved || ObligationId is not null)
        {
            throw new DomainException("Only an approved adjustment opens an obligation, once.");
        }

        ObligationId = obligationId;
    }
}

/// <summary>A payroll month that was closed: its payslips are final.</summary>
public class PayrollMonth : Entity
{
    public DateOnly Month { get; private set; }

    public Guid ClosedById { get; private set; }

    public DateTimeOffset ClosedAt { get; private set; }

    private PayrollMonth()
    {
    }

    public PayrollMonth(DateOnly month, DateOnly today, Guid closedById, DateTimeOffset closedAt)
    {
        if (month.Day != 1)
        {
            throw new DomainException("A month starts on its first day.");
        }

        // A month closes on its actual days: not before its last day.
        if (today < month.AddMonths(1).AddDays(-1))
        {
            throw new DomainException("A month closes on its last day or after.");
        }

        Month = month;
        ClosedById = closedById;
        ClosedAt = closedAt;
    }
}
