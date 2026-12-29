using Everest.Domain.Common;
using Everest.Domain.Employees;
using Everest.Domain.Treasury;

namespace Everest.Api.Treasury;

public record CostCentreRow(Guid Id, string Code, string Name, Department? Department, AllocationBase AllocationBase, bool IsActive, bool IsGeneral);

public record SaveCostCentreRequest(string? Code, string? Name, Department? Department, AllocationBase AllocationBase, bool IsActive = true);

public record PendingBudget(Guid Id, decimal Amount, string? Note, string? By, DateTimeOffset At, bool CanDecide);

public record OverrunRow(
    Guid Id, Guid CostCentreId, string CostCentre, DateOnly Month, Currency Currency, decimal Amount, string Reason, OverrunStatus Status,
    string? RequestedBy, DateTimeOffset RequestedAt, string? DecidedBy, DateTimeOffset? DecidedAt, string? DecisionNote,
    bool CanDecide);

/// <summary>
/// A cost centre's month in one currency (R08-02, BUD): its budget in force, approved overruns, spent, committed, what's
/// left and how much is used. Unbudgeted: spending with no budget set for that month and currency.
/// </summary>
public record BudgetRow(
    Guid CostCentreId,
    string Code,
    string Name,
    Department? Department,
    Currency Currency,
    Guid? BudgetId,
    decimal? Budget,
    string? ApprovedBy,
    decimal Overruns,
    decimal Spent,
    decimal Committed,
    decimal? Limit,
    decimal? Remaining,
    decimal? Consumption,
    bool Over,
    bool Unbudgeted,
    Dictionary<SpendingClass, decimal> ByClass,
    PendingBudget? Pending);

public record BudgetMonthView(DateOnly Month, DateOnly Today, List<BudgetRow> Rows, List<OverrunRow> Overruns, List<CostCentreRow> CostCentres);

public record SaveBudgetRequest(Guid CostCentreId, DateOnly Month, Currency Currency, decimal Amount, string? Note);

public record OverrunRequest(Guid CostCentreId, DateOnly Month, Currency Currency, decimal Amount, string? Reason);

public record BudgetDecision(bool Approve, string? Note);

public record SpendingItemRow(
    Guid Id, bool IsPayment, SpendingClass Class, DateOnly On, decimal Spent, decimal Committed, string? Label, string? Registration);

/// <summary>How one cost centre's spending in the period was spread (R08-02).</summary>
public record CentreAllocation(
    Guid CostCentreId, string Code, string Name, bool IsGeneral, AllocationBase AllocationBase, decimal Total, decimal Direct, decimal Spread,
    decimal Unallocated, int Registrations);

/// <summary>What one registration carries: its own student services, its share of departments' and of the general spending.</summary>
public record RegistrationCost(
    Guid EnrollmentId, string? Application, string Student, string University, DateOnly EnrolledOn, bool ViaAgent, decimal Direct,
    decimal Departments, decimal General)
{
    public decimal Total => Direct + Departments + General;
}

/// <summary>
/// Spending of a period spread over its registrations (R08-02): a student's service once, on that registration; a
/// department's over the registrations its rule covers; the general over all. What has no rule yet, or nothing to
/// spread over, is shown apart. The shares always add back to the spending: <see cref="Balanced"/>.
/// </summary>
public record AllocationView(
    DateOnly From,
    DateOnly To,
    Currency Currency,
    decimal Total,
    decimal Direct,
    decimal Spread,
    decimal Unallocated,
    bool Balanced,
    List<CentreAllocation> Centres,
    List<RegistrationCost> Registrations);
