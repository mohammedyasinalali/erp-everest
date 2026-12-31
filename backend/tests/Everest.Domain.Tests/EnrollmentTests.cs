using Everest.Domain.Common;
using Everest.Domain.Students;
using Everest.Domain.Universities;

namespace Everest.Domain.Tests;

public class EnrollmentTests
{
    private static readonly Guid Staff = Guid.NewGuid();

    [Fact]
    public void Installments_are_renumbered_by_due_date()
    {
        var enrollment = TestData.Enrollment();
        var october = enrollment.AddInstallment(TestData.Usd(1000), new DateOnly(2026, 10, 1));
        var september = enrollment.AddInstallment(TestData.Usd(1000), new DateOnly(2026, 9, 1));

        Assert.Equal(1, september.Number);
        Assert.Equal(2, october.Number);

        enrollment.ChangeInstallment(september, TestData.Usd(1200), new DateOnly(2026, 11, 1));
        Assert.Equal(1, october.Number);
        Assert.Equal(2, september.Number);
        Assert.Equal(1200, september.Amount.Amount);
    }

    [Fact]
    public void Removing_an_installment_closes_the_gap()
    {
        var enrollment = TestData.Enrollment();
        var first = enrollment.AddInstallment(TestData.Usd(1000), new DateOnly(2026, 9, 1));
        var second = enrollment.AddInstallment(TestData.Usd(1000), new DateOnly(2026, 10, 1));
        var third = enrollment.AddInstallment(TestData.Usd(1000), new DateOnly(2026, 11, 1));

        enrollment.RemoveInstallment(second);

        Assert.Equal([first, third], enrollment.Installments.OrderBy(i => i.Number));
        Assert.Equal(2, third.Number);
    }

    [Fact]
    public void Installments_with_receipts_are_locked()
    {
        var enrollment = TestData.Enrollment();
        var installment = enrollment.AddInstallment(TestData.Usd(1000), new DateOnly(2026, 9, 1));
        var receipt = installment.SubmitReceipt(new DateOnly(2026, 9, 1), TestData.Usd(1000), TestData.File(), TestData.Now);

        Assert.Throws<DomainException>(() => enrollment.ChangeInstallment(installment, TestData.Usd(900), new DateOnly(2026, 9, 1)));
        Assert.Throws<DomainException>(() => enrollment.RemoveInstallment(installment));
        Assert.False(enrollment.CanBeDeleted);

        // A rejected receipt unlocks changes, but the installment keeps its history and can't be removed.
        receipt.Reject("مو واضح", Staff, TestData.Now);
        enrollment.ChangeInstallment(installment, TestData.Usd(900), new DateOnly(2026, 9, 15));
        Assert.Throws<DomainException>(() => enrollment.RemoveInstallment(installment));
    }

    [Fact]
    public void Installments_need_an_amount()
    {
        var enrollment = TestData.Enrollment();
        Assert.Throws<DomainException>(() => enrollment.AddInstallment(TestData.Usd(0), new DateOnly(2026, 9, 1)));
    }

    [Fact]
    public void Another_enrollments_installment_is_refused()
    {
        var one = TestData.Enrollment();
        var other = TestData.Enrollment();
        var installment = other.AddInstallment(TestData.Usd(1000), new DateOnly(2026, 9, 1));

        Assert.Throws<DomainException>(() => one.RemoveInstallment(installment));
    }

    [Fact]
    public void Staff_recorded_payment_is_confirmed_at_once()
    {
        var installment = TestData.Enrollment().AddInstallment(TestData.Usd(1000), new DateOnly(2026, 9, 1));

        var receipt = installment.RecordPayment(new DateOnly(2026, 9, 2), TestData.Usd(1000), TestData.File(), Staff, TestData.Now);

        Assert.Equal(ReceiptStatus.Confirmed, receipt.Status);
        Assert.Equal(Staff, receipt.ReviewedById);
        Assert.Equal(InstallmentStatus.Confirmed, installment.StatusOn(new DateOnly(2026, 9, 2)));
    }

    [Fact]
    public void Due_commission_can_be_cleared_but_not_a_paid_one()
    {
        var enrollment = TestData.Enrollment();
        enrollment.SetCommission(TestData.Usd(400));
        enrollment.ClearCommission();
        Assert.Null(enrollment.Commission);

        enrollment.SetCommission(TestData.Usd(400)).MarkPaid(new DateOnly(2026, 10, 1));
        Assert.Throws<DomainException>(enrollment.ClearCommission);
        Assert.False(enrollment.CanBeDeleted);
    }

    [Fact]
    public void Update_moves_the_enrollment()
    {
        var enrollment = TestData.Enrollment();
        var medipol = new University("Medipol", "Turkey");

        enrollment.Update(medipol, new DateOnly(2026, 10, 1), "  Medicine ");

        Assert.Equal(medipol.Id, enrollment.UniversityId);
        Assert.Equal("Medicine", enrollment.Program);
        Assert.True(enrollment.CanBeDeleted);
    }

    [Fact]
    public void A_cancelled_registration_is_kept_as_it_was()
    {
        var enrollment = TestData.Enrollment();
        var installment = enrollment.AddInstallment(TestData.Usd(1000), new DateOnly(2026, 9, 1));
        enrollment.SetCommission(TestData.Usd(400));

        Assert.Throws<DomainException>(() => enrollment.Cancel("  ", Staff, TestData.Now));
        enrollment.Cancel(" الطالب غيّر رأيه ", Staff, TestData.Now);

        Assert.True(enrollment.IsCancelled);
        Assert.Equal("الطالب غيّر رأيه", enrollment.CancelReason);
        Assert.Equal(Staff, enrollment.CancelledById);
        Assert.Equal(TestData.Now, enrollment.CancelledAt);
        // Nothing on it changes, it isn't deleted (R01-04), and it isn't cancelled a second time.
        Assert.False(enrollment.CanBeDeleted);
        Assert.Throws<DomainException>(() => enrollment.Update(new University("Medipol", "Turkey"), new DateOnly(2026, 10, 1), null));
        Assert.Throws<DomainException>(() => enrollment.AddInstallment(TestData.Usd(500), new DateOnly(2026, 10, 1)));
        Assert.Throws<DomainException>(() => enrollment.ChangeInstallment(installment, TestData.Usd(900), new DateOnly(2026, 9, 15)));
        Assert.Throws<DomainException>(() => enrollment.RemoveInstallment(installment));
        Assert.Throws<DomainException>(() => enrollment.SetCommission(TestData.Usd(300)));
        Assert.Throws<DomainException>(() => enrollment.Cancel("مرة تانية", Staff, TestData.Now));
        Assert.Single(enrollment.Installments);

        // The unpaid share is the one thing still taken off it.
        enrollment.ClearCommission();
        Assert.Null(enrollment.Commission);
    }
}
