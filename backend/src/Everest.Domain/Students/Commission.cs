using Everest.Domain.Agents;
using Everest.Domain.Common;

namespace Everest.Domain.Students;

/// <summary>What the company owes an agent for a student they enrolled. One per enrollment.</summary>
public class Commission : Entity
{
    public Guid EnrollmentId { get; private set; }

    public Enrollment Enrollment { get; private set; } = null!;

    /// <summary>The agent it is owed to, fixed at creation even if the student later changes agent.</summary>
    public Guid AgentId { get; private set; }

    public Agent Agent { get; private set; } = null!;

    public Money Amount { get; private set; } = null!;

    public CommissionStatus Status { get; private set; } = CommissionStatus.Due;

    public DateOnly? PaidOn { get; private set; }

    private Commission()
    {
    }

    internal Commission(Enrollment enrollment, Guid agentId, Money amount)
    {
        Enrollment = enrollment;
        EnrollmentId = enrollment.Id;
        AgentId = agentId;
        Amount = amount;
    }

    public void ChangeAmount(Money amount)
    {
        if (Status == CommissionStatus.Paid)
        {
            throw new DomainException("A paid commission cannot be changed.");
        }

        Amount = amount;
    }

    public void MarkPaid(DateOnly paidOn)
    {
        if (Status == CommissionStatus.Paid)
        {
            throw new DomainException("Commission is already paid.");
        }

        Status = CommissionStatus.Paid;
        PaidOn = paidOn;
    }
}
