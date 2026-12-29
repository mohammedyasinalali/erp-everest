using System.Security.Claims;
using Everest.Api.Agents;
using Everest.Api.Auth;
using Everest.Api.Common;
using Everest.Api.Notifications;
using Everest.Api.Students;
using Everest.Domain.Common;
using Everest.Domain.Notifications;
using Everest.Domain.Tasks;
using Everest.Infrastructure.Identity;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Tasks;

/// <summary>
/// Company tasks. Any staff member sees them and can give one to a colleague. The creator (or an
/// admin) edits, deletes, approves and returns; the assignee, creator or an admin finishes it.
/// </summary>
internal static class TaskEndpoints
{
    public static void MapTaskEndpoints(this IEndpointRouteBuilder api)
    {
        var tasks = api.MapGroup("/tasks").WithTags("Tasks").RequireAuthorization(Policies.Staff);
        tasks.MapGet("/", ListAsync);
        tasks.MapGet("/summary", SummaryAsync);
        tasks.MapGet("/assignees", AssigneesAsync);
        // In a handover (R09-04): giving and following up tasks goes on when that was named; finishing one's own always.
        tasks.MapPost("/", CreateAsync).InHandover(Permissions.AssignTasks);
        tasks.MapPut("/{id:guid}", UpdateAsync).InHandover(Permissions.AssignTasks);
        tasks.MapDelete("/{id:guid}", DeleteAsync).InHandover(Permissions.AssignTasks);
        tasks.MapPost("/{id:guid}/complete", (Guid id, HttpContext http, EverestDbContext db, CompanyClock clock, Notifier n) =>
            StepAsync(id, http, db, clock, n, Step.Complete)).OwnInHandover();
        tasks.MapPost("/{id:guid}/approve", (Guid id, HttpContext http, EverestDbContext db, CompanyClock clock, Notifier n) =>
            StepAsync(id, http, db, clock, n, Step.Approve)).InHandover(Permissions.AssignTasks);
        tasks.MapPost("/{id:guid}/return", (Guid id, ReturnTaskRequest request, HttpContext http, EverestDbContext db, CompanyClock clock, Notifier n) =>
            StepAsync(id, http, db, clock, n, Step.Return, request.Note)).InHandover(Permissions.AssignTasks);
        tasks.MapPost("/{id:guid}/reopen", (Guid id, HttpContext http, EverestDbContext db, CompanyClock clock, Notifier n) =>
            StepAsync(id, http, db, clock, n, Step.Reopen)).InHandover(Permissions.AssignTasks);
    }

    private enum Step
    {
        Complete,
        Approve,
        Return,
        Reopen,
    }

    private static bool IsAdmin(ClaimsPrincipal user) => user.IsManagement();

    /// <summary>The management, or whoever gave the task; in a handover only while giving tasks was named for it.</summary>
    private static bool CanManage(WorkTask t, ClaimsPrincipal user) =>
        IsAdmin(user) || (t.CreatedById == user.UserId() && (!user.InHandover() || user.Can(Permissions.AssignTasks)));

    /// <summary>Tasks are written by those who give them (<see cref="Permissions.AssignTasks"/>) and no one else.</summary>
    private static bool MayGive(ClaimsPrincipal user) => IsAdmin(user) || user.Can(Permissions.AssignTasks);

    /// <summary>Finishing the task one was given is one's own, up to the last day.</summary>
    private static bool CanComplete(WorkTask t, ClaimsPrincipal user) =>
        t.Status == WorkTaskStatus.Open && (CanManage(t, user) || t.AssigneeId == user.UserId());

    // Whoever finished it doesn't approve it, unless they are also the one who asked for it.
    private static bool CanApprove(WorkTask t, ClaimsPrincipal user) =>
        t.Status == WorkTaskStatus.AwaitingApproval && CanManage(t, user)
        && (t.CompletedById != user.UserId() || t.CreatedById == user.UserId());

    private static async Task<Results<Ok<List<TaskRow>>, ProblemHttpResult>> ListAsync(
        HttpContext http, EverestDbContext db, CompanyClock clock,
        TaskView view = TaskView.Mine, TaskFilter filter = TaskFilter.Open, Domain.Employees.Department? department = null, string? search = null)
    {
        var me = http.User.UserId();
        var today = clock.Today;
        var query = db.Tasks.AsNoTracking();
        query = view switch
        {
            TaskView.Mine => query.Where(t => t.AssigneeId == me),
            TaskView.Created => query.Where(t => t.CreatedById == me),
            _ => query,
        };
        query = filter switch
        {
            TaskFilter.Open => query.Where(t => t.Status != WorkTaskStatus.Done),
            TaskFilter.Overdue => query.Where(t => t.Status == WorkTaskStatus.Open && t.DueOn < today),
            TaskFilter.Awaiting => query.Where(t => t.Status == WorkTaskStatus.AwaitingApproval),
            TaskFilter.Done => query.Where(t => t.Status == WorkTaskStatus.Done),
            _ => query,
        };
        if (department is { } d)
        {
            query = query.Where(t => t.Department == d);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = StudentViews.LikePattern(search);
            query = query.Where(t => EF.Functions.ILike(t.Title, pattern) || EF.Functions.ILike(t.Description!, pattern));
        }

        // What needs doing first: overdue, then by due date (none last), urgent first; finished ones newest first.
        var tasks = await query
            .OrderBy(t => t.Status == WorkTaskStatus.Done)
            .ThenByDescending(t => t.Status == WorkTaskStatus.Open && t.DueOn < today)
            .ThenBy(t => t.DueOn == null)
            .ThenBy(t => t.DueOn)
            .ThenByDescending(t => t.Priority)
            .ThenByDescending(t => t.CompletedAt)
            .ThenByDescending(t => t.CreatedAt)
            .Take(500)
            .ToListAsync();
        return TypedResults.Ok(await RowsAsync(db, tasks, http.User, today));
    }

    private static async Task<List<TaskRow>> RowsAsync(EverestDbContext db, List<WorkTask> tasks, ClaimsPrincipal user, DateOnly today)
    {
        var userIds = tasks.SelectMany(t => new[] { t.AssigneeId, t.CreatedById }).OfType<Guid>().Distinct().ToList();
        var users = await db.Users.Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName);
        var studentIds = tasks.Select(t => t.StudentId).OfType<Guid>().Distinct().ToList();
        // The task is theirs to read; the student or agent it is about shows only to whoever sees them.
        var scope = MarketScope.For(user);
        var students = await scope.Students(db.Students).Where(s => studentIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.FullName);
        var agentIds = tasks.Select(t => t.AgentId).OfType<Guid>().Distinct().ToList();
        var agents = await scope.Agents(db.Agents).Where(a => agentIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id, a => a.FullName);

        NamedRef? Ref(Guid? id, Dictionary<Guid, string> names) =>
            id is { } x && names.TryGetValue(x, out var name) ? new NamedRef(x, name) : null;

        return tasks.Select(t => new TaskRow(
            t.Id, t.Title, t.Description, t.Department, t.Priority, t.Status, t.DueOn, t.IsOverdueOn(today), t.RequiresApproval,
            Ref(t.AssigneeId, users), Ref(t.CreatedById, users)!, Ref(t.StudentId, students), Ref(t.AgentId, agents),
            t.ReturnNote, t.CreatedAt, t.CompletedAt,
            CanManage(t, user) && MayGive(user) && t.Status != WorkTaskStatus.Done, CanComplete(t, user), CanApprove(t, user))).ToList();
    }

    private static async Task<TaskRow> RowAsync(EverestDbContext db, WorkTask task, ClaimsPrincipal user, DateOnly today) =>
        (await RowsAsync(db, [task], user, today)).Single();

    private static async Task<Ok<TasksSummary>> SummaryAsync(HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        var me = http.User.UserId();
        var today = clock.Today;
        var since = clock.Now.AddDays(-30);
        var open = db.Tasks.Where(t => t.Status != WorkTaskStatus.Done);
        var awaiting = db.Tasks.Where(t => t.Status == WorkTaskStatus.AwaitingApproval);
        if (!IsAdmin(http.User))
        {
            awaiting = awaiting.Where(t => t.CreatedById == me);
        }

        var byDepartment = await db.Tasks
            .Where(t => t.Status != WorkTaskStatus.Done || t.CompletedAt >= since)
            .GroupBy(t => t.Department)
            .Select(g => new DepartmentProgress(g.Key, g.Count(t => t.Status == WorkTaskStatus.Done), g.Count()))
            .ToListAsync();

        return TypedResults.Ok(new TasksSummary(
            await open.CountAsync(),
            await open.CountAsync(t => t.Status == WorkTaskStatus.Open && t.DueOn < today),
            await awaiting.CountAsync(),
            await open.CountAsync(t => t.AssigneeId == me && t.Status == WorkTaskStatus.Open),
            byDepartment.OrderByDescending(d => d.Total).ToList()));
    }

    /// <summary>People a task can be given to: active admins and staff.</summary>
    private static async Task<Ok<List<NamedRef>>> AssigneesAsync(EverestDbContext db) =>
        TypedResults.Ok(await CompanyUsers(db).OrderBy(u => u.FullName).Select(u => new NamedRef(u.Id, u.FullName)).ToListAsync());

    internal static IQueryable<ApplicationUser> CompanyUsers(EverestDbContext db) =>
        from u in db.Users
        join ur in db.UserRoles on u.Id equals ur.UserId
        join r in db.Roles on ur.RoleId equals r.Id
        where u.IsActive && (r.Name == Roles.Admin || r.Name == Roles.Staff)
        select u;

    private static async Task<ValidationProblem?> CheckAsync(SaveTaskRequest r, EverestDbContext db, ClaimsPrincipal user, WorkTask? existing = null)
    {
        if (r.AssigneeId is { } a && !await CompanyUsers(db).AnyAsync(u => u.Id == a))
        {
            return Problems.Validation("assigneeId", "Tasks can only be given to active company users.");
        }

        var scope = MarketScope.For(user);
        if (r.StudentId is { } s && s != existing?.StudentId && !await MarketScope.OfStudent(db, scope, s))
        {
            return Problems.Validation("studentId", "Student not found.");
        }

        if (r.AgentId is { } g && g != existing?.AgentId && !await MarketScope.OfAgent(db, scope, g))
        {
            return Problems.Validation("agentId", "Agent not found.");
        }

        return null;
    }

    private static async Task<Results<Created<TaskRow>, ForbidHttpResult, ValidationProblem>> CreateAsync(
        SaveTaskRequest r, HttpContext http, EverestDbContext db, CompanyClock clock, Notifier notifier)
    {
        if (!MayGive(http.User))
        {
            return TypedResults.Forbid();
        }

        if (await CheckAsync(r, db, http.User) is { } problem)
        {
            return problem;
        }

        WorkTask task;
        try
        {
            task = new WorkTask(r.Title, r.Department, http.User.UserId(), r.AssigneeId, r.DueOn, r.Priority, r.RequiresApproval);
            task.Update(r.Title, r.Description, r.Department, r.AssigneeId, r.DueOn, r.Priority, r.RequiresApproval, r.StudentId, r.AgentId);
        }
        catch (DomainException ex)
        {
            return Problems.Validation("task", ex);
        }

        db.Tasks.Add(task);
        await db.SaveChangesAsync();
        await NotifyAssignedAsync(task, http, db, notifier);
        return TypedResults.Created($"/api/tasks/{task.Id}", await RowAsync(db, task, http.User, clock.Today));
    }

    private static async Task<Results<Ok<TaskRow>, NotFound, ForbidHttpResult, ValidationProblem>> UpdateAsync(
        Guid id, SaveTaskRequest r, HttpContext http, EverestDbContext db, CompanyClock clock, Notifier notifier)
    {
        var task = await db.Tasks.SingleOrDefaultAsync(t => t.Id == id);
        if (task is null)
        {
            return TypedResults.NotFound();
        }

        if (!CanManage(task, http.User) || !MayGive(http.User))
        {
            return TypedResults.Forbid();
        }

        if (await CheckAsync(r, db, http.User, task) is { } problem)
        {
            return problem;
        }

        var previousAssignee = task.AssigneeId;
        try
        {
            task.Update(r.Title, r.Description, r.Department, r.AssigneeId, r.DueOn, r.Priority, r.RequiresApproval, r.StudentId, r.AgentId);
        }
        catch (DomainException ex)
        {
            return Problems.Validation("task", ex);
        }

        await db.SaveChangesAsync();
        if (task.AssigneeId != previousAssignee)
        {
            await NotifyAssignedAsync(task, http, db, notifier);
        }

        return TypedResults.Ok(await RowAsync(db, task, http.User, clock.Today));
    }

    private static async Task<Results<NoContent, NotFound, ForbidHttpResult>> DeleteAsync(Guid id, HttpContext http, EverestDbContext db)
    {
        var task = await db.Tasks.SingleOrDefaultAsync(t => t.Id == id);
        if (task is null)
        {
            return TypedResults.NotFound();
        }

        if (!CanManage(task, http.User))
        {
            return TypedResults.Forbid();
        }

        db.Tasks.Remove(task);
        await db.SaveChangesAsync();
        return TypedResults.NoContent();
    }

    private static async Task<Results<Ok<TaskRow>, NotFound, ForbidHttpResult, ValidationProblem, ProblemHttpResult>> StepAsync(
        Guid id, HttpContext http, EverestDbContext db, CompanyClock clock, Notifier notifier, Step step, string? note = null)
    {
        var task = await db.Tasks.SingleOrDefaultAsync(t => t.Id == id);
        if (task is null)
        {
            return TypedResults.NotFound();
        }

        var user = http.User;
        var me = user.UserId();
        var allowed = step switch
        {
            Step.Complete => CanManage(task, user) || task.AssigneeId == me,
            Step.Approve or Step.Return => CanManage(task, user) && (task.CompletedById != me || task.CreatedById == me),
            _ => CanManage(task, user) || task.AssigneeId == me,
        };
        if (!allowed)
        {
            return TypedResults.Forbid();
        }

        if (step == Step.Return && string.IsNullOrWhiteSpace(note))
        {
            return Problems.Validation("note", "Say why the task is sent back.");
        }

        try
        {
            switch (step)
            {
                case Step.Complete:
                    task.Complete(me, clock.Now);
                    break;
                case Step.Approve:
                    task.Approve(me, clock.Now);
                    break;
                case Step.Return:
                    task.Return(note!, me, clock.Now);
                    break;
                default:
                    task.Reopen();
                    break;
            }

            await db.SaveChangesAsync();
        }
        catch (Exception ex) when (ex is DomainException or DbUpdateConcurrencyException)
        {
            // Someone else already moved it (finished, approved, returned): reload and look again.
            return Problems.Conflict("task_changed", "The task was just changed by someone else.");
        }

        var by = await db.Users.Where(u => u.Id == me).Select(u => u.FullName).SingleAsync();
        var data = new Dictionary<string, string> { ["title"] = task.Title, ["by"] = by };
        switch (step)
        {
            case Step.Complete when task.Status == WorkTaskStatus.AwaitingApproval && task.CreatedById != me:
                await notifier.ToUsersAsync([task.CreatedById], NotificationType.TaskAwaitingApproval, data, "/tasks?view=Created&filter=Awaiting");
                break;
            case Step.Complete when task.CreatedById != me:
                await notifier.ToUsersAsync([task.CreatedById], NotificationType.TaskCompleted, data, "/tasks?view=Created&filter=Done");
                break;
            case Step.Approve when task.AssigneeId is { } a && a != me:
                await notifier.ToUsersAsync([a], NotificationType.TaskApproved, data, "/tasks?filter=Done");
                break;
            case Step.Return when task.AssigneeId is { } a && a != me:
                data["note"] = task.ReturnNote!;
                await notifier.ToUsersAsync([a], NotificationType.TaskReturned, data, "/tasks");
                break;
        }

        return TypedResults.Ok(await RowAsync(db, task, user, clock.Today));
    }

    private static async Task NotifyAssignedAsync(WorkTask task, HttpContext http, EverestDbContext db, Notifier notifier)
    {
        var me = http.User.UserId();
        if (task.AssigneeId is not { } assignee || assignee == me)
        {
            return;
        }

        var by = await db.Users.Where(u => u.Id == me).Select(u => u.FullName).SingleAsync();
        var data = new Dictionary<string, string> { ["title"] = task.Title, ["by"] = by };
        if (task.DueOn is { } due)
        {
            data["date"] = due.ToString("yyyy-MM-dd");
        }

        await notifier.ToUsersAsync([assignee], NotificationType.TaskAssigned, data, "/tasks");
    }
}
