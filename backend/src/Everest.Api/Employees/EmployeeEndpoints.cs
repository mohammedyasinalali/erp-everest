using Everest.Api.Audit;
using Everest.Api.Auth;
using Everest.Api.Calendar;
using Everest.Api.Common;
using Everest.Api.Notifications;
using Everest.Api.Students;
using Everest.Domain.Notifications;
using Everest.Domain.Common;
using Everest.Domain.Employees;
using Everest.Infrastructure.Identity;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Employees;

/// <summary>
/// HR screens: employees and their leave (admin only), and the leave approval chain, where managers review
/// their own team's requests (R09-01).
/// </summary>
internal static class EmployeeEndpoints
{
    public static void MapEmployeeEndpoints(this IEndpointRouteBuilder api)
    {
        var employees = api.MapGroup("/employees").WithTags("Employees").RequireAuthorization(Policies.Admin);
        employees.MapGet("/", ListAsync);
        employees.MapGet("/summary", SummaryAsync);
        employees.MapGet("/available-users", AvailableUsersAsync);
        employees.MapGet("/managers", ManagersAsync);
        employees.MapGet("/{id:guid}", GetAsync).AuditView("Employee");
        employees.MapPost("/", CreateAsync);
        employees.MapPut("/{id:guid}", UpdateAsync);
        employees.MapPost("/{id:guid}/left", MarkLeftAsync);
        employees.MapPost("/{id:guid}/reinstate", ReinstateAsync);
        employees.MapPost("/{id:guid}/leave", RecordLeaveAsync);

        // Managers review their team's requests, so the chain is open to staff; each step is checked per request.
        var review = api.MapGroup("/leave-requests").WithTags("Leave").RequireAuthorization(Policies.Staff);
        review.MapGet("/pending", PendingAsync);
        review.MapPost("/{id:guid}/approve", ApproveAsync);
        review.MapPost("/{id:guid}/reject", RejectAsync);

        var leave = api.MapGroup("/leave-requests").WithTags("Leave").RequireAuthorization(Policies.Admin);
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
        e.ManagerId is { } managerId
            ? await db.Users.Where(u => u.Id == managerId).Select(u => new NamedRef(u.Id, u.FullName)).SingleOrDefaultAsync()
            : null,
        EmployeeViews.Away(e, today),
        EmployeeViews.Balance(e, today.Year, calendar),
        await EmployeeViews.LeaveRowsAsync(db, e.LeaveRequests),
        await db.Departures.Where(d => d.EmployeeId == e.Id && d.Status == DepartureStatus.Open).Select(d => (Guid?)d.Id).SingleOrDefaultAsync());

    private static async Task<Results<Created<EmployeeProfile>, ValidationProblem>> CreateAsync(
        SaveEmployeeRequest request, EverestDbContext db, CompanyClock clock, CalendarService calendars)
    {
        if ((await CheckUserAsync(db, request.UserId, null) ?? await CheckManagerAsync(db, request.ManagerId)) is { } problem)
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
        if (SetManager(employee, request.ManagerId) is { } own)
        {
            return own;
        }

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

        if ((await CheckUserAsync(db, request.UserId, id) ?? await CheckManagerAsync(db, request.ManagerId)) is { } problem)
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
        if (SetManager(employee, request.ManagerId) is { } own)
        {
            return own;
        }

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

    /// <summary>A manager must be an active company account.</summary>
    private static async Task<ValidationProblem?> CheckManagerAsync(EverestDbContext db, Guid? managerId) =>
        managerId is { } id && !await db.Users.AnyAsync(u => u.Id == id && u.IsActive && u.Position != null)
            ? Problems.Validation("managerId", "Pick an active company account as the manager.")
            : null;

    private static ValidationProblem? SetManager(Employee employee, Guid? managerId)
    {
        try
        {
            employee.SetManager(managerId);
            return null;
        }
        catch (DomainException ex)
        {
            return Problems.Validation("managerId", ex.Message);
        }
    }

    /// <summary>Company accounts in a manager's position, for the "direct manager" picker.</summary>
    private static async Task<Ok<List<ManagerOption>>> ManagersAsync(EverestDbContext db)
    {
        var positions = Positions.All.Where(p => p.IsManager).Select(p => p.Name).ToArray();
        var rows = await db.Users.AsNoTracking()
            .Where(u => u.IsActive && u.Position != null && positions.Contains(u.Position))
            .OrderBy(u => u.FullName)
            .Select(u => new ManagerOption(u.Id, u.FullName, u.Position))
            .ToListAsync();
        return TypedResults.Ok(rows);
    }

    /// <summary>
    /// The short way, for someone with nothing to settle. Whoever has an account or holds something of the company
    /// leaves through a departure file, where the management decides on the account (R09-04).
    /// </summary>
    private static async Task<Results<NoContent, NotFound, ValidationProblem, ProblemHttpResult>> MarkLeftAsync(
        Guid id, MarkLeftRequest request, EverestDbContext db)
    {
        var employee = await db.Employees.SingleOrDefaultAsync(e => e.Id == id);
        if (employee is null)
        {
            return TypedResults.NotFound();
        }

        if (employee.UserId is not null
            || await db.EmployeeAssets.AnyAsync(a => a.EmployeeId == id && a.ReturnedOn == null)
            || await db.Departures.AnyAsync(d => d.EmployeeId == id && d.Status == DepartureStatus.Open))
        {
            return Problems.Conflict(
                "departure_required", "This employee has an account or holds company property: open a departure file instead.");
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

    /// <summary>
    /// An admin records leave for someone (e.g. a sick day phoned in). The CEO's is approved right away; the
    /// deputy's counts as their step and still waits for the CEO (R09-01: no effect without approval).
    /// </summary>
    private static async Task<Results<Created<LeaveRow>, NotFound, ValidationProblem, ProblemHttpResult>> RecordLeaveAsync(
        Guid id, LeaveInput input, HttpContext http, EverestDbContext db, CompanyClock clock, CalendarService calendars,
        Notifier notifier)
    {
        var employee = await db.Employees.WithLeave().SingleOrDefaultAsync(e => e.Id == id);
        if (employee is null)
        {
            return TypedResults.NotFound();
        }

        var admin = http.User.UserId();
        var reviewer = http.User.Position() == Positions.Ceo ? LeaveReviewer.Ceo : LeaveReviewer.Deputy;
        var calendar = await calendars.GetAsync();
        LeaveRequest request;
        try
        {
            request = employee.RequestLeave(
                input.Type, input.StartsOn, input.EndsOn, input.Reason, admin, clock.Now, calendar,
                reviewer == LeaveReviewer.Ceo ? LeaveStep.Ceo : LeaveStep.Deputy);
            request.Approve(admin, reviewer, clock.Now);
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

        if (request.Status == LeaveStatus.Pending)
        {
            await LeaveChain.NotifyStepAsync(notifier, request, employee, LeaveChain.Data(employee, request, calendar), admin);
        }

        var row = (await EmployeeViews.LeaveRowsAsync(db, [request])).Single();
        return TypedResults.Created($"/api/employees/{id}", row);
    }

    /// <summary>
    /// Requests going up the chain. Management sees them all (with who they wait for); a manager only their
    /// team's requests waiting for them.
    /// </summary>
    private static async Task<Ok<List<PendingLeave>>> PendingAsync(
        HttpContext http, EverestDbContext db, CompanyClock clock, CalendarService calendars)
    {
        var calendar = await calendars.GetAsync();
        var me = http.User.UserId();
        var query = db.LeaveRequests.AsNoTracking().Where(r => r.Status == LeaveStatus.Pending);
        if (!http.User.IsInRole(Roles.Admin))
        {
            query = query.Where(r => r.Step == LeaveStep.Manager && r.Employee.ManagerId == me);
        }

        var pending = await query.Select(r => r.EmployeeId).Distinct().ToListAsync();
        var employees = await db.Employees.AsNoTracking().WithLeave().Where(e => pending.Contains(e.Id)).ToListAsync();
        var requests = employees.SelectMany(e => e.LeaveRequests.Where(r => r.Status == LeaveStatus.Pending)).ToList();
        var names = await EmployeeViews.ReviewerNamesAsync(db, requests);

        var rows = employees
            .SelectMany(e => e.LeaveRequests
                .Where(r => r.Status == LeaveStatus.Pending)
                .Select(r => (e, r, reviewer: LeaveChain.ReviewerFor(http.User, e))))
            .Where(x => http.User.IsInRole(Roles.Admin) || x.reviewer == LeaveReviewer.Manager && x.r.Step == LeaveStep.Manager)
            .Select(x => new PendingLeave(
                x.r.Id, x.e.Id, x.e.FullName, x.e.Department, x.r.Type, x.r.StartsOn, x.r.EndsOn, x.r.WorkingDayCount, x.r.Reason,
                x.r.RequestedAt, x.e.AnnualLeaveRemaining(x.r.StartsOn.Year, calendar), x.r.Step!.Value,
                x.reviewer is { } role && x.r.CanBeReviewedBy(role),
                x.r.ManagerApprovedById is { } m ? names.GetValueOrDefault(m) : null,
                x.r.DeputyApprovedById is { } d ? names.GetValueOrDefault(d) : null))
            .OrderBy(r => r.StartsOn)
            .ToList();
        return TypedResults.Ok(rows);
    }

    private static Task<Results<NoContent, NotFound, ValidationProblem, ProblemHttpResult>> ApproveAsync(
        Guid id, ReviewLeaveRequest body, HttpContext http, EverestDbContext db, CompanyClock clock, Notifier notifier,
        CalendarService calendars) =>
        ReviewAsync(id, http, db, notifier, calendars, (r, role) => r.Approve(http.User.UserId(), role, clock.Now, body.Note));

    private static Task<Results<NoContent, NotFound, ValidationProblem, ProblemHttpResult>> RejectAsync(
        Guid id, ReviewLeaveRequest body, HttpContext http, EverestDbContext db, CompanyClock clock, Notifier notifier,
        CalendarService calendars) =>
        ReviewAsync(id, http, db, notifier, calendars, (r, role) => r.Reject(http.User.UserId(), role, body.Note ?? "", clock.Now));

    /// <summary>
    /// One step of the chain: only the person whose step it is decides (the CEO at any step). A request a
    /// manager may not see answers 404, as if it weren't there.
    /// </summary>
    private static async Task<Results<NoContent, NotFound, ValidationProblem, ProblemHttpResult>> ReviewAsync(
        Guid id, HttpContext http, EverestDbContext db, Notifier notifier, CalendarService calendars,
        Action<LeaveRequest, LeaveReviewer> review)
    {
        var request = await db.LeaveRequests.Include(r => r.Employee).SingleOrDefaultAsync(r => r.Id == id);
        if (request is null)
        {
            return TypedResults.NotFound();
        }

        var employee = request.Employee;
        var role = LeaveChain.ReviewerFor(http.User, employee);
        if (role is null)
        {
            return http.User.IsInRole(Roles.Admin)
                ? Problems.Forbidden("own_request", "Your own leave is decided by the next step of the chain.")
                : TypedResults.NotFound();
        }

        try
        {
            review(request, role.Value);
        }
        catch (LeaveReviewerException ex)
        {
            return Problems.Forbidden("not_your_step", ex.Message);
        }
        catch (DomainException ex)
        {
            return request.Status == LeaveStatus.Pending
                ? Problems.Validation("note", ex.Message)
                : Problems.Conflict("already_reviewed", ex.Message);
        }

        if (await EmployeeViews.SaveLeaveAsync(db) is { } conflict)
        {
            return conflict;
        }

        if (request.Status == LeaveStatus.Pending)
        {
            await db.Entry(employee).Collection(e => e.LeaveRequests).LoadAsync();
            await LeaveChain.NotifyStepAsync(
                notifier, request, employee, LeaveChain.Data(employee, request, await calendars.GetAsync()), http.User.UserId());
        }
        else
        {
            await NotifyDecisionAsync(request, notifier);
        }

        return TypedResults.NoContent();
    }

    /// <summary>Tells the employee about the final decision on their request.</summary>
    private static async Task NotifyDecisionAsync(LeaveRequest r, Notifier notifier)
    {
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
