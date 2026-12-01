namespace Everest.Domain.Tasks;

public enum WorkTaskStatus
{
    Open,
    /// <summary>Finished by the assignee; the creator or an admin still has to approve it.</summary>
    AwaitingApproval,
    Done,
}

public enum TaskPriority
{
    Normal,
    High,
}
