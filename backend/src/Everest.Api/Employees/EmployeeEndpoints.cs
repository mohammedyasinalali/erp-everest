using Everest.Api.Audit;
using Everest.Api.Auth;
using Everest.Api.Calendar;
using Everest.Api.Common;
using Everest.Api.Notifications;
using Everest.Domain.Notifications;
using Everest.Domain.Common;
using Everest.Domain.Employees;
using Everest.Infrastructure.Identity;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Employees;

/// <summary>HR screens: employees, their leave, and leave approvals. Admin only.</summary>
internal static class EmployeeEndpoints
{
    public static void MapEmployeeEndpoints(this IEndpointRouteBuilder api)
    {
        var employees = api.MapGroup("/employees").WithTags("Employees").RequireAuthorization(Policies.Admin);
        employees.MapGet("/", ListAsync);
        employees.MapGet("/summary", SummaryAsync);
        employees.MapGet("/available-users", AvailableUsersAsync);
        employees.MapGet("/{id:guid}", GetAsync).AuditView("Employee");
        employees.MapPost("/", CreateAsync);
        employees.MapPut("/{id:guid}", UpdateAsync);
        employees.MapPost("/{id:guid}/left", MarkLeftAsync);
        employees.MapPost("/{id:guid}/reinstate", ReinstateAsync);
        employees.MapPost("/{id:guid}/leave", RecordLeaveAsync);

        var leave = api.MapGroup("/leave-requests").WithTags("Leave").RequireAuthorization(Policies.Admin);
        leave.MapGet("/pending", PendingAsync);
        leave.MapPost("/{id:guid}/approve", ApproveAsync);
        leave.MapPost("/{id:guid}/reject", RejectAsync);
        leave.MapPost("/{id:guid}/cancel", CancelAsync);
    }

    private static async Task<Ok<List<EmployeeListItem>>> ListAsync(
        EverestDbContext db, CompanyClock clock, CalendarService calendars, Department? department = null,
        EmployeeStatus? status = EmployeeStatus.Active,
        string? search = null)
    {
        var query = db.Employees.AsNoTracking().WithLeave();
        if (department is { } d)
        {
            query = query.Where(e => e.Department == d);
        }

        if (status is { } s)
        {
            query = query.Where(e => e.Status == s);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = $"%{search.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_")}%";
            query = query.Where(e =>
                EF.Functions.ILike(e.FullName, pattern) || EF.Functions.ILike(e.JobTitle, pattern) || EF.Functions.ILike(e.Phone, pattern));
        }

        var list = await query.OrderBy(e => e.FullName).ToListAsync();
        var calendar = await calendars.GetAsync();
        return TypedResults.Ok(list.Select(e => EmployeeViews.ToListItem(e, clock.Today, calendar)).ToList());
    }

    private static async Task<Ok<EmployeesSummary>> SummaryAsync(EverestDbContext db, CompanyClock clock)
    {
        var today = clock.Today;
        var byStatus = await db.Employees.GroupBy(e => e.Status).Select(g => new { g.Key, Count = g.Count() }).ToListAsync();
        var away = await db.LeaveRequests.CountAsync(r =>
            r.Status == LeaveStatus.Approved && r.StartsOn <= today && r.EndsOn >= today && r.Employee.Status == EmployeeStatus.Active);
        var pending = await db.LeaveRequests.CountAsync(r => r.Status == LeaveStatus.Pending);
        return TypedResults.Ok(new EmployeesSummary(
            byStatus.FirstOrDefault(s => s.Key == EmployeeStatus.Active)?.Count ?? 0,
            away,
            pending,
            byStatus.FirstOrDefault(s => s.Key == EmployeeStatus.Left)?.Count ?? 0));
    }

    /// <summary>Company accounts (Admin/Staff) not yet linked to an employee record.</summary>
    private static async Task<Ok<List<AvailableUser>>> AvailableUsersAsync(EverestDbContext db)
    {
        var rows = await (
                from u in db.Users
                join ur in db.UserRoles on u.Id equals ur.UserId
                join r in db.Roles on ur.RoleId equals r.Id
                where (r.Name == Roles.Admin || r.Name == Roles.Staff) && !db.Employees.Any(e => e.UserId == u.Id)
                orderby u.FullName
                select new AvailableUser(u.Id, u.FullName, u.Email!, r.Name!))
            .ToListAsync();
        return TypedResults.Ok(rows);
    }

    private static async Task<Results<Ok<EmployeeProfile>, NotFound>> GetAsync(
        Guid id, EverestDbContext db, CompanyClock clock, CalendarService calendars)
    {
        var employee = await db.Employees.AsNoTracking().WithLeave().SingleOrDefaultAsync(e => e.Id == id);
        return employee is null
            ? TypedResults.NotFound()
            : TypedResults.Ok(await ProfileAsync(db, employee, clock.Today, await calendars.GetAsync()));
    }

    private static async Task<EmployeeProfile> ProfileAsync(EverestDbContext db, Employee e, DateOnly today, WorkCalendar calendar) => new(
        e.Id,
        e.FullName,
        e.JobTitle,
        e.Department,
        e.Phone,
        e.Email,
        e.HiredOn,
        e.AnnualLeaveDays,
        e.Status,
        e.LeftOn,
        e.Notes,
        e.MonthlySalary is { } salary ? MoneyDto.From(salary) : null,
        e.UserId,
        e.UserId is { } userId ? await db.Users.Where(u => u.Id == userId).Select(u => u.Email).SingleOrDefaultAsync() : null,
        EmployeeViews.Away(e, today),
        EmployeeViews.Balance(e, today.Year, calendar),
        await EmployeeViews.LeaveRowsAsync(db, e.LeaveRequests));

    private static async Task<Results<Created<EmployeeProfile>, ValidationProblem>> CreateAsync(
        SaveEmployeeRequest request, EverestDbContext db, CompanyClock clock, CalendarService calendars)
    {
        if (await CheckUserAsync(db, request.UserId, null) is { } problem)
        {
            return problem;
        }

        Employee employee;
        try
        {
            employee = new Employee(request.FullName, request.JobTitle, request.Department, request.Phone, request.HiredOn, request.Email);
            employee.Update(request.FullName, request.JobTitle, request.Department, request.Phone, request.Email, request.HiredOn,
                request.AnnualLeaveDays);
            employee.SetSalary(request.MonthlySalary is { } salary ? new Money(salary.Amount, salary.Currency) : null);
        }
        catch (DomainException ex)
        {
            return Problems.Validation("employee", ex.Message);
        }

        employee.Notes = Clean(request.Notes);
        employee.LinkUser(request.UserId);
        db.Employees.Add(employee);
        await db.SaveChangesAsync();
        return TypedResults.Created(
            $"/api/employees/{employee.Id}", await ProfileAsync(db, employee, clock.Today, await calendars.GetAsync()));
    }

    private static async Task<Results<Ok<EmployeeProfile>, NotFound, ValidationProblem>> UpdateAsync(
        Guid id, SaveEmployeeRequest request, EverestDbContext db, CompanyClock clock, CalendarService calendars)
    {
        var employee = await db.Employees.WithLeave().SingleOrDefaultAsync(e => e.Id == id);
        if (employee is null)
        {
            return TypedResults.NotFound();
        }

        if (await CheckUserAsync(db, request.UserId, id) is { } problem)
        {
            return problem;
        }

        try
        {
            employee.Update(request.FullName, request.JobTitle, request.Department, request.Phone, request.Email, request.HiredOn,
                request.AnnualLeaveDays);
            employee.SetSalary(request.MonthlySalary is { } salary ? new Money(salary.Amount, salary.Currency) : null);
        }
        catch (DomainException ex)
        {
            return Problems.Validation("employee", ex.Message);
        }

        employee.Notes = Clean(request.Notes);
        employee.LinkUser(request.UserId);
        await db.SaveChangesAsync();
        return TypedResults.Ok(await ProfileAsync(db, employee, clock.Today, await calendars.GetAsync()));
    }

    /// <summary>Only company accounts, and each one for a single employee.</summary>
    private static async Task<ValidationProblem?> CheckUserAsync(EverestDbContext db, Guid? userId, Guid? employeeId)
    {
        if (userId is not { } uid)
        {
            return null;
        }

        var isCompanyAccount = await (
                from ur in db.UserRoles
                join r in db.Roles on ur.RoleId equals r.Id
                where ur.UserId == uid && (r.Name == Roles.Admin || r.Name == Roles.Staff)
                select ur)
            .AnyAsync();
        if (!isCompanyAccount)
        {
            return Problems.Validation("userId", "Only an Admin or Staff account can be linked to an employee.");
        }

        if (await db.Employees.AnyAsync(e => e.UserId == uid && e.Id != employeeId))
        {
            return Problems.Validation("userId", "This account is already linked to another employee.");
        }

        return null;
    }

    private static async Task<Results<NoContent, NotFound, ValidationProblem>> MarkLeftAsync(
        Guid id, MarkLeftRequest request, EverestDbContext db)
    {
        var employee = await db.Employees.SingleOrDefaultAsync(e => e.Id == id);
        if (employee is null)
        {
            return TypedResults.NotFound();
        }

        try
        {
            employee.MarkLeft(request.LeftOn);
        }
        catch (DomainException ex)
        {
            return Problems.Validation("leftOn", ex.Message);
        }

        await db.SaveChangesAsync();
        return TypedResults.NoContent();
    }

    private static async Task<Results<NoContent, NotFound>> ReinstateAsync(Guid id, EverestDbContext db)
    {
        var employee = await db.Employees.SingleOrDefaultAsync(e => e.Id == id);
        if (employee is null)
        {
            return TypedResults.NotFound();
        }

        employee.Reinstate();
        await db.SaveChangesAsync();
        return TypedResults.NoContent();
    }

    /// <summary>An admin records leave for someone (e.g. a sick day phoned in). It is approved right away.</summary>
    private static async Task<Results<Created<LeaveRow>, NotFound, ValidationProblem, ProblemHttpResult>> RecordLeaveAsync(
        Guid id, LeaveInput input, HttpContext http, EverestDbContext db, CompanyClock clock, CalendarService calendars)
    {
        var employee = await db.Employees.WithLeave().SingleOrDefaultAsync(e => e.Id == id);
        if (employee is null)
        {
            return TypedResults.NotFound();
        }

        var admin = http.User.UserId();
        LeaveRequest request;
        try
        {
            request = employee.RequestLeave(
                input.Type, input.StartsOn, input.EndsOn, input.Reason, admin, clock.Now, await calendars.GetAsync());
            request.Approve(admin, clock.Now);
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

        var row = (await EmployeeViews.LeaveRowsAsync(db, [request])).Single();
        return TypedResults.Created($"/api/employees/{id}", row);
    }

    private static async Task<Ok<List<PendingLeave>>> PendingAsync(EverestDbContext db, CompanyClock clock, CalendarService calendars)
    {
        var calendar = await calendars.GetAsync();
        var pending = await db.LeaveRequests.AsNoTracking()
            .Where(r => r.Status == LeaveStatus.Pending)
            .OrderBy(r => r.StartsOn)
            .Select(r => r.EmployeeId)
            .Distinct()
            .ToListAsync();
        var employees = await db.Employees.AsNoTracking().WithLeave().Where(e => pending.Contains(e.Id)).ToListAsync();

        var rows = employees
            .SelectMany(e => e.LeaveRequests.Where(r => r.Status == LeaveStatus.Pending).Select(r => new PendingLeave(
                r.Id, e.Id, e.FullName, e.Department, r.Type, r.StartsOn, r.EndsOn, r.WorkingDayCount, r.Reason, r.RequestedAt,
                e.AnnualLeaveRemaining(r.StartsOn.Year, calendar))))
            .OrderBy(r => r.StartsOn)
            .ToList();
        return TypedResults.Ok(rows);
    }

    private static async Task<Results<NoContent, NotFound, ValidationProblem, ProblemHttpResult>> ApproveAsync(
        Guid id, ReviewLeaveRequest body, HttpContext http, EverestDbContext db, CompanyClock clock, Notifier notifier)
    {
        var result = await ChangeAsync(id, db, r => r.Approve(http.User.UserId(), clock.Now, body.Note));
        await NotifyDecisionAsync(result, id, db, notifier);
        return result;
    }

    private static async Task<Results<NoContent, NotFound, ValidationProblem, ProblemHttpResult>> RejectAsync(
        Guid id, ReviewLeaveRequest body, HttpContext http, EverestDbContext db, CompanyClock clock, Notifier notifier)
    {
        var result = await ChangeAsync(id, db, r => r.Reject(http.User.UserId(), body.Note ?? "", clock.Now));
        await NotifyDecisionAsync(result, id, db, notifier);
        return result;
    }

    /// <summary>Tells the employee about the decision on their request.</summary>
    private static async Task NotifyDecisionAsync(
        Results<NoContent, NotFound, ValidationProblem, ProblemHttpResult> result, Guid requestId, EverestDbContext db, Notifier notifier)
    {
        if (result.Result is not NoContent)
        {
            return;
        }

        var r = await db.LeaveRequests.AsNoTracking().SingleAsync(x => x.Id == requestId);
        var data = new Dictionary<string, string>
        {
            ["type"] = r.Type.ToString(),
            ["days"] = r.WorkingDayCount.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["from"] = r.StartsOn.ToString("yyyy-MM-dd"),
            ["to"] = r.EndsOn.ToString("yyyy-MM-dd"),
        };
        if (r.ReviewNote is { } note)
        {
            data["note"] = note;
        }

        await notifier.ToEmployeeAsync(
            r.EmployeeId,
            r.Status == LeaveStatus.Approved ? NotificationType.LeaveApproved : NotificationType.LeaveRejected,
            data,
            "/my-leave");
    }

    private static Task<Results<NoContent, NotFound, ValidationProblem, ProblemHttpResult>> CancelAsync(
        Guid id, EverestDbContext db, CompanyClock clock) =>
        ChangeAsync(id, db, r => r.Cancel(clock.Today));

    internal static async Task<Results<NoContent, NotFound, ValidationProblem, ProblemHttpResult>> ChangeAsync(
        Guid id, EverestDbContext db, Action<LeaveRequest> change, Guid? onlyEmployeeId = null)
    {
        var request = await db.LeaveRequests.SingleOrDefaultAsync(r => r.Id == id && (onlyEmployeeId == null || r.EmployeeId == onlyEmployeeId));
        if (request is null)
        {
            return TypedResults.NotFound();
        }

        try
        {
            change(request);
        }
        catch (DomainException ex)
        {
            return request.Status == LeaveStatus.Pending
                ? Problems.Validation("note", ex.Message)
                : Problems.Conflict("already_reviewed", ex.Message);
        }

        return await EmployeeViews.SaveLeaveAsync(db) is { } conflict ? conflict : TypedResults.NoContent();
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
