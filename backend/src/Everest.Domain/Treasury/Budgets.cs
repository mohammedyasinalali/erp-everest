using Everest.Domain.Common;
using Everest.Domain.Employees;

namespace Everest.Domain.Treasury;

/// <summary>What kind of spending it is (R08-02).</summary>
public enum SpendingClass
{
    /// <summary>The same every month: rent, salaries, subscriptions.</summary>
    Fixed,

    /// <summary>Moves with the work: more students, more of it.</summary>
    Variable,

    /// <summary>Comes with the season: fairs, campaigns, the busy months.</summary>
    Seasonal,

    /// <summary>A one-off outside the plan.</summary>
    Exceptional,
}

/// <summary>
/// Which registrations a cost centre's spending is spread over (R08-02). Shared spending stays apart, unspread, until
/// the management chooses a rule for it.
/// </summary>
public enum AllocationBase
{
    NotAllocated,

    /// <summary>Every registration in the period.</summary>
    AllRegistrations,

    /// <summary>Registrations of students who came through an agent.</summary>
    AgentRegistrations,

    /// <summary>Registrations of students who came directly, without an agent.</summary>
    DirectRegistrations,
}

/// <summary>
/// Where spending is booked (مركز تكلفة, R08-02): one per department, and the general one for what the whole company
/// shares. Budgets are set per centre, month and currency.
/// </summary>
public class CostCentre : Entity
{
    public const int MaxCodeLength = 20;
    public const int MaxNameLength = 100;

    public string Code { get; private set; } = null!;

    public string Name { get; private set; } = null!;

    /// <summary>The department it belongs to; null for the general centre, shared by the whole company.</summary>
    public Department? Department { get; private set; }

    public AllocationBase AllocationBase { get; private set; }

    public bool IsActive { get; private set; } = true;

    public bool IsGeneral => Department is null;

    private CostCentre()
    {
    }

    public CostCentre(string? code, string? name, Department? department, AllocationBase allocationBase)
    {
        Code = Guard.Required(code, "The code").ToUpperInvariant();
        if (Code.Length > MaxCodeLength)
        {
            throw new DomainException("The code is too long.", "code");
        }

        Department = department;
        Update(name, allocationBase, isActive: true);
    }

    public void Update(string? name, AllocationBase allocationBase, bool isActive)
    {
        Name = Guard.Required(name, "The name");
        if (Name.Length > MaxNameLength)
        {
            throw new DomainException("The name is too long.", "name");
        }

        if (!Enum.IsDefined(allocationBase))
        {
            throw new DomainException("Choose how its spending is spread.", "allocationBase");
        }

        AllocationBase = allocationBase;
        IsActive = isActive;
    }
}

public enum BudgetStatus
{
    /// <summary>Entered by the deputy: waits for the CEO.</summary>
    Proposed,

    Approved,

    Rejected,
}

/// <summary>
/// A cost centre's budget for one month in one currency (R08-02). Each change is a new row: the latest approved one is
/// the budget in force, and a proposal changes nothing until the CEO approves it.
/// </summary>
public class Budget : Entity
{
    public Guid CostCentreId { get; private set; }

    /// <summary>The first day of the month it's for.</summary>
    public DateOnly Month { get; private set; }

    public Currency Currency { get; private set; }

    public decimal Amount { get; private set; }

    public string? Note { get; private set; }

    public BudgetStatus Status { get; private set; }

    public Guid ProposedById { get; private set; }

    public DateTimeOffset ProposedAt { get; private set; }

    public Guid? DecidedById { get; private set; }

    public DateTimeOffset? DecidedAt { get; private set; }

    public string? RejectReason { get; private set; }

    private Budget()
    {
    }

    /// <param name="approved">Entered by the CEO, who approves budgets: in force at once.</param>
    public Budget(Guid costCentreId, DateOnly month, Currency currency, decimal amount, string? note, Guid byId, DateTimeOffset at, bool approved)
    {
        if (month.Day != 1)
        {
            throw new DomainException("A budget is for a whole month.");
        }

        // Zero is a real budget: nothing may be spent without the CEO's approval.
        if (amount < 0 || decimal.Round(amount, 2) != amount)
        {
            throw new DomainException("The amount can't be below zero, and has at most two decimals.", "amount");
        }

        CostCentreId = costCentreId;
        Month = month;
        Currency = currency;
        Amount = amount;
        Note = Budgets.Text(note);
        ProposedById = byId;
        ProposedAt = at;
        Status = BudgetStatus.Proposed;
        if (approved)
        {
            Approve(byId, at);
        }
    }

    public void Approve(Guid byId, DateTimeOffset at)
    {
        Pending();
        Status = BudgetStatus.Approved;
        DecidedById = byId;
        DecidedAt = at;
    }

    public void Reject(Guid byId, DateTimeOffset at, string? reason)
    {
        Pending();
        RejectReason = Budgets.Text(reason) ?? throw new DomainException("Say why it's rejected.");
        Status = BudgetStatus.Rejected;
        DecidedById = byId;
        DecidedAt = at;
    }

    private void Pending()
    {
        if (Status != BudgetStatus.Proposed)
        {
            throw new DomainException("It was already decided.");
        }
    }
}

public enum OverrunStatus
{
    Pending,
    Approved,
    Rejected,
}

/// <summary>
/// The CEO's leave to spend past a budget (تفويض التجاوز, R08-02): how much more a cost centre may spend in a month and
/// currency, and why. Without it, spending that would pass the budget is refused.
/// </summary>
public class BudgetOverrun : Entity
{
    public Guid CostCentreId { get; private set; }

    public DateOnly Month { get; private set; }

    public Currency Currency { get; private set; }

    /// <summary>How much more than the budget.</summary>
    public decimal Amount { get; private set; }

    public string Reason { get; private set; } = null!;

    public OverrunStatus Status { get; private set; }

    public Guid RequestedById { get; private set; }

    public DateTimeOffset RequestedAt { get; private set; }

    public Guid? DecidedById { get; private set; }

    public DateTimeOffset? DecidedAt { get; private set; }

    public string? DecisionNote { get; private set; }

    private BudgetOverrun()
    {
    }

    public BudgetOverrun(Guid costCentreId, DateOnly month, Currency currency, decimal amount, string? reason, Guid byId, DateTimeOffset at)
    {
        if (month.Day != 1)
        {
            throw new DomainException("An overrun is for a whole month.");
        }

        if (amount <= 0 || decimal.Round(amount, 2) != amount)
        {
            throw new DomainException("The amount must be above zero, with at most two decimals.", "amount");
        }

        CostCentreId = costCentreId;
        Month = month;
        Currency = currency;
        Amount = amount;
        Reason = Budgets.Text(reason) ?? throw new DomainException("Say why the budget isn't enough.", "reason");
        RequestedById = byId;
        RequestedAt = at;
    }

    public void Approve(Guid byId, DateTimeOffset at, string? note) => Decide(OverrunStatus.Approved, byId, at, Budgets.Text(note));

    public void Reject(Guid byId, DateTimeOffset at, string? reason) =>
        Decide(OverrunStatus.Rejected, byId, at, Budgets.Text(reason) ?? throw new DomainException("Say why it's rejected."));

    private void Decide(OverrunStatus status, Guid byId, DateTimeOffset at, string? note)
    {
        if (Status != OverrunStatus.Pending)
        {
            throw new DomainException("It was already decided.");
        }

        Status = status;
        DecidedById = byId;
        DecidedAt = at;
        DecisionNote = note;
    }
}

/// <summary>
/// Where a cost centre's month stands in one currency (R08-02): spent, still owed (committed), what's left of the budget
/// and approved overruns, and how much of it is used.
/// </summary>
public readonly record struct BudgetUse(decimal? Budget, decimal Overruns, decimal Spent, decimal Committed)
{
    /// <summary>The budget and every approved overrun: what may be spent in all. Null without a budget.</summary>
    public decimal? Limit => Budget is { } b ? b + Overruns : null;

    public decimal Used => Spent + Committed;

    public decimal? Remaining => Limit - Used;

    /// <summary>Used ÷ budget, in percent, to one decimal. Null without a budget, or with a budget of zero.</summary>
    public decimal? Consumption => Budget is > 0 ? decimal.Round(Used / Budget.Value * 100, 1) : null;

    public bool Over => Limit is { } limit && Used > limit;

    /// <summary>How far past the limit <paramref name="more"/> would take it; zero when it fits, or there's no budget.</summary>
    public decimal OverBy(decimal more) => Limit is { } limit ? Math.Max(0, Used + more - limit) : 0;
}

public static class Budgets
{
    public const int MaxNoteLength = CashMovement.MaxNoteLength;

    public static DateOnly MonthOf(DateOnly day) => new(day.Year, day.Month, 1);

    /// <summary>
    /// Splits <paramref name="amount"/> into <paramref name="parts"/> shares to the cent whose sum is exactly the amount
    /// (R08-02): the cents left over go one each to the first shares.
    /// </summary>
    public static decimal[] Split(decimal amount, int parts)
    {
        if (parts <= 0)
        {
            throw new DomainException("There's nothing to spread it over.");
        }

        var cents = decimal.Round(amount * 100, 0, MidpointRounding.AwayFromZero);
        var each = decimal.Truncate(cents / parts);
        var left = (int)(cents - each * parts);
        return Enumerable.Range(0, parts).Select(i => (each + (i < Math.Abs(left) ? Math.Sign(left) : 0)) / 100m).ToArray();
    }

    internal static string? Text(string? value)
    {
        var text = Guard.Optional(value);
        return text is { Length: > MaxNoteLength } ? throw new DomainException("The text is too long.") : text;
    }
}

internal static class SpendingBooking
{
    /// <summary>A cost centre comes with its class; a student's registration only with a cost centre.</summary>
    public static (Guid?, SpendingClass?, Guid?) Check(Guid? costCentreId, SpendingClass? spendingClass, Guid? enrollmentId)
    {
        if (costCentreId is null)
        {
            return spendingClass is null && enrollmentId is null
                ? (null, null, null)
                : throw new DomainException("Choose the cost centre it's booked to.", "costCentreId");
        }

        if (spendingClass is not { } c || !Enum.IsDefined(c))
        {
            throw new DomainException("Say whether it's fixed, variable, seasonal or exceptional.", "spendingClass");
        }

        return (costCentreId, spendingClass, enrollmentId);
    }
}
