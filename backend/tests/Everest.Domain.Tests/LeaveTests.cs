using Everest.Domain.Common;
using Everest.Domain.Employees;

namespace Everest.Domain.Tests;

public class LeaveTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 18, 9, 0, 0, TimeSpan.Zero);
    private static readonly Guid Admin = Guid.NewGuid();

    private static Employee Sara() =>
        new("سارة الأحمد", "مسؤولة قبولات", Department.Admissions, "+90 555", new DateOnly(2025, 3, 1));

    // 2026-11-16 is a Monday.
    private static readonly DateOnly Monday = new(2026, 11, 16);

    [Fact]
    public void Counts_only_monday_to_friday()
    {
        Assert.Equal(5, WorkCalendar.Default.Between(Monday, Monday.AddDays(6))); // Mon..Sun
    }

    [Fact]
    public void Working_days_span_weekends_correctly()
    {
        Assert.Equal(3, WorkCalendar.Default.Between(Monday.AddDays(3), Monday.AddDays(7))); // Thu, Fri, (Sat, Sun), Mon
        Assert.Equal(0, WorkCalendar.Default.Between(Monday.AddDays(5), Monday.AddDays(6))); // Sat, Sun
        Assert.Equal(1, WorkCalendar.Default.Between(Monday, Monday));
    }

    [Fact]
    public void Request_records_working_days_and_starts_pending()
    {
        var request = Sara().RequestLeave(LeaveType.Annual, Monday, Monday.AddDays(1), "سفر", null, Now);
        Assert.Equal(2, request.WorkingDayCount);
        Assert.Equal(LeaveStatus.Pending, request.Status);
        Assert.Equal("سفر", request.Reason);
    }

    [Fact]
    public void Rejects_bad_dates()
    {
        var sara = Sara();
        Assert.Throws<DomainException>(() => sara.RequestLeave(LeaveType.Annual, Monday, Monday.AddDays(-1), null, null, Now));
        Assert.Throws<DomainException>(() => sara.RequestLeave(LeaveType.Annual, Monday.AddDays(5), Monday.AddDays(6), null, null, Now));
        Assert.Throws<DomainException>(() => sara.RequestLeave(LeaveType.Unpaid, Monday, Monday.AddDays(400), null, null, Now));
    }

    [Fact]
    public void Live_requests_cannot_overlap_but_rejected_or_cancelled_ones_free_the_days()
    {
        var sara = Sara();
        var first = sara.RequestLeave(LeaveType.Annual, Monday, Monday.AddDays(2), null, null, Now);
        Assert.Throws<LeaveOverlapException>(() => sara.RequestLeave(LeaveType.Sick, Monday.AddDays(2), Monday.AddDays(3), null, null, Now));

        first.Reject(Admin, LeaveReviewer.Ceo, "ضغط شغل", Now);
        var second = sara.RequestLeave(LeaveType.Annual, Monday.AddDays(1), Monday.AddDays(3), null, null, Now);
        second.Cancel(Monday);
        sara.RequestLeave(LeaveType.Annual, Monday.AddDays(1), Monday.AddDays(3), null, null, Now);
    }

    [Fact]
    public void Review_rules()
    {
        var request = Sara().RequestLeave(LeaveType.Annual, Monday, Monday, null, null, Now);
        Assert.Throws<DomainException>(() => request.Reject(Admin, LeaveReviewer.Ceo, " ", Now));
        request.Approve(Admin, LeaveReviewer.Ceo, Now);
        Assert.Equal(LeaveStatus.Approved, request.Status);
        Assert.Equal(Admin, request.ReviewedById);
        Assert.Throws<DomainException>(() => request.Approve(Admin, LeaveReviewer.Ceo, Now));
        Assert.Throws<DomainException>(() => request.Reject(Admin, LeaveReviewer.Ceo, "x", Now));
    }

    [Fact]
    public void Approved_leave_can_be_cancelled_only_before_it_starts()
    {
        var sara = Sara();
        var request = sara.RequestLeave(LeaveType.Annual, Monday.AddDays(7), Monday.AddDays(8), null, null, Now);
        request.Approve(Admin, LeaveReviewer.Ceo, Now);
        Assert.Throws<DomainException>(() => request.Cancel(Monday.AddDays(7)));
        request.Cancel(Monday);
        Assert.Equal(LeaveStatus.Cancelled, request.Status);
    }

    [Fact]
    public void Balance_counts_approved_annual_days_in_the_year_only()
    {
        var sara = Sara();
        sara.RequestLeave(LeaveType.Annual, Monday, Monday.AddDays(4), null, null, Now).Approve(Admin, LeaveReviewer.Ceo, Now);  // 5 days
        sara.RequestLeave(LeaveType.Sick, Monday.AddDays(7), Monday.AddDays(7), null, null, Now).Approve(Admin, LeaveReviewer.Ceo, Now); // not annual
        sara.RequestLeave(LeaveType.Annual, Monday.AddDays(14), Monday.AddDays(15), null, null, Now);         // pending, 2 days
        // Spans the new year: Wed 30 Dec 2026 .. Fri 1 Jan 2027 → 2 days in 2026, 1 in 2027.
        sara.RequestLeave(LeaveType.Annual, new DateOnly(2026, 12, 30), new DateOnly(2027, 1, 1), null, null, Now).Approve(Admin, LeaveReviewer.Ceo, Now);

        Assert.Equal(7, sara.AnnualLeaveTaken(2026));
        Assert.Equal(1, sara.AnnualLeaveTaken(2027));
        Assert.Equal(2, sara.AnnualLeavePending(2026));
        Assert.Equal(14 - 7, sara.AnnualLeaveRemaining(2026));
    }

    [Fact]
    public void Knows_who_is_away_on_a_day()
    {
        var sara = Sara();
        var pending = sara.RequestLeave(LeaveType.Annual, Monday, Monday.AddDays(1), null, null, Now);
        Assert.Null(sara.LeaveOn(Monday));
        pending.Approve(Admin, LeaveReviewer.Ceo, Now);
        Assert.Same(pending, sara.LeaveOn(Monday.AddDays(1)));
        Assert.Null(sara.LeaveOn(Monday.AddDays(2)));
    }

    [Fact]
    public void Employees_who_left_cannot_request_leave()
    {
        var sara = Sara();
        Assert.Throws<DomainException>(() => sara.MarkLeft(new DateOnly(2024, 1, 1)));
        sara.MarkLeft(new DateOnly(2026, 11, 30));
        Assert.Equal(EmployeeStatus.Left, sara.Status);
        Assert.Throws<DomainException>(() => sara.RequestLeave(LeaveType.Annual, Monday, Monday, null, null, Now));
        sara.Reinstate();
        Assert.Null(sara.LeftOn);
    }

    [Fact]
    public void Allowance_must_be_sensible()
    {
        var sara = Sara();
        Assert.Throws<DomainException>(() =>
            sara.Update(sara.FullName, sara.JobTitle, sara.Department, sara.Phone, null, sara.HiredOn, 61));
        sara.Update(sara.FullName, sara.JobTitle, sara.Department, sara.Phone, null, sara.HiredOn, 21);
        Assert.Equal(21, sara.AnnualLeaveDays);
    }

    [Fact]
    public void Over_balance_is_how_far_annual_leave_goes_past_what_is_left()
    {
        var sara = Sara();
        sara.Update(sara.FullName, sara.JobTitle, sara.Department, sara.Phone, sara.Email, sara.HiredOn, annualLeaveDays: 5);
        sara.RequestLeave(LeaveType.Annual, Monday.AddDays(-14), Monday.AddDays(-12), null, null, Now).Approve(Admin, LeaveReviewer.Ceo, Now); // 3 days

        var fits = sara.RequestLeave(LeaveType.Annual, Monday, Monday.AddDays(1), null, null, Now);           // 2 of 2 left
        var over = sara.RequestLeave(LeaveType.Annual, Monday.AddDays(7), Monday.AddDays(11), null, null, Now); // 5 of 2 left
        var sick = sara.RequestLeave(LeaveType.Sick, Monday.AddDays(14), Monday.AddDays(18), null, null, Now);

        Assert.Equal(0, sara.AnnualLeaveOverBy(fits));
        Assert.Equal(3, sara.AnnualLeaveOverBy(over));
        Assert.Equal(0, sara.AnnualLeaveOverBy(sick)); // only annual leave has an allowance
    }
}
