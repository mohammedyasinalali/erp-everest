using Everest.Domain.Common;

namespace Everest.Domain.Agents;

/// <summary>
/// One stretch of time during which a company employee was responsible for an agent's account
/// (R03-04: keep the old and new owner and each one's period). Never deleted or rewritten.
/// </summary>
public class AgentOwnerPeriod : Entity
{
    public Guid AgentId { get; private set; }

    /// <summary>The employee's user account.</summary>
    public Guid OwnerId { get; private set; }

    public DateTimeOffset StartedAt { get; private set; }

    /// <summary>Null while it is the current owner.</summary>
    public DateTimeOffset? EndedAt { get; private set; }

    /// <summary>Why the account moved to this owner; null for the first owner.</summary>
    public string? Reason { get; private set; }

    /// <summary>The year from which the profit split follows the new owner (R03-04).</summary>
    public int AppliesFromYear { get; private set; }

    /// <summary>Who approved it (the deputy or CEO), or who set the first owner.</summary>
    public Guid? ApprovedById { get; private set; }

    private AgentOwnerPeriod()
    {
    }

    internal AgentOwnerPeriod(Guid agentId, Guid ownerId, DateTimeOffset startedAt, string? reason, int appliesFromYear, Guid? approvedById)
    {
        AgentId = agentId;
        OwnerId = ownerId;
        StartedAt = startedAt;
        Reason = Guard.Optional(reason);
        AppliesFromYear = appliesFromYear;
        ApprovedById = approvedById;
    }

    internal void End(DateTimeOffset at) => EndedAt = at;
}
