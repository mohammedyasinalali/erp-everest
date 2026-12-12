using System.ComponentModel.DataAnnotations;
using Everest.Api.Students;
using Everest.Domain.Employees;
using Everest.Domain.Tasks;

namespace Everest.Api.Tasks;

/// <summary>Which tasks: given to me, given by me, or everyone's.</summary>
public enum TaskView
{
    Mine,
    Created,
    All,
}

/// <summary>Open = not done (includes waiting for approval).</summary>
public enum TaskFilter
{
    Open,
    Overdue,
    Awaiting,
    Done,
    All,
}

public record TaskRow(
    Guid Id,
    string Title,
    string? Description,
    Department Department,
    TaskPriority Priority,
    WorkTaskStatus Status,
    DateOnly? DueOn,
    bool Overdue,
    bool RequiresApproval,
    NamedRef? Assignee,
    NamedRef CreatedBy,
    NamedRef? Student,
    NamedRef? Agent,
    string? ReturnNote,
    DateTimeOffset CreatedAt,
    DateTimeOffset? CompletedAt,
    /// <summary>What the signed-in user may do with it.</summary>
    bool CanEdit,
    bool CanComplete,
    bool CanApprove);

public record SaveTaskRequest(
    [Required, MaxLength(200)] string Title,
    [MaxLength(2000)] string? Description,
    Department Department,
    Guid? AssigneeId,
    DateOnly? DueOn,
    TaskPriority Priority,
    bool RequiresApproval,
    Guid? StudentId,
    Guid? AgentId);

public record ReturnTaskRequest([Required, MaxLength(500)] string Note);

/// <summary>Per department: tasks finished in the last 30 days out of those plus the ones still open.</summary>
public record DepartmentProgress(Department Department, int Done, int Total);

public record TasksSummary(int Open, int Overdue, int AwaitingMyApproval, int MineOpen, List<DepartmentProgress> Departments);
