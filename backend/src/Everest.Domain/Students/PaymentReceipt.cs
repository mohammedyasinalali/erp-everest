using Everest.Domain.Common;
using Everest.Domain.Files;

namespace Everest.Domain.Students;

/// <summary>A bank receipt (ديكونت) uploaded as proof that an installment was paid.</summary>
public class PaymentReceipt : Entity
{
    public Guid InstallmentId { get; private set; }

    /// <summary>
    /// The agent the student was with when the receipt was submitted (null for a direct student). Stays with the
    /// receipt when the student moves to another agent: each agent sees only the receipt files from their time.
    /// </summary>
    public Guid? AgentId { get; private set; }

    public Installment Installment { get; private set; } = null!;

    public DateOnly PaidOn { get; private set; }

    /// <summary>What the agent says they paid. May differ in currency from the installment.</summary>
    public Money AmountPaid { get; private set; } = null!;

    public Guid FileId { get; private set; }

    public StoredFile File { get; private set; } = null!;

    public DateTimeOffset SubmittedAt { get; private set; }

    public ReceiptStatus Status { get; private set; } = ReceiptStatus.Pending;

    public DateTimeOffset? ReviewedAt { get; private set; }

    /// <summary>The staff user who confirmed or rejected the receipt.</summary>
    public Guid? ReviewedById { get; private set; }

    public string? RejectionReason { get; private set; }

    private PaymentReceipt()
    {
    }

    internal PaymentReceipt(Installment installment, DateOnly paidOn, Money amountPaid, StoredFile file, DateTimeOffset submittedAt)
    {
        if (amountPaid.Amount == 0)
        {
            throw new DomainException("Amount paid must be greater than zero.");
        }

        Installment = installment;
        InstallmentId = installment.Id;
        var student = installment.Enrollment?.Student
            ?? throw new InvalidOperationException("Load the installment's enrollment and student before adding a receipt.");
        AgentId = student.AgentId;
        PaidOn = paidOn;
        AmountPaid = amountPaid;
        File = file;
        FileId = file.Id;
        SubmittedAt = submittedAt;
    }

    public void Confirm(Guid reviewerId, DateTimeOffset reviewedAt)
    {
        EnsurePending();
        Status = ReceiptStatus.Confirmed;
        ReviewedById = reviewerId;
        ReviewedAt = reviewedAt;
    }

    public void Reject(string reason, Guid reviewerId, DateTimeOffset reviewedAt)
    {
        EnsurePending();
        RejectionReason = Guard.Required(reason, "Rejection reason");
        Status = ReceiptStatus.Rejected;
        ReviewedById = reviewerId;
        ReviewedAt = reviewedAt;
    }

    private void EnsurePending()
    {
        if (Status != ReceiptStatus.Pending)
        {
            throw new DomainException("Only a pending receipt can be reviewed.");
        }
    }
}
