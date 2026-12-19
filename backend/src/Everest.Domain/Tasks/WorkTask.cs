using Everest.Domain.Common;
using Everest.Domain.Employees;

namespace Everest.Domain.Tasks;

/// <summary>
/// A piece of work someone in the company has to do, for a department, optionally about one
/// student or agent. Named WorkTask so it never clashes with System.Threading.Tasks.Task.
/// </summary>
public class WorkTask : Entity
{
    public string Title { get; private set; } = null!;

    public string? Description { get; private set; }

    public Department Department { get; private set; }

    /// <summary>The company user who does it; null while nobody has been given it.</summary>
    public Guid? AssigneeId { get; private set; }

    public Guid CreatedById { get; private set; }

    public DateOnly? DueOn { get; private set; }

    public TaskPriority Priority { get; private set; }

    /// <summary>When set, finishing the task sends it to the creator (or an admin) to approve.</summary>
    public bool RequiresApproval { get; private set; }

    public Guid? StudentId { get; private set; }

    public Guid? AgentId { get; private set; }

    public WorkTaskStatus Status { get; private set; } = WorkTaskStatus.Open;

    public DateTimeOffset? CompletedAt { get; private set; }

    public Guid? CompletedById { get; private set; }

    public Guid? ApprovedById { get; private set; }

    /// <summary>Why the approver sent it back, from the last return.</summary>
    public string? ReturnNote { get; private set; }

    private WorkTask()
    {
    }

    public WorkTask(
        string title, Department department, Guid createdById, Guid? assigneeId, DateOnly? dueOn, TaskPriority priority,
        bool requiresApproval, string? description = null)
    {
        CreatedById = createdById;
        Update(title, description, department, assigneeId, dueOn, priority, requiresApproval, null, null);
    }

    public void Update(
        string title, string? description, Department department, Guid? assigneeId, DateOnly? dueOn, TaskPriority priority,
        bool requiresApproval, Guid? studentId, Guid? agentId)
    {
        if (Status == WorkTaskStatus.Done)
        {
            throw new DomainException("A finished task can't be changed. Reopen it first.");
        }

        if (studentId is not null && agentId is not null)
        {
            throw new DomainException("A task is about one student or one agent, not both.");
        }

        Title = Guard.Required(title, nameof(Title));
        Description = Guard.Optional(description);
        Department = department;
        AssigneeId = assigneeId;
        DueOn = dueOn;
        Priority = priority;
        RequiresApproval = requiresApproval;
        StudentId = studentId;
        AgentId = agentId;
    }

    /// <summary>Hands unfinished work to someone else (e.g. when its assignee leaves, R09-04).</summary>
    public void Reassign(Guid assigneeId)
    {
        if (Status == WorkTaskStatus.Done)
        {
            throw new DomainException("A finished task stays with whoever did it.");
        }

        AssigneeId = assigneeId;
    }

    /// <summary>Still open after its due date. Finished work waiting for approval isn't the assignee's delay.</summary>
    public bool IsOverdueOn(DateOnly today) => Status == WorkTaskStatus.Open && DueOn < today;

    public void Complete(Guid byUserId, DateTimeOffset at)
    {
        if (Status != WorkTaskStatus.Open)
        {
            throw new DomainException("Only an open task can be finished.");
        }

        CompletedById = byUserId;
        CompletedAt = at;
        Status = RequiresApproval ? WorkTaskStatus.AwaitingApproval : WorkTaskStatus.Done;
    }

    public void Approve(Guid byUserId, DateTimeOffset at)
    {
        EnsureAwaiting();
        ApprovedById = byUserId;
        Status = WorkTaskStatus.Done;
    }

    /// <summary>Sends a finished task back to the assignee with the reason.</summary>
    public void Return(string note, Guid byUserId, DateTimeOffset at)
    {
        EnsureAwaiting();
        ReturnNote = Guard.Required(note, "Note");
        Status = WorkTaskStatus.Open;
        CompletedAt = null;
        CompletedById = null;
    }

    public void Reopen()
    {
        if (Status == WorkTaskStatus.Open)
        {
            throw new DomainException("The task is already open.");
        }

        Status = WorkTaskStatus.Open;
        CompletedAt = null;
        CompletedById = null;
        ApprovedById = null;
    }

    private void EnsureAwaiting()
    {
        if (Status != WorkTaskStatus.AwaitingApproval)
        {
            throw new DomainException("Only a task waiting for approval can be approved or returned.");
        }
    }
}
