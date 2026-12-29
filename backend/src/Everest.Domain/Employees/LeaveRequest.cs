using Everest.Domain.Common;

namespace Everest.Domain.Employees;

/// <summary>
/// A request for time off. Pending while it goes up the chain (manager, deputy, CEO: R09-01); only the
/// CEO's approval makes it approved, so nothing counts as taken before that.
/// </summary>
public class LeaveRequest : Entity
{
    public Guid EmployeeId { get; private set; }

    public Employee Employee { get; private set; } = null!;

    public LeaveType Type { get; private set; }

    public DateOnly StartsOn { get; private set; }

    public DateOnly EndsOn { get; private set; }

    /// <summary>
    /// Working days between the dates, both included, counted with the company calendar when the request
    /// was made. Kept as is if the calendar changes later, so past balances don't move.
    /// </summary>
    public int WorkingDayCount { get; private set; }

    public string? Reason { get; private set; }

    public LeaveStatus Status { get; private set; } = LeaveStatus.Pending;

    /// <summary>Who the request waits for while pending; null once decided or cancelled.</summary>
    public LeaveStep? Step { get; private set; }

    public Guid? ManagerApprovedById { get; private set; }

    public DateTimeOffset? ManagerApprovedAt { get; private set; }

    public Guid? DeputyApprovedById { get; private set; }

    public DateTimeOffset? DeputyApprovedAt { get; private set; }

    public DateTimeOffset RequestedAt { get; private set; }

    /// <summary>Who asked: the employee themselves, or an admin recording it for them.</summary>
    public Guid? RequestedById { get; private set; }

    public Guid? ReviewedById { get; private set; }

    public DateTimeOffset? ReviewedAt { get; private set; }

    public string? ReviewNote { get; private set; }

    private LeaveRequest()
    {
    }

    internal LeaveRequest(
        Employee employee, LeaveType type, DateOnly startsOn, DateOnly endsOn, string? reason, Guid? requestedBy, DateTimeOffset at,
        WorkCalendar calendar, LeaveStep firstStep)
    {
        if (endsOn < startsOn)
        {
            throw new DomainException("The leave must end on or after its first day.", "endsOn");
        }

        if (endsOn.DayNumber - startsOn.DayNumber > 365)
        {
            throw new DomainException("A leave request can't be longer than a year.", "endsOn");
        }

        var days = calendar.Between(startsOn, endsOn);
        if (days == 0)
        {
            throw new DomainException("The dates don't include any working day.", "startsOn");
        }

        Employee = employee;
        EmployeeId = employee.Id;
        Type = type;
        StartsOn = startsOn;
        EndsOn = endsOn;
        WorkingDayCount = days;
        Reason = Guard.Optional(reason);
        RequestedById = requestedBy;
        RequestedAt = at;
        Step = firstStep;
    }

    /// <summary>Pending or approved: blocks other requests on the same days.</summary>
    public bool IsLive => Status is LeaveStatus.Pending or LeaveStatus.Approved;

    public bool Overlaps(DateOnly from, DateOnly to) => StartsOn <= to && from <= EndsOn;

    /// <summary>
    /// The part of this leave that falls in <paramref name="year"/>. Leave within one year uses the stored count;
    /// only leave spanning New Year is split, with <paramref name="calendar"/>.
    /// </summary>
    public int WorkingDaysIn(int year, WorkCalendar? calendar = null)
    {
        if (StartsOn.Year == year && EndsOn.Year == year)
        {
            return WorkingDayCount;
        }

        var from = StartsOn.Year < year ? new DateOnly(year, 1, 1) : StartsOn;
        var to = EndsOn.Year > year ? new DateOnly(year, 12, 31) : EndsOn;
        return from > to ? 0 : (calendar ?? WorkCalendar.Default).Between(from, to);
    }

    /// <summary>
    /// Whether <paramref name="reviewer"/> decides at the current step. The CEO may decide at any step; the
    /// deputy at theirs or in the manager's place; the manager only at theirs.
    /// </summary>
    public bool CanBeReviewedBy(LeaveReviewer reviewer) =>
        Status == LeaveStatus.Pending && reviewer switch
        {
            LeaveReviewer.Ceo => true,
            LeaveReviewer.Deputy => Step is LeaveStep.Manager or LeaveStep.Deputy,
            LeaveReviewer.Manager => Step == LeaveStep.Manager,
            _ => false,
        };

    /// <summary>
    /// Approves this step and passes the request up. Returns true when that was the final approval (the CEO's).
    /// </summary>
    public bool Approve(Guid reviewerId, LeaveReviewer reviewer, DateTimeOffset at, string? note = null)
    {
        EnsureReviewer(reviewer);
        switch (reviewer)
        {
            case LeaveReviewer.Manager:
                ManagerApprovedById = reviewerId;
                ManagerApprovedAt = at;
                Step = LeaveStep.Deputy;
                return false;
            case LeaveReviewer.Deputy:
                DeputyApprovedById = reviewerId;
                DeputyApprovedAt = at;
                Step = LeaveStep.Ceo;
                return false;
            default:
                Status = LeaveStatus.Approved;
                Step = null;
                ReviewedById = reviewerId;
                ReviewedAt = at;
                ReviewNote = Guard.Optional(note);
                return true;
        }
    }

    /// <summary>Any step can turn the request down, with a reason; that ends it.</summary>
    public void Reject(Guid reviewerId, LeaveReviewer reviewer, string note, DateTimeOffset at)
    {
        EnsureReviewer(reviewer);
        ReviewNote = Guard.Required(note, "Rejection reason");
        Status = LeaveStatus.Rejected;
        Step = null;
        ReviewedById = reviewerId;
        ReviewedAt = at;
    }

    /// <summary>A pending request can be withdrawn; an approved one only before it starts.</summary>
    public void Cancel(DateOnly today)
    {
        var cancellable = Status == LeaveStatus.Pending || (Status == LeaveStatus.Approved && StartsOn > today);
        if (!cancellable)
        {
            throw new DomainException("Only a pending request, or an approved one that hasn't started, can be cancelled.");
        }

        Status = LeaveStatus.Cancelled;
        Step = null;
    }

    private void EnsureReviewer(LeaveReviewer reviewer)
    {
        if (Status != LeaveStatus.Pending)
        {
            throw new DomainException("Only a pending request can be reviewed.");
        }

        if (!CanBeReviewedBy(reviewer))
        {
            throw new LeaveReviewerException();
        }
    }
}
