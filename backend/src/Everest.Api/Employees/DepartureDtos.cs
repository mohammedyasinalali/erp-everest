using System.ComponentModel.DataAnnotations;
using Everest.Api.Students;
using Everest.Domain.Employees;
using Everest.Domain.Tasks;

namespace Everest.Api.Employees;

/// <param name="GivenOn">Defaults to today.</param>
public record SaveAssetRequest(
    AssetKind Kind,
    [MaxLength(EmployeeAsset.MaxNameLength)] string? Name,
    [MaxLength(EmployeeAsset.MaxNameLength)] string? Identifier,
    DateOnly? GivenOn,
    [MaxLength(EmployeeAsset.MaxNoteLength)] string? Note);

/// <param name="ReturnedOn">Defaults to today.</param>
public record ReturnAssetRequest(DateOnly? ReturnedOn, [MaxLength(EmployeeAsset.MaxNoteLength)] string? Note);

/// <summary>Something of the company an employee holds, or held (R09-04).</summary>
public record AssetRow(
    Guid Id,
    Guid EmployeeId,
    AssetKind Kind,
    string Name,
    string? Identifier,
    DateOnly GivenOn,
    string? Note,
    bool IsHeld,
    DateOnly? ReturnedOn,
    string? ReturnNote,
    NamedRef? ReturnedTo);

public record OpenDepartureRequest(DateOnly LastDay, [MaxLength(Departure.MaxTextLength)] string? Reason);

public record StopAccessRequest([MaxLength(Departure.MaxTextLength)] string? Note);

/// <param name="Until">When the account stops by itself.</param>
/// <param name="Permissions">All the account may still do, out of its position's permissions. May be empty.</param>
public record AllowHandoverRequest(DateTimeOffset Until, List<string>? Permissions, [MaxLength(Departure.MaxTextLength)] string? Note);

/// <param name="TaskIds">Which of the employee's open tasks; all of them when left out.</param>
public record ReassignTasksRequest(Guid ToUserId, List<Guid>? TaskIds);

public record CloseDepartureRequest([MaxLength(Departure.MaxTextLength)] string? Note);

public record DepartureTask(Guid Id, string Title, Department Department, DateOnly? DueOn, TaskPriority Priority);

/// <summary>Company money the employee is responsible for: handed over or closed in the treasury before they go.</summary>
public record DepartureCash(Guid Id, string Name, string Currency);

public record DepartureRow(
    Guid Id,
    NamedRef Employee,
    Department Department,
    DateOnly LastDay,
    DepartureStatus Status,
    DepartureDecision Decision,
    DateTimeOffset? HandoverUntil,
    /// <summary>The account doesn't work right now: stopped, or the handover time ran out.</summary>
    bool AccessBlocked,
    DateTimeOffset OpenedAt,
    DateTimeOffset? ClosedAt);

/// <summary>
/// An employee's departure file (R09-04): the management's decision on the account, what they still hold, the work
/// still with them, and what stops it from being closed.
/// </summary>
public record DepartureFile(
    Guid Id,
    NamedRef Employee,
    string JobTitle,
    Department Department,
    /// <summary>The employee's login account, if they have one.</summary>
    Guid? UserId,
    string? Position,
    DateOnly LastDay,
    string? Reason,
    NamedRef OpenedBy,
    DateTimeOffset OpenedAt,
    DepartureStatus Status,
    DepartureDecision Decision,
    NamedRef? DecidedBy,
    DateTimeOffset? DecidedAt,
    string? DecisionNote,
    DateTimeOffset? HandoverUntil,
    List<string> HandoverPermissions,
    bool InHandover,
    bool AccessBlocked,
    /// <summary>What a handover may leave this account: its position's permissions, without those never lent.</summary>
    List<string> HandoverOptions,
    int MaxHandoverDays,
    List<AssetRow> Assets,
    List<DepartureTask> OpenTasks,
    List<DepartureCash> CashHeld,
    /// <summary>Why it can't be completed yet: decision_pending, assets_held, tasks_open, cash_held.</summary>
    List<string> Blockers,
    NamedRef? ClosedBy,
    DateTimeOffset? ClosedAt,
    string? SettlementNote,
    /// <summary>The signed-in user is the management and isn't the one leaving.</summary>
    bool CanDecide);
