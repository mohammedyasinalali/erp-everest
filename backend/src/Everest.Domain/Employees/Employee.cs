using Everest.Domain.Common;

namespace Everest.Domain.Employees;

/// <summary>A company employee (HR record). May be linked to a login account (Admin or Staff).</summary>
public class Employee : Entity
{
    public const int DefaultAnnualLeaveDays = 14;

    private readonly List<LeaveRequest> _leaveRequests = [];

    public string FullName { get; private set; } = null!;

    public string JobTitle { get; private set; } = null!;

    public Department Department { get; private set; }

    public string Phone { get; private set; } = null!;

    public string? Email { get; private set; }

    public DateOnly HiredOn { get; private set; }

    /// <summary>Paid annual leave per calendar year, in working days.</summary>
    public int AnnualLeaveDays { get; private set; } = DefaultAnnualLeaveDays;

    public EmployeeStatus Status { get; private set; } = EmployeeStatus.Active;

    public DateOnly? LeftOn { get; private set; }

    public string? Notes { get; set; }

    /// <summary>The login account of this employee, if they have one.</summary>
    public Guid? UserId { get; private set; }

    /// <summary>The company account of this employee's direct manager: the first step for their leave (R09-01).</summary>
    public Guid? ManagerId { get; private set; }

    public IReadOnlyCollection<LeaveRequest> LeaveRequests => _leaveRequests;

    private Employee()
    {
    }

    public Employee(string fullName, string jobTitle, Department department, string phone, DateOnly hiredOn, string? email = null)
    {
        Update(fullName, jobTitle, department, phone, email, hiredOn, DefaultAnnualLeaveDays);
    }

    public void Update(
        string fullName, string jobTitle, Department department, string phone, string? email, DateOnly hiredOn, int annualLeaveDays)
    {
        if (annualLeaveDays is < 0 or > 60)
        {
            throw new DomainException("Annual leave must be between 0 and 60 days.", "annualLeaveDays");
        }

        if (LeftOn is { } left && left < hiredOn)
        {
            throw new DomainException("The hire date must be before the leaving date.", "hiredOn");
        }

        FullName = Guard.Required(fullName, nameof(FullName));
        JobTitle = Guard.Required(jobTitle, nameof(JobTitle));
        Department = department;
        Phone = Guard.Required(phone, nameof(Phone));
        Email = Guard.Optional(email);
        HiredOn = hiredOn;
        AnnualLeaveDays = annualLeaveDays;
    }

    public void LinkUser(Guid? userId) => UserId = userId;

    public void SetManager(Guid? managerId)
    {
        if (managerId is not null && managerId == UserId)
        {
            throw new DomainException("An employee can't be their own manager.", "managerId");
        }

        ManagerId = managerId;
    }

    public void MarkLeft(DateOnly leftOn)
    {
        if (leftOn < HiredOn)
        {
            throw new DomainException("The leaving date can't be before the hire date.", "leftOn");
        }

        Status = EmployeeStatus.Left;
        LeftOn = leftOn;
    }

    public void Reinstate()
    {
        Status = EmployeeStatus.Active;
        LeftOn = null;
    }

    /// <summary>
    /// Asks for leave. Needs <see cref="LeaveRequests"/> loaded: it may not overlap another pending or
    /// approved request (the database enforces this too).
    /// </summary>
    public LeaveRequest RequestLeave(
        LeaveType type, DateOnly startsOn, DateOnly endsOn, string? reason, Guid? requestedBy, DateTimeOffset at,
        WorkCalendar? calendar = null, LeaveStep firstStep = LeaveStep.Manager)
    {
        if (Status == EmployeeStatus.Left)
        {
            throw new DomainException("This employee has left the company.");
        }

        var request = new LeaveRequest(this, type, startsOn, endsOn, reason, requestedBy, at, calendar ?? WorkCalendar.Default, firstStep);
        if (_leaveRequests.Any(r => r.IsLive && r.Overlaps(startsOn, endsOn)))
        {
            throw new LeaveOverlapException();
        }

        _leaveRequests.Add(request);
        return request;
    }

    /// <summary>Approved annual-leave working days that fall in <paramref name="year"/>.</summary>
    public int AnnualLeaveTaken(int year, WorkCalendar? calendar = null) =>
        _leaveRequests
            .Where(r => r.Status == LeaveStatus.Approved && r.Type == LeaveType.Annual)
            .Sum(r => r.WorkingDaysIn(year, calendar));

    /// <summary>Annual leave days still pending approval in <paramref name="year"/>.</summary>
    public int AnnualLeavePending(int year, WorkCalendar? calendar = null) =>
        _leaveRequests
            .Where(r => r.Status == LeaveStatus.Pending && r.Type == LeaveType.Annual)
            .Sum(r => r.WorkingDaysIn(year, calendar));

    public int AnnualLeaveRemaining(int year, WorkCalendar? calendar = null) => AnnualLeaveDays - AnnualLeaveTaken(year, calendar);

    /// <summary>
    /// Working days a pending annual-leave request goes past what is left of the allowance in the year it starts
    /// (approved leave only); 0 when it fits. Requests over the balance are allowed: admins are warned and decide.
    /// </summary>
    public int AnnualLeaveOverBy(LeaveRequest request, WorkCalendar? calendar = null) =>
        request.Type != LeaveType.Annual
            ? 0
            : Math.Max(0, request.WorkingDaysIn(request.StartsOn.Year, calendar) - AnnualLeaveRemaining(request.StartsOn.Year, calendar));

    // ── Salary (admins only see it) ──────────────────────────────────────────

    /// <summary>Monthly salary amount; null when not recorded.</summary>
    public decimal? SalaryAmount { get; private set; }

    public Currency? SalaryCurrency { get; private set; }

    public Money? MonthlySalary => SalaryAmount is { } amount && SalaryCurrency is { } currency ? new Money(amount, currency) : null;

    public void SetSalary(Money? salary)
    {
        if (salary is not null && salary.Amount == 0)
        {
            throw new DomainException("Salary must be greater than zero.", "monthlySalary");
        }

        SalaryAmount = salary?.Amount;
        SalaryCurrency = salary?.Currency;
    }

    public LeaveRequest? LeaveOn(DateOnly day) =>
        _leaveRequests.FirstOrDefault(r => r.Status == LeaveStatus.Approved && r.Overlaps(day, day));
}
