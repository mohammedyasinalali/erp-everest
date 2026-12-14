using Everest.Domain.Common;
using Everest.Domain.Employees;

namespace Everest.Domain.Tests;

/// <summary>R09-01: leave goes from the employee to their manager, then the deputy, then the CEO.</summary>
public class LeaveChainTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 18, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Monday = new(2026, 11, 23);
    private static readonly Guid Manager = Guid.NewGuid();
    private static readonly Guid Deputy = Guid.NewGuid();
    private static readonly Guid Ceo = Guid.NewGuid();

    private static Employee Sara() =>
        new("سارة الأحمد", "مسؤولة قبولات", Department.Admissions, "+90 555", new DateOnly(2025, 3, 1));

    [Fact]
    public void Each_step_passes_the_request_up_and_only_the_ceo_approves_it()
    {
        var sara = Sara();
        var request = sara.RequestLeave(LeaveType.Annual, Monday, Monday.AddDays(1), null, null, Now, firstStep: LeaveStep.Manager);
        Assert.Equal(LeaveStep.Manager, request.Step);

        Assert.False(request.Approve(Manager, LeaveReviewer.Manager, Now));
        Assert.Equal(LeaveStep.Deputy, request.Step);
        Assert.Equal(LeaveStatus.Pending, request.Status);
        Assert.Throws<LeaveReviewerException>(() => request.Approve(Manager, LeaveReviewer.Manager, Now));

        // No effect on the balance before the CEO's approval.
        Assert.Equal(0, sara.AnnualLeaveTaken(2026));
        Assert.False(request.Approve(Deputy, LeaveReviewer.Deputy, Now));
        Assert.Equal(LeaveStep.Ceo, request.Step);
        Assert.Throws<LeaveReviewerException>(() => request.Approve(Deputy, LeaveReviewer.Deputy, Now));
        Assert.Equal(0, sara.AnnualLeaveTaken(2026));

        Assert.True(request.Approve(Ceo, LeaveReviewer.Ceo, Now, "تمام"));
        Assert.Equal(LeaveStatus.Approved, request.Status);
        Assert.Null(request.Step);
        Assert.Equal(Manager, request.ManagerApprovedById);
        Assert.Equal(Deputy, request.DeputyApprovedById);
        Assert.Equal(Ceo, request.ReviewedById);
        Assert.Equal(2, sara.AnnualLeaveTaken(2026));
    }

    [Fact]
    public void The_deputy_can_cover_the_managers_step_and_the_ceo_any_step()
    {
        var byDeputy = Sara().RequestLeave(LeaveType.Annual, Monday, Monday, null, null, Now, firstStep: LeaveStep.Manager);
        Assert.False(byDeputy.Approve(Deputy, LeaveReviewer.Deputy, Now));
        Assert.Equal(LeaveStep.Ceo, byDeputy.Step);
        Assert.Null(byDeputy.ManagerApprovedById);

        var byCeo = Sara().RequestLeave(LeaveType.Annual, Monday, Monday, null, null, Now, firstStep: LeaveStep.Manager);
        Assert.True(byCeo.Approve(Ceo, LeaveReviewer.Ceo, Now));
        Assert.Equal(LeaveStatus.Approved, byCeo.Status);

        // A manager can't act once the request is past their step.
        var atCeo = Sara().RequestLeave(LeaveType.Annual, Monday, Monday, null, null, Now, firstStep: LeaveStep.Ceo);
        Assert.False(atCeo.CanBeReviewedBy(LeaveReviewer.Manager));
        Assert.False(atCeo.CanBeReviewedBy(LeaveReviewer.Deputy));
        Assert.Throws<LeaveReviewerException>(() => atCeo.Reject(Deputy, LeaveReviewer.Deputy, "لا", Now));
    }

    [Fact]
    public void Any_step_can_turn_it_down_with_a_reason_and_that_ends_it()
    {
        var request = Sara().RequestLeave(LeaveType.Annual, Monday, Monday, null, null, Now, firstStep: LeaveStep.Manager);
        Assert.Throws<DomainException>(() => request.Reject(Manager, LeaveReviewer.Manager, " ", Now));
        request.Reject(Manager, LeaveReviewer.Manager, "ضغط شغل", Now);

        Assert.Equal(LeaveStatus.Rejected, request.Status);
        Assert.Null(request.Step);
        Assert.Equal("ضغط شغل", request.ReviewNote);
        Assert.Throws<DomainException>(() => request.Approve(Ceo, LeaveReviewer.Ceo, Now));
    }

    [Fact]
    public void An_employee_cannot_be_their_own_manager()
    {
        var sara = Sara();
        var account = Guid.NewGuid();
        sara.LinkUser(account);
        Assert.Throws<DomainException>(() => sara.SetManager(account));
        sara.SetManager(Manager);
        Assert.Equal(Manager, sara.ManagerId);
    }
}
