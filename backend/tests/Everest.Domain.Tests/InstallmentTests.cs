using Everest.Domain.Common;
using Everest.Domain.Students;

namespace Everest.Domain.Tests;

public class InstallmentTests
{
    private static readonly DateOnly DueOn = new(2026, 10, 1);

    private static readonly Guid Reviewer = Guid.NewGuid();

    private static Installment NewInstallment() =>
        TestData.Enrollment().AddInstallment(TestData.Usd(1600), DueOn);

    [Fact]
    public void Installments_are_numbered_in_order()
    {
        var enrollment = TestData.Enrollment();
        var first = enrollment.AddInstallment(TestData.Usd(1600), new DateOnly(2026, 9, 1));
        var second = enrollment.AddInstallment(TestData.Usd(1600), new DateOnly(2026, 10, 1));
        Assert.Equal(1, first.Number);
        Assert.Equal(2, second.Number);
    }

    [Fact]
    public void Is_upcoming_before_due_date_and_awaiting_receipt_after()
    {
        var installment = NewInstallment();
        Assert.Equal(InstallmentStatus.Upcoming, installment.StatusOn(DueOn.AddDays(-1)));
        Assert.Equal(InstallmentStatus.AwaitingReceipt, installment.StatusOn(DueOn));
        Assert.Equal(InstallmentStatus.AwaitingReceipt, installment.StatusOn(DueOn.AddDays(45)));
    }

    [Fact]
    public void Submitted_receipt_is_pending_review()
    {
        var installment = NewInstallment();
        installment.SubmitReceipt(DueOn, TestData.Usd(1600), TestData.File(), TestData.Now);
        Assert.Equal(InstallmentStatus.PendingReview, installment.StatusOn(DueOn));
    }

    [Fact]
    public void Confirmed_receipt_confirms_the_installment()
    {
        var installment = NewInstallment();
        var receipt = installment.SubmitReceipt(DueOn, TestData.Usd(1600), TestData.File(), TestData.Now);
        receipt.Confirm(Reviewer, TestData.Now.AddHours(1));
        Assert.Equal(InstallmentStatus.Confirmed, installment.StatusOn(DueOn));
        Assert.Equal(TestData.Now.AddHours(1), receipt.ReviewedAt);
    }

    [Fact]
    public void Rejected_receipt_needs_a_reason_and_allows_a_new_upload()
    {
        var installment = NewInstallment();
        var first = installment.SubmitReceipt(DueOn, TestData.Usd(1600), TestData.File(), TestData.Now);

        Assert.Throws<DomainException>(() => first.Reject(" ", Reviewer, TestData.Now));
        first.Reject("الصورة مو واضحة", Reviewer, TestData.Now.AddHours(1));
        Assert.Equal(InstallmentStatus.Rejected, installment.StatusOn(DueOn));

        installment.SubmitReceipt(DueOn, TestData.Usd(1600), TestData.File(), TestData.Now.AddHours(2));
        Assert.Equal(InstallmentStatus.PendingReview, installment.StatusOn(DueOn));
        Assert.Equal(2, installment.Receipts.Count);
    }

    [Fact]
    public void Cannot_upload_while_a_receipt_is_pending_or_confirmed()
    {
        var installment = NewInstallment();
        var receipt = installment.SubmitReceipt(DueOn, TestData.Usd(1600), TestData.File(), TestData.Now);
        Assert.Throws<DomainException>(() =>
            installment.SubmitReceipt(DueOn, TestData.Usd(1600), TestData.File(), TestData.Now));

        receipt.Confirm(Reviewer, TestData.Now);
        Assert.Throws<DomainException>(() =>
            installment.SubmitReceipt(DueOn, TestData.Usd(1600), TestData.File(), TestData.Now));
    }

    [Fact]
    public void A_receipt_can_only_be_reviewed_once()
    {
        var receipt = NewInstallment().SubmitReceipt(DueOn, TestData.Usd(1600), TestData.File(), TestData.Now);
        receipt.Confirm(Reviewer, TestData.Now);
        Assert.Throws<DomainException>(() => receipt.Confirm(Reviewer, TestData.Now));
        Assert.Throws<DomainException>(() => receipt.Reject("late", Reviewer, TestData.Now));
    }

    [Fact]
    public void Receipt_amount_must_be_positive() =>
        Assert.Throws<DomainException>(() =>
            NewInstallment().SubmitReceipt(DueOn, TestData.Usd(0), TestData.File(), TestData.Now));
}
