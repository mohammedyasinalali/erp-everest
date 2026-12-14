using Everest.Domain.Agents;
using Everest.Domain.Common;
using Everest.Domain.Students;

namespace Everest.Domain.Tests;

/// <summary>An agent account's owner, its transfers and the periods kept (owner spec R03-04).</summary>
public class AgentOwnerTests
{
    private static readonly Guid Sara = Guid.NewGuid();
    private static readonly Guid Omar = Guid.NewGuid();
    private static readonly Guid Deputy = Guid.NewGuid();

    private static Agent Owned()
    {
        var agent = TestData.Agent();
        agent.SetFirstOwner(Sara, Sara, TestData.Now.AddMonths(-6));
        return agent;
    }

    [Fact]
    public void A_transfer_waits_for_review_and_then_keeps_both_periods()
    {
        var agent = Owned();
        var transfer = agent.RequestTransfer(Omar, "سارة انتقلت للمبيعات", 2027, Sara, TestData.Now);

        Assert.Equal(AgentTransferStatus.Pending, transfer.Status);
        Assert.Equal(Sara, agent.OwnerId);

        agent.ApproveTransfer(transfer, Deputy, TestData.Now.AddDays(1), "موافق");

        Assert.Equal(Omar, agent.OwnerId);
        Assert.Equal(AgentTransferStatus.Approved, transfer.Status);
        var periods = agent.Owners.OrderBy(o => o.StartedAt).ToList();
        Assert.Equal(2, periods.Count);
        Assert.Equal(Sara, periods[0].OwnerId);
        Assert.Equal(TestData.Now.AddDays(1), periods[0].EndedAt);
        Assert.Equal(Omar, periods[1].OwnerId);
        Assert.Null(periods[1].EndedAt);
        Assert.Equal("سارة انتقلت للمبيعات", periods[1].Reason);
        Assert.Equal(2027, periods[1].AppliesFromYear);
        Assert.Equal(Deputy, periods[1].ApprovedById);
    }

    [Fact]
    public void A_rejected_transfer_changes_nothing_and_cant_be_reviewed_twice()
    {
        var agent = Owned();
        var transfer = agent.RequestTransfer(Omar, "طلب", 2026, Sara, TestData.Now);

        Agent.RejectTransfer(transfer, Deputy, TestData.Now, "لا");

        Assert.Equal(Sara, agent.OwnerId);
        Assert.Single(agent.Owners);
        Assert.Throws<DomainException>(() => agent.ApproveTransfer(transfer, Deputy, TestData.Now));
    }

    [Fact]
    public void A_transfer_needs_a_reason_and_another_owner()
    {
        var agent = Owned();
        Assert.Throws<DomainException>(() => agent.RequestTransfer(Omar, "  ", 2026, Sara, TestData.Now));
        Assert.Throws<DomainException>(() => agent.RequestTransfer(Sara, "نفس الشخص", 2026, Sara, TestData.Now));
        Assert.Throws<DomainException>(() => agent.RequestTransfer(Omar, "بعيد", 2030, Sara, TestData.Now));
    }

    [Fact]
    public void A_stale_transfer_is_refused_once_the_owner_changed()
    {
        var agent = Owned();
        var first = agent.RequestTransfer(Omar, "أول", 2026, Sara, TestData.Now);
        var stale = agent.RequestTransfer(Deputy, "تاني", 2026, Sara, TestData.Now);
        agent.ApproveTransfer(first, Deputy, TestData.Now);

        Assert.Throws<DomainException>(() => agent.ApproveTransfer(stale, Deputy, TestData.Now));
    }

    [Fact]
    public void The_first_payment_fixes_whose_book_the_student_is_in()
    {
        var enrollment = TestData.Enrollment();

        enrollment.CreditOwnerOnce(Sara, TestData.Now);
        enrollment.CreditOwnerOnce(Omar, TestData.Now.AddDays(30));

        Assert.Equal(Sara, enrollment.CreditedOwnerId);
        Assert.Equal(TestData.Now, enrollment.CreditedAt);
    }

    [Fact]
    public void A_commission_waiting_for_the_certificate_becomes_due_only_then()
    {
        var commission = TestData.Enrollment(TestData.Agent()).SetCommission(TestData.Usd(500), awaitingCertificate: true);

        Assert.Equal(CommissionStatus.AwaitingCertificate, commission.Status);
        Assert.Throws<DomainException>(() => commission.MarkPaid(new DateOnly(2026, 12, 1)));

        commission.BecomeDue();
        Assert.Equal(CommissionStatus.Due, commission.Status);
    }
}
