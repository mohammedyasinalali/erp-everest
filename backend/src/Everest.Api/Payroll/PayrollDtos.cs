using Everest.Domain.Common;
using Everest.Domain.Employees;
using Everest.Domain.Payroll;

namespace Everest.Api.Payroll;

/// <summary>Who the contracts belong to: enough for the payroll page, without the HR file.</summary>
public record PayrollEmployee(Guid Id, string FullName, string JobTitle, Department Department, DateOnly HiredOn);

public record ContractRow(
    Guid Id, DateOnly EffectiveFrom, decimal MonthlyAmount, Currency Currency, int PayDelayDays, string? Note, PayApproval Approval,
    string? CreatedBy, string? DecidedBy, DateTimeOffset? DecidedAt, string? DecisionNote, bool CanDecide, decimal MonthlyDrawing,
    decimal? SharePercent, string? ShareBasis, decimal? Guarantee);

/// <param name="CanRefuse">It was approved and then contested, and the reader may end the dispute against it.</param>
public record ItemRow(
    Guid Id, Guid EmployeeId, string Employee, DateOnly Month, PayItemKind Kind, decimal Amount, Currency Currency, string Note,
    PayApproval Approval, bool Disputed, string? DisputeNote, string? CreatedBy, string? DecisionNote, Guid? PayslipId, bool CanDecide,
    ShareCalculation? Calculation, bool CanRefuse = false);

public record AdjustmentRow(
    Guid Id, Guid PayslipId, string Employee, DateOnly Month, decimal Amount, Currency Currency, string Reason, PayApproval Approval,
    string? CreatedBy, string? DecisionNote, Guid? ObligationId, decimal? Settled, bool CanDecide);

/// <summary>One employee's month: worked out while it's open, as closed once it is.</summary>
/// <param name="ContractWaiting">A contract version that would pay days of this month still waits for approval.</param>
public record PayRow(
    Guid EmployeeId,
    string Employee,
    Department Department,
    Currency? Currency,
    int DaysInMonth,
    int PaidDays,
    decimal Gross,
    decimal Deductions,
    decimal Net,
    Guid? PayslipId,
    DateOnly? DueOn,
    decimal? Paid,
    string? Problem,
    bool ContractWaiting = false);

/// <param name="CannotClose">
/// Why it can't be closed yet: not_ended, previous_open, later_closed, or something in it still waits for a decision
/// (contract_pending, items_pending).
/// </param>
public record MonthView(
    DateOnly Month,
    DateOnly Today,
    bool Closed,
    DateTimeOffset? ClosedAt,
    string? ClosedBy,
    string? CannotClose,
    DateOnly? LastClosed,
    List<PayRow> Rows,
    List<ItemRow> Items);

public record PayslipView(
    Guid Id,
    Guid EmployeeId,
    string Employee,
    string JobTitle,
    Department Department,
    DateOnly Month,
    Currency Currency,
    int DaysInMonth,
    int PaidDays,
    IReadOnlyList<PayLine> Lines,
    decimal Gross,
    decimal Deductions,
    decimal Net,
    DateOnly DueOn,
    decimal Paid,
    decimal Left,
    List<AdjustmentRow> Adjustments);

public record PayslipSummary(Guid Id, DateOnly Month, Currency Currency, decimal Net, DateOnly DueOn, decimal Paid);

public record ApprovalsView(List<PendingContract> Contracts, List<ItemRow> Items, List<AdjustmentRow> Adjustments);

public record PendingContract(Guid EmployeeId, string Employee, ContractRow Contract);

public record SaveContractRequest(DateOnly EffectiveFrom, decimal MonthlyAmount, Currency Currency, int PayDelayDays, string? Note,
    decimal MonthlyDrawing = 0, decimal? SharePercent = null, string? ShareBasis = null, decimal? Guarantee = null);

/// <param name="Amount">Ignored for a share: it's worked out from <paramref name="Profit"/> and the contract.</param>
/// <param name="ShareFrom">The first month the share is for.</param>
/// <param name="ShareTo">The last one.</param>
public record SaveItemRequest(
    Guid EmployeeId, DateOnly Month, PayItemKind Kind, decimal Amount, string? Note, decimal? Profit = null, DateOnly? ShareFrom = null,
    DateOnly? ShareTo = null);

public record DecideRequest(bool Approve, string? Note);

public record AdjustRequest(decimal Amount, string? Reason);

public record NoteRequest(string? Note);
