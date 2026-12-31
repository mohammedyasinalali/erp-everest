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

    [Fact]
    public void The_share_goes_through_four_hands_and_nobody_approves_their_own()
    {
        var owner = Guid.NewGuid();
        var finance = Guid.NewGuid();
        var ceo = Guid.NewGuid();
        var at = new DateTimeOffset(2026, 12, 15, 10, 0, 0, TimeSpan.FromHours(3));
        var agent = TestData.Agent();
        var enrollment = TestData.Enrollment(agent);

        var share = enrollment.EnterShare(agent.Id, TestData.Usd(500), owner, at);
        Assert.Equal(CommissionStatus.Entered, share.Status);
        Assert.Throws<DomainException>(() => share.Approve(owner, at, awaitingCertificate: false));
        Assert.Throws<DomainException>(() => share.RequestPayout(finance, at));
        Assert.Throws<DomainException>(() => share.MarkPaid(new DateOnly(2026, 12, 15)));

        share.Approve(finance, at, awaitingCertificate: false);
        Assert.Equal((CommissionStatus.Due, finance), (share.Status, share.ApprovedById!.Value));

        // A correction after approval goes back to accounting.
        enrollment.EnterShare(agent.Id, TestData.Usd(450), owner, at);
        Assert.Equal((CommissionStatus.Entered, (Guid?)null), (share.Status, share.ApprovedById));
        share.Approve(finance, at, awaitingCertificate: false);

        Assert.Throws<DomainException>(() => share.ApprovePayout(ceo, at, new DateOnly(2026, 12, 15)));
        share.RequestPayout(finance, at);
        Assert.Throws<DomainException>(() => enrollment.EnterShare(agent.Id, TestData.Usd(400), owner, at));
        Assert.Throws<DomainException>(() => enrollment.ClearCommission());
        Assert.False(enrollment.CanBeDeleted);

        share.ApprovePayout(ceo, at, new DateOnly(2026, 12, 15));
        Assert.Equal((CommissionStatus.Paid, 450m, ceo), (share.Status, share.Amount.Amount, share.PayoutApprovedById!.Value));
    }

    [Fact]
    public void A_payout_request_is_taken_back_only_while_it_waits()
    {
        var finance = Guid.NewGuid();
        var at = new DateTimeOffset(2026, 12, 15, 10, 0, 0, TimeSpan.FromHours(3));
        var agent = TestData.Agent();
        var enrollment = TestData.Enrollment(agent);
        var share = enrollment.EnterShare(agent.Id, TestData.Usd(500), Guid.NewGuid(), at);
        share.Approve(finance, at, awaitingCertificate: false);
        Assert.Throws<DomainException>(share.WithdrawPayoutRequest);

        share.RequestPayout(finance, at);
        share.WithdrawPayoutRequest();
        Assert.Equal((CommissionStatus.Due, (Guid?)null, (DateTimeOffset?)null), (share.Status, share.PayoutRequestedById, share.PayoutRequestedAt));
        // Owed again: it can be corrected, and nothing is left for the CEO to approve.
        Assert.Throws<DomainException>(() => share.ApprovePayout(Guid.NewGuid(), at, new DateOnly(2026, 12, 15)));
        enrollment.EnterShare(agent.Id, TestData.Usd(450), Guid.NewGuid(), at);

        share.Approve(finance, at, awaitingCertificate: false);
        share.RequestPayout(finance, at);
        share.ApprovePayout(Guid.NewGuid(), at, new DateOnly(2026, 12, 15));
        Assert.Throws<DomainException>(share.WithdrawPayoutRequest);
    }

    [Fact]
    public void A_new_share_is_for_the_agent_the_registration_came_through()
    {
        var at = new DateTimeOffset(2026, 12, 15, 10, 0, 0, TimeSpan.FromHours(3));
        var onFile = TestData.Agent();
        var winner = TestData.Agent();
        var enrollment = TestData.Enrollment(onFile);

        // Nobody brought it: no share, whoever is on the student's file.
        Assert.Throws<DomainException>(() => enrollment.EnterShare(null, TestData.Usd(500), Guid.NewGuid(), at));
        // A settled dispute gave the application to another agent than the student's (R03-03).
        var share = enrollment.EnterShare(winner.Id, TestData.Usd(500), Guid.NewGuid(), at);
        Assert.Equal(winner.Id, share.AgentId);
        // Once recorded it stays with that agent, whoever is named when it's corrected.
        Assert.Equal(winner.Id, enrollment.EnterShare(onFile.Id, TestData.Usd(450), Guid.NewGuid(), at).AgentId);
    }
}
