using Everest.Domain.Common;
using Everest.Domain.Students;
using Everest.Domain.Universities;

namespace Everest.Domain.Tests;

public class CommissionTests
{
    [Fact]
    public void Is_owed_to_the_students_agent_and_starts_due()
    {
        var agent = TestData.Agent();
        var commission = TestData.Enrollment(agent).SetCommission(TestData.Usd(450));
        Assert.Equal(agent.Id, commission.AgentId);
        Assert.Equal(CommissionStatus.Due, commission.Status);
    }

    [Fact]
    public void Setting_it_again_updates_the_same_commission()
    {
        var enrollment = TestData.Enrollment();
        var first = enrollment.SetCommission(TestData.Usd(400));
        var second = enrollment.SetCommission(TestData.Usd(450));
        Assert.Same(first, second);
        Assert.Equal(TestData.Usd(450), second.Amount);
    }

    [Fact]
    public void Paid_commission_cannot_be_changed_or_paid_twice()
    {
        var enrollment = TestData.Enrollment();
        var commission = enrollment.SetCommission(TestData.Usd(400));
        commission.MarkPaid(new DateOnly(2026, 9, 1));

        Assert.Equal(CommissionStatus.Paid, commission.Status);
        Assert.Throws<DomainException>(() => commission.MarkPaid(new DateOnly(2026, 9, 2)));
        Assert.Throws<DomainException>(() => enrollment.SetCommission(TestData.Usd(500)));
    }

    [Fact]
    public void No_commission_for_a_student_without_an_agent()
    {
        var student = new Student("طالب مباشر");
        var enrollment = new Enrollment(student, new University("Medipol", "Turkey"), new DateOnly(2026, 9, 1));
        Assert.Throws<DomainException>(() => enrollment.SetCommission(TestData.Usd(300)));
    }
}
