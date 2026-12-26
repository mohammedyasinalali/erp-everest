using Everest.Domain.Common;

namespace Everest.Domain.Students;

/// <summary>
/// One stretch of time during which a company employee was responsible for a student: who it was, who set it and when
/// it moved on. Never deleted or rewritten.
/// </summary>
public class StudentResponsible : Entity
{
    public Guid StudentId { get; private set; }

    /// <summary>The employee's user account.</summary>
    public Guid UserId { get; private set; }

    public DateTimeOffset StartedAt { get; private set; }

    /// <summary>Null while they are the current one.</summary>
    public DateTimeOffset? EndedAt { get; private set; }

    /// <summary>Who set it; null for those taken from the inquiries when the field was added.</summary>
    public Guid? SetById { get; private set; }

    private StudentResponsible()
    {
    }

    internal StudentResponsible(Guid studentId, Guid userId, Guid setById, DateTimeOffset startedAt)
    {
        StudentId = studentId;
        UserId = userId;
        SetById = setById;
        StartedAt = startedAt;
    }

    internal void End(DateTimeOffset at) => EndedAt = at;
}
