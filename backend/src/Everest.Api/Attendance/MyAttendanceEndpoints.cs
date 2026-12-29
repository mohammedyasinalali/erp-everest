using Everest.Api.Auth;
using Everest.Api.Calendar;
using Everest.Api.Common;
using Everest.Api.Employees;
using Everest.Api.Notifications;
using Everest.Domain.Common;
using Everest.Domain.Employees;
using Everest.Domain.Notifications;
using Everest.Infrastructure.Identity;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Attendance;

/// <summary>
/// "My attendance" (R09-01): checking in and out, breaks, and explaining a day or asking to correct it. Works on the
/// signed-in user's own record only.
/// </summary>
internal static class MyAttendanceEndpoints
{
    /// <summary>How far back an employee can still explain or correct a day.</summary>
    private const int DaysBack = 31;

    public static void MapMyAttendanceEndpoints(this IEndpointRouteBuilder api)
    {
        var me = api.MapGroup("/me/attendance").WithTags("My attendance").RequireAuthorization(Policies.Staff).OwnInHandover();
        me.MapGet("/", GetAsync);
        me.MapPost("/check-in", CheckInAsync);
        me.MapPost("/check-out", (HttpContext http, EverestDbContext db, CompanyClock clock) =>
            PressAsync(http, db, clock, (record, now) => record.CheckOut(now)));
        me.MapPost("/break/start", (HttpContext http, EverestDbContext db, CompanyClock clock) =>
            PressAsync(http, db, clock, (record, now) => record.StartBreak(now)));
        me.MapPost("/break/end", (HttpContext http, EverestDbContext db, CompanyClock clock) =>
            PressAsync(http, db, clock, (record, now) => record.EndBreak(now)));
        me.MapPost("/{day}/excuse", ExcuseAsync);
        me.MapPost("/{day}/correction", CorrectionAsync);
    }

    private static ProblemHttpResult NoRecord() =>
        TypedResults.Problem(
            title: "Your account isn't linked to an employee record yet.",
            statusCode: StatusCodes.Status404NotFound,
            extensions: new Dictionary<string, object?> { ["code"] = "no_employee_record" });

    private static Task<Employee?> MineAsync(HttpContext http, EverestDbContext db)
    {
        var userId = http.User.UserId();
        return db.Employees.WithLeave().SingleOrDefaultAsync(e => e.UserId == userId && e.Status == EmployeeStatus.Active);
    }

    private static async Task<Results<Ok<MyAttendance>, ValidationProblem, ProblemHttpResult>> GetAsync(
        HttpContext http, EverestDbContext db, CompanyClock clock, CalendarService calendars, string? month = null)
    {
        if (await MineAsync(http, db) is not { } employee)
        {
            return NoRecord();
        }

        if (AttendanceViews.Month(month, clock.Today) is not { } period)
        {
            return Problems.Validation("month", "A month is written as 2026-11.");
        }

        var calendar = await calendars.GetAsync();
        var schedules = await db.WorkSchedules.AsNoTracking().Where(s => s.EmployeeId == employee.Id).ToListAsync();
        var recent = await RecentAsync(db, employee.Id, clock);
        var open = recent.Where(r => r.IsOpenAt(clock.LocalNow)).MaxBy(r => r.Day);
        var day = open?.Day ?? AttendanceSheet.DayFor(schedules, recent, clock.LocalNow);
        var current = (await AttendanceViews.SheetsAsync(db, [employee], calendar, day, day, clock))[employee.Id];
        var lines = (await AttendanceViews.SheetsAsync(db, [employee], calendar, period.From, period.To, clock))[employee.Id];
        var rows = await AttendanceViews.SchedulesAsync(db, employee.Id);
        return TypedResults.Ok(new MyAttendance(
            employee.FullName,
            clock.Today,
            open is { BreakStartedAt: not null } ? AttendanceStep.OnBreak
                : open is not null ? AttendanceStep.Working
                : recent.Any(r => r.Day == day) ? AttendanceStep.Done
                : AttendanceStep.CheckIn,
            (await AttendanceViews.RowsAsync(db, current)).SingleOrDefault(),
            rows.FirstOrDefault(s => s.EffectiveFrom <= clock.Today),
            rows.LastOrDefault(s => s.EffectiveFrom > clock.Today),
            Enumerable.Reverse(await AttendanceViews.RowsAsync(db, lines)).ToList()));
    }

    private static Task<List<AttendanceDay>> RecentAsync(EverestDbContext db, Guid employeeId, CompanyClock clock)
    {
        var since = clock.Today.AddDays(-2);
        return db.AttendanceDays.Where(d => d.EmployeeId == employeeId && d.Day >= since).ToListAsync();
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> CheckInAsync(HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        if (await MineAsync(http, db) is not { } employee)
        {
            return NoRecord();
        }

        var now = clock.LocalNow;
        var schedules = await db.WorkSchedules.AsNoTracking().Where(s => s.EmployeeId == employee.Id).ToListAsync();
        var recent = await RecentAsync(db, employee.Id, clock);
        var day = AttendanceSheet.DayFor(schedules, recent, now);
        if (recent.Any(r => r.IsOpenAt(now) || r.Day == day))
        {
            return AlreadyIn();
        }

        db.AttendanceDays.Add(new AttendanceDay(employee.Id, day, WorkSchedule.InForce(schedules, day), now));
        return await SaveAsync(db) is { } conflict ? conflict : TypedResults.NoContent();
    }

    private static ProblemHttpResult AlreadyIn() => Problems.Conflict("already_checked_in", "You already checked in for this day.");

    /// <summary>A button of someone at work: check-out, or a break's start or end.</summary>
    private static async Task<Results<NoContent, ProblemHttpResult>> PressAsync(
        HttpContext http, EverestDbContext db, CompanyClock clock, Action<AttendanceDay, DateTime> press)
    {
        if (await MineAsync(http, db) is not { } employee)
        {
            return NoRecord();
        }

        var now = clock.LocalNow;
        if ((await RecentAsync(db, employee.Id, clock)).Where(r => r.IsOpenAt(now)).MaxBy(r => r.Day) is not { } record)
        {
            return Problems.Conflict("not_checked_in", "You aren't checked in.");
        }

        try
        {
            press(record, now);
        }
        catch (DomainException ex)
        {
            return Problems.Conflict("not_now", ex.Message);
        }

        return await SaveAsync(db) is { } conflict ? conflict : TypedResults.NoContent();
    }

    private static async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> ExcuseAsync(
        DateOnly day, ExcuseRequest request, HttpContext http, EverestDbContext db, CompanyClock clock, CalendarService calendars, Notifier notifier)
    {
        if (await MineAsync(http, db) is not { } employee)
        {
            return NoRecord();
        }

        if (request.Matter == AttendanceMatter.Correction || await LineAsync(db, employee, day, clock, calendars) is not { } line || !line.Has(request.Matter))
        {
            return Problems.Validation("matter", "Nothing like this was recorded on that day.");
        }

        if (line.Requests.Any(r => r.Matter == request.Matter))
        {
            return Already();
        }

        try
        {
            db.AttendanceRequests.Add(new AttendanceRequest(employee.Id, day, request.Matter, request.Excuse));
        }
        catch (DomainException ex)
        {
            return Problems.Validation("excuse", ex);
        }

        return await SendAsync(db, notifier, employee, day, request.Matter);
    }

    private static async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> CorrectionAsync(
        DateOnly day, TimesRequest request, HttpContext http, EverestDbContext db, CompanyClock clock, CalendarService calendars, Notifier notifier)
    {
        if (await MineAsync(http, db) is not { } employee)
        {
            return NoRecord();
        }

        if (await LineAsync(db, employee, day, clock, calendars) is not { } line)
        {
            return Problems.Validation("day", "This day can't be corrected.");
        }

        if (line.Requests.Any(r => r.Matter == AttendanceMatter.Correction && r.Status == AttendanceDecision.Pending))
        {
            return Already();
        }

        try
        {
            db.AttendanceRequests.Add(AttendanceRequest.Correction(
                employee.Id, day, request.CheckedInAt, request.CheckedOutAt, request.BreakMinutes, request.Note, clock.LocalNow));
        }
        catch (DomainException ex)
        {
            return ex.Field == "excuse" ? Problems.Validation("note", ex.Message) : Problems.Validation("day", ex);
        }

        return await SendAsync(db, notifier, employee, day, AttendanceMatter.Correction);
    }

    private static ProblemHttpResult Already() => Problems.Conflict("already_asked", "This was already asked or decided.");

    private static async Task<AttendanceLine?> LineAsync(
        EverestDbContext db, Employee employee, DateOnly day, CompanyClock clock, CalendarService calendars) =>
        day > clock.Today || day < clock.Today.AddDays(-DaysBack)
            ? null
            : (await AttendanceViews.SheetsAsync(db, [employee], await calendars.GetAsync(), day, day, clock))[employee.Id].SingleOrDefault();

    /// <summary>Saves the request and tells whoever decides: the manager, or the deputy; the CEO for the deputy's own.</summary>
    private static async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> SendAsync(
        EverestDbContext db, Notifier notifier, Employee employee, DateOnly day, AttendanceMatter matter)
    {
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            return Already();
        }

        var data = new Dictionary<string, string> { ["employee"] = employee.FullName, ["matter"] = matter.ToString(), ["day"] = day.ToString("yyyy-MM-dd") };
        var link = $"/attendance/employees/{employee.Id}?month={day:yyyy-MM}";
        switch (await LeaveChain.FirstStepAsync(db, employee))
        {
            case LeaveStep.Manager:
                await notifier.ToUsersAsync([employee.ManagerId!.Value], NotificationType.AttendanceRequested, data, link);
                break;
            case LeaveStep.Deputy:
                await notifier.ToPositionsAsync([Positions.Deputy], NotificationType.AttendanceRequested, data, link, employee.UserId);
                break;
            default:
                await notifier.ToPositionsAsync([Positions.Ceo], NotificationType.AttendanceRequested, data, link, employee.UserId);
                break;
        }

        return TypedResults.NoContent();
    }

    /// <summary>Two presses at once: the second finds the first one's line.</summary>
    private static async Task<ProblemHttpResult?> SaveAsync(EverestDbContext db)
    {
        try
        {
            await db.SaveChangesAsync();
            return null;
        }
        catch (DbUpdateException)
        {
            return AlreadyIn();
        }
    }
}
