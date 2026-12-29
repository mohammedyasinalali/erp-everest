using System.ComponentModel.DataAnnotations;
using Everest.Api.Common;
using Everest.Api.Students;
using Everest.Domain.Employees;

namespace Everest.Api.Employees;

public record EmployeesSummary(int ActiveEmployees, int AwayToday, int PendingRequests, int LeftEmployees);

public record AwayInfo(LeaveType Type, DateOnly Until);

public record EmployeeListItem(
    Guid Id,
    string FullName,
    string JobTitle,
    Department Department,
    string Phone,
    EmployeeStatus Status,
    AwayInfo? AwayToday,
    int AnnualLeaveRemaining,
    int PendingRequests,
    bool HasLogin);

public record LeaveBalance(int Year, int Allowance, int Taken, int Pending, int Remaining);

public record LeaveRow(
    Guid Id,
    LeaveType Type,
    DateOnly StartsOn,
    DateOnly EndsOn,
    int WorkingDays,
    string? Reason,
    LeaveStatus Status,
    DateTimeOffset RequestedAt,
    DateTimeOffset? ReviewedAt,
    string? ReviewedBy,
    string? ReviewNote,
    /// <summary>Who a pending request waits for: Manager, Deputy or Ceo.</summary>
    LeaveStep? Step = null,
    string? ManagerApprovedBy = null,
    string? DeputyApprovedBy = null);

public record EmployeeProfile(
    Guid Id,
    string FullName,
    string JobTitle,
    Department Department,
    string Phone,
    string? Email,
    DateOnly HiredOn,
    int AnnualLeaveDays,
    EmployeeStatus Status,
    DateOnly? LeftOn,
    string? Notes,
    MoneyDto? MonthlySalary,
    Guid? UserId,
    string? LoginEmail,
    NamedRef? Manager,
    AwayInfo? AwayToday,
    LeaveBalance Balance,
    List<LeaveRow> Leave,
    /// <summary>
    /// The signed-in user may start, decide, close or call off this employee's leaving: not their own, and a manager's
    /// or the CEO's only by the CEO (R11-01).
    /// </summary>
    bool CanHandleLeaving = false);

/// <summary>A leave request still going up the chain, with what the reviewer needs to decide.</summary>
public record PendingLeave(
    Guid Id,
    Guid EmployeeId,
    string EmployeeName,
    Department Department,
    LeaveType Type,
    DateOnly StartsOn,
    DateOnly EndsOn,
    int WorkingDays,
    string? Reason,
    DateTimeOffset RequestedAt,
    int AnnualLeaveRemaining,
    LeaveStep Step,
    /// <summary>Whether the signed-in user decides at this step.</summary>
    bool CanReview,
    string? ManagerApprovedBy,
    string? DeputyApprovedBy);

public record SaveEmployeeRequest(
    [Required, MaxLength(200)] string FullName,
    [Required, MaxLength(120)] string JobTitle,
    Department Department,
    [Required, MaxLength(40)] string Phone,
    [EmailAddress, MaxLength(254)] string? Email,
    DateOnly HiredOn,
    [Range(0, 60)] int AnnualLeaveDays,
    [MaxLength(4000)] string? Notes,
    Guid? UserId,
    /// <summary>Monthly salary; null to leave it unrecorded.</summary>
    MoneyDto? MonthlySalary = null,
    /// <summary>The direct manager's account: the first step for this employee's leave.</summary>
    Guid? ManagerId = null);

public record LeaveInput(
    LeaveType Type,
    DateOnly StartsOn,
    DateOnly EndsOn,
    [MaxLength(500)] string? Reason);

public record ReviewLeaveRequest([MaxLength(500)] string? Note);

public record AvailableUser(Guid Id, string FullName, string Email, string Role);

/// <summary>A company account that can be someone's direct manager.</summary>
public record ManagerOption(Guid Id, string FullName, string? Position);

/// <summary>The signed-in staff member's own leave page.</summary>
public record MyLeave(Guid EmployeeId, string FullName, string JobTitle, Department Department, LeaveBalance Balance, List<LeaveRow> Requests);
