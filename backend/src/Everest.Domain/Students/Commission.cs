using Everest.Domain.Agents;
using Everest.Domain.Common;

namespace Everest.Domain.Students;

/// <summary>
/// What the company owes an agent for a student they enrolled (the agent's share). One per enrollment. It goes
/// through four hands (R05-01): the agent's account owner enters it, accounting approves it, accounting asks for the
/// payout, and the CEO approves the payout. Nobody approves what they entered themselves.
/// </summary>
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

    public Guid? EnteredById { get; private set; }

    public DateTimeOffset? EnteredAt { get; private set; }

    public Guid? ApprovedById { get; private set; }

    public DateTimeOffset? ApprovedAt { get; private set; }

    public Guid? PayoutRequestedById { get; private set; }

    public DateTimeOffset? PayoutRequestedAt { get; private set; }

    public Guid? PayoutApprovedById { get; private set; }

    public DateTimeOffset? PayoutApprovedAt { get; private set; }

    /// <summary>
    /// What the company owes the agent for it in the treasury, opened once it's owed (R06-02, R07-04). A grant or an
    /// advance set against it, and the payout, all settle that one debt, so it's never paid twice.
    /// </summary>
    public Guid? ObligationId { get; private set; }

    /// <summary>How much of it was settled: paid out, or set against a grant or an advance.</summary>
    public decimal Settled { get; private set; }

    /// <summary>
    /// What the agent's own commission table gave for this registration when the share was entered, kept so a later
    /// change of the table doesn't rewrite it (R05-01). Null when no line applied or it couldn't be worked out yet.
    /// </summary>
    public decimal? AgreedAmount { get; private set; }

    public Currency? AgreedCurrency { get; private set; }

    /// <summary>The line it came from: its kind and its amount or percentage.</summary>
    public AgentRateKind? AgreedKind { get; private set; }

    public decimal? AgreedRate { get; private set; }

    /// <summary>Why the share entered isn't what the table gave.</summary>
    public string? DifferenceReason { get; private set; }

    /// <summary>The share entered isn't what the agent's table gave.</summary>
    public bool DiffersFromAgreed =>
        AgreedAmount is { } agreed && (agreed != Amount.Amount || AgreedCurrency != Amount.Currency);

    /// <summary>What the agent is still owed.</summary>
    public decimal Remaining => Amount.Amount - Settled;

    /// <summary>Approved and not yet paid or asked for: the amount can still be corrected (and approved again).</summary>
    public bool IsOpen => Status is CommissionStatus.Entered or CommissionStatus.Due or CommissionStatus.AwaitingCertificate;

    private Commission()
    {
    }

    /// <summary>A commission recorded as already approved (demo data and records from before the approval chain).</summary>
    internal Commission(Enrollment enrollment, Guid agentId, Money amount, bool awaitingCertificate)
    {
        Enrollment = enrollment;
        EnrollmentId = enrollment.Id;
        AgentId = agentId;
        Amount = amount;
        Status = awaitingCertificate ? CommissionStatus.AwaitingCertificate : CommissionStatus.Due;
    }

    /// <summary>Entered by the agent's account owner: waits for accounting.</summary>
    internal Commission(Enrollment enrollment, Guid agentId, Money amount, Guid byUserId, DateTimeOffset at)
    {
        Enrollment = enrollment;
        EnrollmentId = enrollment.Id;
        AgentId = agentId;
        Enter(amount, byUserId, at);
    }

    /// <summary>The account owner enters or corrects the share. A change after approval needs approving again.</summary>
    public void Enter(Money amount, Guid byUserId, DateTimeOffset at)
    {
        if (Status is CommissionStatus.Paid or CommissionStatus.PayoutRequested)
        {
            throw new DomainException("The payout was already asked for: the commission can't be changed.");
        }

        EnsureUntouched();
        ObligationId = null;
        Amount = amount;
        Status = CommissionStatus.Entered;
        EnteredById = byUserId;
        EnteredAt = at;
        ApprovedById = null;
        ApprovedAt = null;
    }

    /// <summary>
    /// Keeps what the agent's table gave next to the share just entered. A share that differs needs its reason, and who
    /// entered it is already kept (R05-01).
    /// </summary>
    public void CompareWithAgreed(Money? agreed, AgentRateKind? kind, decimal? rate, string? reason)
    {
        AgreedAmount = agreed?.Amount;
        AgreedCurrency = agreed?.Currency;
        AgreedKind = kind;
        AgreedRate = rate;
        DifferenceReason = DiffersFromAgreed ? Guard.Required(reason, nameof(DifferenceReason)) : null;
    }

    /// <summary>Accounting approves the entered share. It is owed now, or once the student certificate is in.</summary>
    public void Approve(Guid byUserId, DateTimeOffset at, bool awaitingCertificate)
    {
        if (Status != CommissionStatus.Entered)
        {
            throw new DomainException("Only an entered commission waits for approval.");
        }

        if (byUserId == EnteredById)
        {
            throw new DomainException("Someone else approves what you entered.");
        }

        Status = awaitingCertificate ? CommissionStatus.AwaitingCertificate : CommissionStatus.Due;
        ApprovedById = byUserId;
        ApprovedAt = at;
    }

    /// <summary>The student certificate arrived: the commission is now owed.</summary>
    public void BecomeDue()
    {
        if (Status == CommissionStatus.AwaitingCertificate)
        {
            Status = CommissionStatus.Due;
        }
    }

    public void ChangeAmount(Money amount)
    {
        if (Status is CommissionStatus.Paid or CommissionStatus.PayoutRequested)
        {
            throw new DomainException("A paid commission cannot be changed.");
        }

        EnsureUntouched();
        Amount = amount;
    }

    /// <summary>Ties it to what the company now owes the agent for it.</summary>
    public void Owe(Guid obligationId)
    {
        if (Status is not (CommissionStatus.Due or CommissionStatus.PayoutRequested))
        {
            throw new DomainException("The commission isn't owed yet.");
        }

        if (ObligationId is not null)
        {
            throw new DomainException("What's owed for it is already open.");
        }

        ObligationId = obligationId;
    }

    /// <summary>
    /// Follows its debt: settled in full, it's paid; opened again by a reversal, it's owed again and the payout is asked
    /// for from the start.
    /// </summary>
    public void Follow(decimal settled, DateOnly on)
    {
        if (settled < 0 || settled > Amount.Amount)
        {
            throw new DomainException("That isn't what was settled of this commission.");
        }

        Settled = settled;
        if (Remaining == 0 && Status is CommissionStatus.Due or CommissionStatus.PayoutRequested)
        {
            Status = CommissionStatus.Paid;
            PaidOn = on;
        }
        else if (Remaining > 0 && Status == CommissionStatus.Paid)
        {
            Status = CommissionStatus.Due;
            PaidOn = null;
            PayoutRequestedById = null;
            PayoutRequestedAt = null;
            PayoutApprovedById = null;
            PayoutApprovedAt = null;
        }
    }

    internal void EnsureUntouched()
    {
        if (Settled > 0)
        {
            throw new DomainException("Part of it was already set against a grant or an advance. Reverse that first.");
        }
    }

    /// <summary>Accounting asks for the payout of an owed commission (it never pays by itself).</summary>
    public void RequestPayout(Guid byUserId, DateTimeOffset at)
    {
        if (Status != CommissionStatus.Due)
        {
            throw new DomainException("Only an approved, owed commission can be put up for payout.");
        }

        Status = CommissionStatus.PayoutRequested;
        PayoutRequestedById = byUserId;
        PayoutRequestedAt = at;
    }

    /// <summary>
    /// The payout asked for is taken back before the CEO approved it: the commission is owed again, can be corrected,
    /// and is asked for from the start.
    /// </summary>
    public void WithdrawPayoutRequest()
    {
        if (Status != CommissionStatus.PayoutRequested)
        {
            throw new DomainException("No payout is waiting for this commission.");
        }

        Status = CommissionStatus.Due;
        PayoutRequestedById = null;
        PayoutRequestedAt = null;
    }

    /// <summary>The CEO approves the payout: what was left of the commission is paid.</summary>
    public void ApprovePayout(Guid byUserId, DateTimeOffset at, DateOnly paidOn)
    {
        if (Status != CommissionStatus.PayoutRequested)
        {
            throw new DomainException("Accounting hasn't asked for this payout.");
        }

        Status = CommissionStatus.Paid;
        Settled = Amount.Amount;
        PaidOn = paidOn;
        PayoutApprovedById = byUserId;
        PayoutApprovedAt = at;
    }

    /// <summary>Records a payment made before the approval chain (demo data and imported history).</summary>
    public void MarkPaid(DateOnly paidOn)
    {
        if (Status == CommissionStatus.Paid)
        {
            throw new DomainException("Commission is already paid.");
        }

        if (Status is CommissionStatus.AwaitingCertificate or CommissionStatus.Entered)
        {
            throw new DomainException("The commission isn't owed until the student certificate is uploaded.");
        }

        Status = CommissionStatus.Paid;
        Settled = Amount.Amount;
        PaidOn = paidOn;
    }
}
