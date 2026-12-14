using Everest.Domain.Common;

namespace Everest.Domain.Agents;

public enum AgentTransferStatus
{
    Pending,
    Approved,
    Rejected,
}

/// <summary>
/// A request to move an agent's account to another employee. A department manager asks; the deputy
/// (or the CEO) reviews it (R03-04). Kept with its reason after review.
/// </summary>
public class AgentTransfer : Entity
{
    public Guid AgentId { get; private set; }

    public Agent Agent { get; private set; } = null!;

    /// <summary>The owner when it was asked; null if the account had none.</summary>
    public Guid? FromOwnerId { get; private set; }

    public Guid ToOwnerId { get; private set; }

    public string Reason { get; private set; } = null!;

    public int AppliesFromYear { get; private set; }

    public Guid RequestedById { get; private set; }

    public DateTimeOffset RequestedAt { get; private set; }

    public AgentTransferStatus Status { get; private set; } = AgentTransferStatus.Pending;

    public Guid? ReviewedById { get; private set; }

    public DateTimeOffset? ReviewedAt { get; private set; }

    public string? ReviewNote { get; private set; }

    private AgentTransfer()
    {
    }

    internal AgentTransfer(Agent agent, Guid toOwnerId, string reason, int appliesFromYear, Guid requestedById, DateTimeOffset at)
    {
        Agent = agent;
        AgentId = agent.Id;
        FromOwnerId = agent.OwnerId;
        ToOwnerId = toOwnerId;
        Reason = Guard.Required(reason, nameof(Reason));
        AppliesFromYear = appliesFromYear;
        RequestedById = requestedById;
        RequestedAt = at;
    }

    internal void Close(AgentTransferStatus status, Guid reviewerId, DateTimeOffset at, string? note)
    {
        if (Status != AgentTransferStatus.Pending)
        {
            throw new DomainException("This transfer was already reviewed.");
        }

        Status = status;
        ReviewedById = reviewerId;
        ReviewedAt = at;
        ReviewNote = Guard.Optional(note);
    }
}
