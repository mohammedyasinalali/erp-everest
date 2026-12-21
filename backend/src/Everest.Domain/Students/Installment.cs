using Everest.Domain.Common;
using Everest.Domain.Files;

namespace Everest.Domain.Students;

/// <summary>
/// One tuition payment owed to the university. The agent pays it at the bank and uploads the
/// bank receipt (ديكونت); staff then confirm or reject it.
/// </summary>
public class Installment : Entity
{
    private readonly List<PaymentReceipt> _receipts = [];

    public Guid EnrollmentId { get; private set; }

    public Enrollment Enrollment { get; private set; } = null!;

    /// <summary>1, 2, 3… within the enrollment.</summary>
    public int Number { get; internal set; }

    public Money Amount { get; private set; } = null!;

    public DateOnly DueOn { get; private set; }

    /// <summary>Every receipt ever uploaded, including rejected ones, oldest first.</summary>
    public IReadOnlyCollection<PaymentReceipt> Receipts => _receipts;

    private Installment()
    {
    }

    internal Installment(Enrollment enrollment, int number, Money amount, DateOnly dueOn)
    {
        EnsurePositive(amount);
        Enrollment = enrollment;
        EnrollmentId = enrollment.Id;
        Number = number;
        Amount = amount;
        DueOn = dueOn;
    }

    /// <summary>A pending or confirmed receipt locks the amount and due date.</summary>
    public bool HasLiveReceipt => _receipts.Any(r => r.Status is ReceiptStatus.Pending or ReceiptStatus.Confirmed);

    internal void Change(Money amount, DateOnly dueOn)
    {
        if (HasLiveReceipt)
        {
            throw new DomainException("An installment with a pending or confirmed receipt can't be changed.");
        }

        EnsurePositive(amount);
        Amount = amount;
        DueOn = dueOn;
    }

    private static void EnsurePositive(Money amount)
    {
        if (amount.Amount == 0)
        {
            throw new DomainException("Installment amount must be greater than zero.", "amount");
        }
    }

    public PaymentReceipt? LatestReceipt => _receipts.OrderBy(r => r.SubmittedAt).LastOrDefault();

    public InstallmentStatus StatusOn(DateOnly today)
    {
        if (_receipts.Any(r => r.Status == ReceiptStatus.Confirmed))
        {
            return InstallmentStatus.Confirmed;
        }

        return LatestReceipt?.Status switch
        {
            ReceiptStatus.Pending => InstallmentStatus.PendingReview,
            ReceiptStatus.Rejected => InstallmentStatus.Rejected,
            _ => today >= DueOn ? InstallmentStatus.AwaitingReceipt : InstallmentStatus.Upcoming,
        };
    }

    public PaymentReceipt SubmitReceipt(DateOnly paidOn, Money amountPaid, StoredFile file, DateTimeOffset submittedAt)
    {
        if (HasLiveReceipt)
        {
            throw new DomainException("This installment already has a receipt that is pending or confirmed.");
        }

        var receipt = new PaymentReceipt(this, paidOn, amountPaid, file, submittedAt);
        _receipts.Add(receipt);
        return receipt;
    }

    /// <summary>
    /// Staff record a payment themselves (a student who came directly, or a receipt sent by other means):
    /// the receipt is confirmed at once by the same person.
    /// </summary>
    public PaymentReceipt RecordPayment(DateOnly paidOn, Money amountPaid, StoredFile file, Guid staffId, DateTimeOffset at)
    {
        var receipt = SubmitReceipt(paidOn, amountPaid, file, at);
        receipt.Confirm(staffId, at);
        return receipt;
    }
}
