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
    public int Number { get; private set; }

    public Money Amount { get; private set; } = null!;

    public DateOnly DueOn { get; private set; }

    /// <summary>Every receipt ever uploaded, including rejected ones, oldest first.</summary>
    public IReadOnlyCollection<PaymentReceipt> Receipts => _receipts;

    private Installment()
    {
    }

    internal Installment(Enrollment enrollment, int number, Money amount, DateOnly dueOn)
    {
        Enrollment = enrollment;
        EnrollmentId = enrollment.Id;
        Number = number;
        Amount = amount;
        DueOn = dueOn;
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
        if (_receipts.Any(r => r.Status is ReceiptStatus.Pending or ReceiptStatus.Confirmed))
        {
            throw new DomainException("This installment already has a receipt that is pending or confirmed.");
        }

        var receipt = new PaymentReceipt(this, paidOn, amountPaid, file, submittedAt);
        _receipts.Add(receipt);
        return receipt;
    }
}
