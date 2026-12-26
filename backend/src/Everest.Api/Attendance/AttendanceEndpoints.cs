using Everest.Api.Audit;
using Everest.Api.Auth;
using Everest.Api.Calendar;
using Everest.Api.Common;
using Everest.Api.Employees;
using Everest.Api.Notifications;
using Everest.Domain.Common;
using Everest.Domain.Employees;
using Everest.Domain.Notifications;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Attendance;

/// <summary>
/// A manager's side of attendance (R09-01): their employees' schedules, entering times by hand, and deciding on
/// lateness, absence, overtime and corrections. Every route works only on the employees in
/// <see cref="AttendanceViews.TeamOf"/>. Nothing here changes pay.
/// </summary>
internal static class AttendanceEndpoints
{
    /// <summary>How far back days wait for a decision on the team page.</summary>
    private const int ReviewDays = 31;

    public static void MapAttendanceEndpoints(this IEndpointRouteBuilder api)
    {
        var attendance = api.MapGroup("/attendance").WithTags("Attendance").RequireAuthorization(Policies.Staff);
        attendance.MapGet("/team", TeamAsync);
        attendance.MapGet("/employees/{id:guid}", EmployeeAsync).AuditView("Attendance");
        attendance.MapPost("/employees/{id:guid}/schedules", SaveScheduleAsync);
        attendance.MapPut("/employees/{id:guid}/days/{day}", EnterAsync);
        attendance.MapPost("/employees/{id:guid}/days/{day}/decide", DecideAsync);
    }

    private static Task<Employee?> FindAsync(Guid id, HttpContext http, EverestDbContext db) =>
        db.TeamOf(http.User).WithLeave().SingleOrDefaultAsync(e => e.Id == id);

    private static async Task<Ok<TeamAttendance>> TeamAsync(HttpContext http, EverestDbContext db, CompanyClock clock, CalendarService calendars)
    {
        var employees = await db.TeamOf(http.User).AsNoTracking().WithLeave()
            .Where(e => e.Status == EmployeeStatus.Active).OrderBy(e => e.FullName).ToListAsync();
        var today = clock.Today;
        var sheets = await AttendanceViews.SheetsAsync(db, employees, await calendars.GetAsync(), today.AddDays(-ReviewDays), today, clock);
        var ids = employees.Select(e => e.Id).ToList();
        var scheduled = await db.WorkSchedules.Where(s => ids.Contains(s.EmployeeId)).Select(s => s.EmployeeId).Distinct().ToListAsync();

        var members = new List<TeamMember>();
        var review = new List<ReviewDay>();
        foreach (var employee in employees)
        {
            var lines = sheets[employee.Id];
            var waiting = lines.Where(l => l.NeedsReview).ToList();
            members.Add(new TeamMember(
                employee.Id, employee.FullName, employee.JobTitle, employee.Department, scheduled.Contains(employee.Id),
                (await AttendanceViews.RowsAsync(db, lines.Where(l => l.Day == today))).SingleOrDefault()));
            review.AddRange((await AttendanceViews.RowsAsync(db, waiting)).Select(r => new ReviewDay(employee.Id, employee.FullName, r)));
        }

        return TypedResults.Ok(new TeamAttendance(today, members, review.OrderByDescending(r => r.Day.Day).ThenBy(r => r.Employee).ToList()));
    }

    private static async Task<Results<Ok<EmployeeAttendance>, NotFound, ValidationProblem>> EmployeeAsync(
        Guid id, HttpContext http, EverestDbContext db, CompanyClock clock, CalendarService calendars, string? month = null)
    {
        if (await FindAsync(id, http, db) is not { } employee)
        {
            return TypedResults.NotFound();
        }

        if (AttendanceViews.Month(month, clock.Today) is not { } period)
        {
            return Problems.Validation("month", "A month is written as 2026-11.");
        }

        var lines = (await AttendanceViews.SheetsAsync(db, [employee], await calendars.GetAsync(), period.From, period.To, clock))[id];
        return TypedResults.Ok(new EmployeeAttendance(
            employee.Id, employee.FullName, employee.JobTitle, employee.Department, clock.Today,
            await AttendanceViews.SchedulesAsync(db, id), Enumerable.Reverse(await AttendanceViews.RowsAsync(db, lines)).ToList()));
    }

    /// <summary>
    /// Shifts from a date on, today or later. The ones before keep their dates; saving again for a date that already
    /// has a schedule changes that one.
    /// </summary>
    private static async Task<Results<Ok<List<ScheduleRow>>, NotFound, ValidationProblem, ProblemHttpResult>> SaveScheduleAsync(
        Guid id, SaveScheduleRequest request, HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        if (await FindAsync(id, http, db) is not { } employee)
        {
            return TypedResults.NotFound();
        }

        if (employee.Status == EmployeeStatus.Left)
        {
            return Problems.Validation("effectiveFrom", "This employee has left the company.");
        }

        try
        {
            var me = http.User.UserId();
            if (await db.WorkSchedules.SingleOrDefaultAsync(s => s.EmployeeId == id && s.EffectiveFrom == request.EffectiveFrom) is { } schedule)
            {
                schedule.Change(request.Days, request.BreakMinutes, me, clock.Today);
            }
            else
            {
                db.WorkSchedules.Add(new WorkSchedule(id, request.EffectiveFrom, request.Days, request.BreakMinutes, me, clock.Today));
            }

            await db.SaveChangesAsync();
        }
        catch (DomainException ex)
        {
            return Problems.Validation("days", ex);
        }
        catch (DbUpdateException)
        {
            return Changed();
        }

        return TypedResults.Ok(await AttendanceViews.SchedulesAsync(db, id));
    }

    private static ProblemHttpResult Changed() => Problems.Conflict("changed", "Someone else changed this just now.");

    /// <summary>The fallback for whoever forgot a button or had no way to press it: times entered by hand, with the reason.</summary>
    private static async Task<Results<NoContent, NotFound, ValidationProblem, ProblemHttpResult>> EnterAsync(
        Guid id, DateOnly day, TimesRequest request, HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        if (await FindAsync(id, http, db) is not { } employee)
        {
            return TypedResults.NotFound();
        }

        if (day > clock.Today || day < employee.HiredOn || day > employee.LeftOn)
        {
            return Problems.Validation("day", "The day must be while they worked here, and not in the future.");
        }

        try
        {
            await WriteAsync(db, id, day, request.CheckedInAt, request.CheckedOutAt, request.BreakMinutes, request.Note, http.User.UserId(), clock);
            await db.SaveChangesAsync();
        }
        catch (DomainException ex)
        {
            return Problems.Validation("day", ex);
        }
        catch (DbUpdateException)
        {
            return Changed();
        }

        return TypedResults.NoContent();
    }

    private static async Task WriteAsync(
        EverestDbContext db, Guid employeeId, DateOnly day, DateTime checkedInAt, DateTime? checkedOutAt, int breakMinutes, string? note, Guid byId,
        CompanyClock clock)
    {
        if (await db.AttendanceDays.SingleOrDefaultAsync(d => d.EmployeeId == employeeId && d.Day == day) is { } record)
        {
            record.Correct(checkedInAt, checkedOutAt, breakMinutes, note, byId, clock.LocalNow);
            return;
        }

        var schedules = await db.WorkSchedules.AsNoTracking().Where(s => s.EmployeeId == employeeId).ToListAsync();
        db.AttendanceDays.Add(AttendanceDay.ByHand(
            employeeId, day, WorkSchedule.InForce(schedules, day), checkedInAt, checkedOutAt, breakMinutes, note, byId, clock.LocalNow));
    }

    /// <summary>
    /// Decides on one matter of a day, whether the employee wrote about it or not. Approving a correction writes the
    /// times asked for.
    /// </summary>
    private static async Task<Results<NoContent, NotFound, ValidationProblem, ProblemHttpResult>> DecideAsync(
        Guid id, DateOnly day, DecideAttendanceRequest request, HttpContext http, EverestDbContext db, CompanyClock clock,
        CalendarService calendars, Notifier notifier)
    {
        if (await FindAsync(id, http, db) is not { } employee)
        {
            return TypedResults.NotFound();
        }

        var asked = await db.AttendanceRequests
            .Where(r => r.EmployeeId == id && r.Day == day && r.Matter == request.Matter)
            .OrderByDescending(r => r.CreatedAt).FirstOrDefaultAsync();
        if (asked is not null && asked.Status != AttendanceDecision.Pending)
        {
            return Problems.Conflict("already_decided", "This was already decided.");
        }

        if (asked is null)
        {
            var line = (await AttendanceViews.SheetsAsync(db, [employee], await calendars.GetAsync(), day, day, clock))[id].SingleOrDefault();
            if (request.Matter == AttendanceMatter.Correction || line is null || !line.Has(request.Matter))
            {
                return Problems.Validation("matter", "Nothing like this was recorded on that day.");
            }

            asked = AttendanceRequest.WithoutExcuse(id, day, request.Matter);
            db.AttendanceRequests.Add(asked);
        }

        var me = http.User.UserId();
        try
        {
            asked.Decide(request.Approve, me, clock.Now, request.Note);
            if (request is { Approve: true, Matter: AttendanceMatter.Correction })
            {
                await WriteAsync(db, id, day, asked.CheckedInAt!.Value, asked.CheckedOutAt, asked.BreakMinutes ?? 0, asked.Excuse, me, clock);
            }

            await db.SaveChangesAsync();
        }
        catch (DomainException ex)
        {
            return Problems.Validation("note", ex);
        }
        catch (DbUpdateException)
        {
            return Problems.Conflict("already_decided", "This was already decided.");
        }

        await notifier.ToEmployeeAsync(id, NotificationType.AttendanceDecided, new Dictionary<string, string>
        {
            ["matter"] = request.Matter.ToString(),
            ["day"] = day.ToString("yyyy-MM-dd"),
            ["decision"] = asked.Status.ToString(),
            ["note"] = asked.DecisionNote ?? "",
        }, $"/attendance?month={day:yyyy-MM}");
        return TypedResults.NoContent();
    }
}
