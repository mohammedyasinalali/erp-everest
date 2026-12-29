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
/// after the month is due it's paid (1 to 15). A management contract also has a share of the profit, a monthly drawing
/// taken on account of it, and the least that share comes to; each stays apart from the salary. Payroll is worked out
/// from approved versions only; a newer version takes over from its day, and nothing changes a month that was already
/// closed.
/// </summary>
public class PayContract : Entity
{
    public const int MaxNoteLength = 500;

    public Guid EmployeeId { get; private set; }

    public DateOnly EffectiveFrom { get; private set; }

    /// <summary>The salary (الراتب). Zero only for a contract that is all share.</summary>
    public decimal MonthlyAmount { get; private set; }

    /// <summary>Paid with the salary but taken off the share when it's worked out (السحب).</summary>
    public decimal MonthlyDrawing { get; private set; }

    /// <summary>The percentage of the profit (الحصة).</summary>
    public decimal? SharePercent { get; private set; }

    /// <summary>Which profit, and when it's due, in the contract's own words.</summary>
    public string? ShareBasis { get; private set; }

    /// <summary>The least the share comes to for the period it's worked out for (الضمان).</summary>
    public decimal? Guarantee { get; private set; }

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
        Guid createdById, decimal monthlyDrawing = 0, decimal? sharePercent = null, string? shareBasis = null, decimal? guarantee = null)
    {
        if (monthlyAmount < 0 || (monthlyAmount == 0 && sharePercent is null) || decimal.Round(monthlyAmount, 2) != monthlyAmount)
        {
            throw new DomainException("The monthly salary must be above zero, with at most two decimals.", "monthlyAmount");
        }

        if (sharePercent is { } percent && (percent <= 0 || percent > 100 || decimal.Round(percent, 2) != percent))
        {
            throw new DomainException("The share is a percentage above 0 and up to 100, with at most two decimals.", "sharePercent");
        }

        ShareBasis = Guard.Optional(shareBasis);
        if (ShareBasis?.Length > MaxNoteLength)
        {
            throw new DomainException("The text is too long.", "shareBasis");
        }

        if (sharePercent is not null && ShareBasis is null)
        {
            throw new DomainException("Say which profit the share is of.", "shareBasis");
        }

        if (sharePercent is null && (monthlyDrawing != 0 || guarantee is not null || ShareBasis is not null))
        {
            throw new DomainException("A drawing or a guarantee goes with a share: give its percentage.", "sharePercent");
        }

        if (monthlyDrawing < 0 || decimal.Round(monthlyDrawing, 2) != monthlyDrawing)
        {
            throw new DomainException("The drawing must be zero or more, with at most two decimals.", "monthlyDrawing");
        }

        if (guarantee is { } least && (least <= 0 || decimal.Round(least, 2) != least))
        {
            throw new DomainException("The guarantee must be above zero, with at most two decimals.", "guarantee");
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
        MonthlyDrawing = monthlyDrawing;
        SharePercent = sharePercent;
        Guarantee = guarantee;
        CreatedById = createdById;
        Approval = PayApproval.Pending;
    }

    /// <summary>
    /// What a period's share comes to, from the approved contract alone (R09-03): the percentage of the profit, never less
    /// than the guarantee, less what was drawn on account of it. A loss gives no share.
    /// </summary>
    public ShareCalculation ShareOf(decimal profit, DateOnly from, DateOnly to, decimal drawn)
    {
        if (Approval != PayApproval.Approved || SharePercent is not { } percent)
        {
            throw new DomainException("There's no approved contract with a share for that period.", "employeeId");
        }

        if (from.Day != 1 || to.Day != 1 || to < from)
        {
            throw new DomainException("Give the first and the last month.", "shareTo");
        }

        if (decimal.Round(profit, 2) != profit)
        {
            throw new DomainException("At most two decimals.", "profit");
        }

        var share = decimal.Round(Math.Max(0, profit) * percent / 100, 2, MidpointRounding.AwayFromZero);
        return new ShareCalculation(from, to, profit, percent, share, Guarantee, drawn);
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

/// <summary>How a share was worked out: kept with it, so it reads the same later.</summary>
/// <param name="From">The first day of the first month.</param>
/// <param name="To">The first day of the last month.</param>
public sealed record ShareCalculation(DateOnly From, DateOnly To, decimal Profit, decimal Percent, decimal Share, decimal? Guarantee, decimal Drawn)
{
    /// <summary>Negative when more was drawn than the share came to.</summary>
    public decimal Due => Math.Max(Share, Guarantee ?? 0) - Drawn;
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
