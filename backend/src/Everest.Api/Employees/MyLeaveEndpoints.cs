using Everest.Api.Auth;
using Everest.Api.Calendar;
using Everest.Api.Common;
using Everest.Api.Notifications;
using Everest.Domain.Notifications;
using Everest.Domain.Common;
using Everest.Domain.Employees;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Employees;

/// <summary>
/// "My leave" for company users whose account is linked to an employee record: see the balance,
/// ask for leave, withdraw a request. Works on the signed-in user's own record only.
/// </summary>
internal static class MyLeaveEndpoints
{
    public static void MapMyLeaveEndpoints(this IEndpointRouteBuilder api)
    {
        var me = api.MapGroup("/me/leave").WithTags("My leave").RequireAuthorization(Policies.Staff);
        me.MapGet("/", GetAsync);
        me.MapPost("/", RequestAsync);
        me.MapPost("/{id:guid}/cancel", CancelAsync);
    }

    private static ProblemHttpResult NoRecord() =>
        TypedResults.Problem(
            title: "Your account isn't linked to an employee record yet.",
            statusCode: StatusCodes.Status404NotFound,
            extensions: new Dictionary<string, object?> { ["code"] = "no_employee_record" });

    private static Task<Employee?> MineAsync(HttpContext http, EverestDbContext db)
    {
        var userId = http.User.UserId();
        return db.Employees.WithLeave().SingleOrDefaultAsync(e => e.UserId == userId);
    }

    private static async Task<Results<Ok<MyLeave>, ProblemHttpResult>> GetAsync(
        HttpContext http, EverestDbContext db, CompanyClock clock, CalendarService calendars)
    {
        if (await MineAsync(http, db) is not { } employee)
        {
            return NoRecord();
        }

        return TypedResults.Ok(new MyLeave(
            employee.Id,
            employee.FullName,
            employee.JobTitle,
            employee.Department,
            EmployeeViews.Balance(employee, clock.Today.Year, await calendars.GetAsync()),
            await EmployeeViews.LeaveRowsAsync(db, employee.LeaveRequests)));
    }

    private static async Task<Results<Created<LeaveRow>, ValidationProblem, ProblemHttpResult>> RequestAsync(
        LeaveInput input, HttpContext http, EverestDbContext db, CompanyClock clock, Notifier notifier, CalendarService calendars)
    {
        if (await MineAsync(http, db) is not { } employee)
        {
            return NoRecord();
        }

        if (input.StartsOn < clock.Today)
        {
            return Problems.Validation("startsOn", "Leave can't start in the past. Ask an admin to record past leave.");
        }

        LeaveRequest request;
        var calendar = await calendars.GetAsync();
        try
        {
            request = employee.RequestLeave(
                input.Type, input.StartsOn, input.EndsOn, input.Reason, http.User.UserId(), clock.Now, calendar);
        }
        catch (LeaveOverlapException ex)
        {
            return Problems.Conflict("leave_overlap", ex.Message);
        }
        catch (DomainException ex)
        {
            return Problems.Validation("leave", ex.Message);
        }

        if (await EmployeeViews.SaveLeaveAsync(db) is { } conflict)
        {
            return conflict;
        }

        var data = new Dictionary<string, string>
        {
            ["employee"] = employee.FullName,
            ["type"] = request.Type.ToString(),
            ["days"] = request.WorkingDayCount.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["from"] = request.StartsOn.ToString("yyyy-MM-dd"),
            ["to"] = request.EndsOn.ToString("yyyy-MM-dd"),
        };
        // Allowed, but the admins who decide are told it goes past the annual allowance.
        if (employee.AnnualLeaveOverBy(request, calendar) is > 0 and var overBy)
        {
            data["overBy"] = overBy.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        await notifier.ToCompanyAsync(NotificationType.LeaveRequested, data, $"/employees/{employee.Id}", adminsOnly: true, except: http.User.UserId());

        return TypedResults.Created("/api/me/leave", (await EmployeeViews.LeaveRowsAsync(db, [request])).Single());
    }

    private static async Task<Results<NoContent, NotFound, ValidationProblem, ProblemHttpResult>> CancelAsync(
        Guid id, HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        if (await MineAsync(http, db) is not { } employee)
        {
            return NoRecord();
        }

        return await EmployeeEndpoints.ChangeAsync(id, db, r => r.Cancel(clock.Today), onlyEmployeeId: employee.Id);
    }
}
