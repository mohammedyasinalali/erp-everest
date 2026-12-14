using Everest.Domain.Common;
using Everest.Domain.Employees;

namespace Everest.Domain.Tests;

public class WorkCalendarTests
{
    // 2026-11-16 is a Monday.
    private static readonly DateOnly Monday = new(2026, 11, 16);
    private static readonly DateTimeOffset Now = new(2026, 11, 16, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Holidays_and_custom_weekends_are_not_working_days()
    {
        // Friday + Saturday off, and Tuesday is a holiday.
        var calendar = new WorkCalendar([DayOfWeek.Friday, DayOfWeek.Saturday], [Monday.AddDays(1)]);
        Assert.Equal(4, calendar.Between(Monday, Monday.AddDays(6))); // Mon, Wed, Thu, Sun
        Assert.False(calendar.IsWorkingDay(Monday.AddDays(1)));
        Assert.True(calendar.IsWorkingDay(Monday.AddDays(6))); // Sunday
    }

    [Fact]
    public void Leave_is_counted_with_the_calendar_and_keeps_its_count_afterwards()
    {
        var employee = new Employee("سارة", "قبولات", Department.Admissions, "+90", new DateOnly(2025, 1, 1));
        var withHoliday = new WorkCalendar([DayOfWeek.Saturday, DayOfWeek.Sunday], [Monday.AddDays(2)]);
        var request = employee.RequestLeave(LeaveType.Annual, Monday, Monday.AddDays(4), null, null, Now, withHoliday);
        request.Approve(Guid.NewGuid(), LeaveReviewer.Ceo, Now);

        Assert.Equal(4, request.WorkingDayCount);
        // The calendar changing later (holiday removed) doesn't move what was already counted.
        Assert.Equal(4, employee.AnnualLeaveTaken(2026, WorkCalendar.Default));
        // Asking for only the holiday itself has no working day in it.
        var other = new Employee("عمر", "وكلاء", Department.Agents, "+90", new DateOnly(2025, 1, 1));
        Assert.Throws<DomainException>(() =>
            other.RequestLeave(LeaveType.Annual, Monday.AddDays(2), Monday.AddDays(2), null, null, Now, withHoliday));
    }

    [Fact]
    public void A_week_needs_at_least_one_working_day()
    {
        var week = new WorkWeek();
        Assert.Equal([DayOfWeek.Saturday, DayOfWeek.Sunday], week.WeekendDays);
        Assert.Throws<DomainException>(() => week.SetWeekend(Enum.GetValues<DayOfWeek>()));
        week.SetWeekend([DayOfWeek.Saturday, DayOfWeek.Friday, DayOfWeek.Friday]);
        Assert.Equal([DayOfWeek.Friday, DayOfWeek.Saturday], week.WeekendDays);
        week.SetWeekend([]);
        Assert.Empty(week.WeekendDays);
    }

    [Fact]
    public void Holiday_dates_are_checked()
    {
        Assert.Throws<DomainException>(() => new PublicHoliday("x", Monday, Monday.AddDays(-1)));
        Assert.Throws<DomainException>(() => new PublicHoliday("x", Monday, Monday.AddDays(31)));
        Assert.Throws<DomainException>(() => new PublicHoliday(" ", Monday, Monday));
        Assert.Equal(3, new PublicHoliday("عيد الفطر", Monday, Monday.AddDays(2)).Days().Count());
    }

    [Fact]
    public void Salary_is_optional_but_positive()
    {
        var employee = new Employee("سارة", "قبولات", Department.Admissions, "+90", new DateOnly(2025, 1, 1));
        Assert.Null(employee.MonthlySalary);
        employee.SetSalary(new Money(45000, Currency.TRY));
        Assert.Equal(new Money(45000, Currency.TRY), employee.MonthlySalary);
        Assert.Throws<DomainException>(() => employee.SetSalary(new Money(0, Currency.USD)));
        employee.SetSalary(null);
        Assert.Null(employee.SalaryAmount);
        Assert.Null(employee.SalaryCurrency);
    }
}
