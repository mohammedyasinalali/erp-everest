using Everest.Domain.Common;
using Everest.Domain.Employees;

namespace Everest.Domain.Tests;

/// <summary>R09-01: shifts with their dates, attendance against the shift of the day, and decisions.</summary>
public class AttendanceTests
{
    // A Monday.
    private static readonly DateOnly Monday = new(2026, 11, 16);
    private static readonly Guid Manager = Guid.NewGuid();
    private static readonly WorkCalendar Calendar = new([DayOfWeek.Saturday, DayOfWeek.Sunday], [new DateOnly(2026, 11, 19)]);

    private static DateTime At(DateOnly day, int hour, int minute = 0) => day.ToDateTime(new TimeOnly(hour, minute));

    private static WorkSchedule Schedule(Guid employeeId, DateOnly from, int startHour, int endHour, int breakMinutes = 60) =>
        new(employeeId, from,
            new[] { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday }
                .Select(d => new ShiftDay(d, new TimeOnly(startHour, 0), new TimeOnly(endHour, 0))),
            breakMinutes, Manager, from);

    private static Employee Someone() => new("موظف", "قبول", Department.Admissions, "1", new DateOnly(2026, 1, 1));

    [Fact]
    public void A_new_schedule_leaves_the_days_before_it_as_they_were()
    {
        var employee = Someone();
        var first = Schedule(employee.Id, Monday, 9, 18);
        var second = Schedule(employee.Id, Monday.AddDays(2), 12, 21);
        var record = new AttendanceDay(employee.Id, Monday, first, At(Monday, 9, 20));
        record.CheckOut(At(Monday, 18));

        var lines = AttendanceSheet.Build(
            employee, [first, second], [record], [], Calendar, Monday, Monday.AddDays(2), At(Monday.AddDays(2), 13));

        Assert.Equal(new TimeOnly(9, 0), lines[0].Shift!.StartsAt);
        Assert.Equal(20, lines[0].Record!.LateMinutes);
        Assert.Equal(AttendanceState.Absent, lines[1].State);
        Assert.Equal(new TimeOnly(9, 0), lines[1].Shift!.StartsAt);
        Assert.Equal(AttendanceState.Expected, lines[2].State);
        Assert.Equal(new TimeOnly(12, 0), lines[2].Shift!.StartsAt);
        Assert.Equal("effectiveFrom", Assert.Throws<DomainException>(
            () => first.Change(first.Days, 0, Manager, Monday.AddDays(1))).Field);
    }

    [Fact]
    public void The_record_keeps_its_shift_when_the_schedule_of_that_day_changes()
    {
        var schedule = Schedule(Guid.NewGuid(), Monday, 9, 18);
        var record = new AttendanceDay(schedule.EmployeeId, Monday, schedule, At(Monday, 9, 30));
        schedule.Change([new ShiftDay(DayOfWeek.Monday, new TimeOnly(12, 0), new TimeOnly(20, 0))], 30, Manager, Monday);

        Assert.Equal(30, record.LateMinutes);
        Assert.Equal(new TimeOnly(9, 0), record.ShiftStartsAt);
    }

    [Fact]
    public void Times_give_lateness_early_leave_breaks_and_overtime()
    {
        var schedule = Schedule(Guid.NewGuid(), Monday, 9, 18);
        var record = new AttendanceDay(schedule.EmployeeId, Monday, schedule, At(Monday, 9, 10).AddSeconds(50));
        record.StartBreak(At(Monday, 13));
        Assert.Throws<DomainException>(() => record.StartBreak(At(Monday, 13, 5)));
        record.EndBreak(At(Monday, 13, 40));
        // Leaving in the middle of a break ends it.
        record.StartBreak(At(Monday, 16));
        record.CheckOut(At(Monday, 16, 30));

        Assert.Equal(10, record.LateMinutes);
        Assert.Equal(90, record.EarlyMinutes);
        Assert.Equal(70, record.BreakMinutes);
        Assert.Equal(0, record.OvertimeMinutes);
        Assert.Equal(370, record.WorkedMinutes);
        Assert.Throws<DomainException>(() => record.CheckOut(At(Monday, 17)));

        var late = new AttendanceDay(schedule.EmployeeId, Monday, schedule, At(Monday, 8, 50));
        late.CheckOut(At(Monday, 19, 15));
        Assert.Equal((0, 0, 75), (late.LateMinutes, late.EarlyMinutes, late.OvertimeMinutes));

        // Nothing was expected on a day with no shift: all of it is extra.
        var saturday = Monday.AddDays(5);
        var extra = new AttendanceDay(schedule.EmployeeId, saturday, schedule, At(saturday, 10));
        extra.CheckOut(At(saturday, 12));
        Assert.Equal((0, 120), (extra.LateMinutes, extra.OvertimeMinutes));
    }

    [Fact]
    public void A_shift_past_midnight_belongs_to_the_day_it_starts()
    {
        var night = new WorkSchedule(
            Guid.NewGuid(), Monday, [new ShiftDay(DayOfWeek.Monday, new TimeOnly(18, 0), new TimeOnly(2, 0))], 0, Manager, Monday);
        var tuesday = Monday.AddDays(1);

        Assert.Equal(Monday, AttendanceSheet.DayFor([night], [], At(tuesday, 0, 30)));
        Assert.Equal(tuesday, AttendanceSheet.DayFor([night], [], At(tuesday, 3)));

        var record = new AttendanceDay(night.EmployeeId, Monday, night, At(Monday, 18));
        Assert.Equal(tuesday, AttendanceSheet.DayFor([night], [record], At(tuesday, 0, 30)));
        Assert.True(record.IsOpenAt(At(tuesday, 5)));
        Assert.False(record.IsOpenAt(At(tuesday, 7)));
        record.CheckOut(At(tuesday, 2, 15));
        Assert.Equal((0, 0, 15), (record.LateMinutes, record.EarlyMinutes, record.OvertimeMinutes));
    }

    [Fact]
    public void Leave_holidays_days_off_and_days_before_hiring_are_no_absence()
    {
        var employee = new Employee("موظف", "قبول", Department.Admissions, "1", Monday);
        var schedule = Schedule(employee.Id, Monday, 9, 18);
        employee.RequestLeave(LeaveType.Sick, Monday, Monday, null, null, DateTimeOffset.UnixEpoch, Calendar, LeaveStep.Ceo)
            .Approve(Manager, LeaveReviewer.Ceo, DateTimeOffset.UnixEpoch);

        var lines = AttendanceSheet.Build(
            employee, [schedule], [], [], Calendar, Monday.AddDays(-3), Monday.AddDays(5), At(Monday.AddDays(5), 20));

        Assert.Equal(
            [AttendanceState.OnLeave, AttendanceState.Absent, AttendanceState.Absent, AttendanceState.Holiday, AttendanceState.Absent, AttendanceState.Off],
            lines.Select(l => l.State));
    }

    [Fact]
    public void Lateness_stays_for_review_until_decided()
    {
        var employee = Someone();
        var schedule = Schedule(employee.Id, Monday, 9, 18);
        var record = new AttendanceDay(employee.Id, Monday, schedule, At(Monday, 10));
        record.CheckOut(At(Monday, 18));
        var request = new AttendanceRequest(employee.Id, Monday, AttendanceMatter.Late, "زحمة");
        AttendanceLine Line() => AttendanceSheet.Build(employee, [schedule], [record], [request], Calendar, Monday, Monday, At(Monday, 19)).Single();

        Assert.Equal([AttendanceMatter.Late], Line().Undecided);
        Assert.Equal("note", Assert.Throws<DomainException>(() => request.Decide(false, Manager, DateTimeOffset.UnixEpoch, " ")).Field);
        request.Decide(true, Manager, DateTimeOffset.UnixEpoch, null);
        Assert.Empty(Line().Undecided);
        Assert.False(Line().NeedsReview);
        Assert.Throws<DomainException>(() => request.Decide(false, Manager, DateTimeOffset.UnixEpoch, "x"));
        // A manager deciding on their own doesn't have to explain.
        AttendanceRequest.WithoutExcuse(employee.Id, Monday, AttendanceMatter.Late).Decide(false, Manager, DateTimeOffset.UnixEpoch, null);
    }

    [Fact]
    public void Forgetting_to_check_out_shows_the_next_day()
    {
        var employee = Someone();
        var schedule = Schedule(employee.Id, Monday, 9, 18);
        var record = new AttendanceDay(employee.Id, Monday, schedule, At(Monday, 9));
        AttendanceLine Line(DateTime now) => AttendanceSheet.Build(employee, [schedule], [record], [], Calendar, Monday, Monday, now).Single();

        Assert.False(Line(At(Monday, 23)).MissingCheckOut);
        Assert.True(Line(At(Monday.AddDays(1), 9)).MissingCheckOut);
        Assert.True(Line(At(Monday.AddDays(1), 9)).NeedsReview);
    }

    [Theory]
    [InlineData(-1, 18, 0, "checkedInAt")]
    [InlineData(20, 21, 0, "checkedInAt")]
    [InlineData(9, 8, 0, "checkedOutAt")]
    [InlineData(9, 20, 0, "checkedOutAt")]
    [InlineData(9, 10, 60, "breakMinutes")]
    public void Times_by_hand_must_make_sense(int inHour, int outHour, int breakMinutes, string field)
    {
        var broken = Assert.Throws<DomainException>(() => AttendanceDay.ByHand(
            Guid.NewGuid(), Monday, null, At(Monday, 0).AddHours(inHour), At(Monday, outHour), breakMinutes, "نسي", Manager, At(Monday, 19)));
        Assert.Equal(field, broken.Field);
    }

    [Fact]
    public void Shifts_must_make_sense()
    {
        ShiftDay Day(int start, int end) => new(DayOfWeek.Monday, new TimeOnly(start, 0), new TimeOnly(end, 0));
        WorkSchedule New(int breakMinutes, params ShiftDay[] days) => new(Guid.NewGuid(), Monday, days, breakMinutes, Manager, Monday);

        Assert.Throws<DomainException>(() => New(0, Day(9, 18), Day(19, 20)));
        Assert.Throws<DomainException>(() => New(0, Day(9, 9)));
        Assert.Throws<DomainException>(() => New(60, Day(9, 10)));
        Assert.Throws<DomainException>(() => New(-1, Day(9, 18)));
        Assert.Throws<DomainException>(() => new WorkSchedule(Guid.NewGuid(), Monday, [], 0, Manager, Monday.AddDays(1)));
    }
}
