using System.Security.Claims;
using Everest.Api.Auth;
using Everest.Api.Common;
using Everest.Api.Notifications;
using Everest.Api.Students;
using Everest.Api.Tasks;
using Everest.Api.Users;
using Everest.Domain.Access;
using Everest.Domain.Common;
using Everest.Domain.Employees;
using Everest.Domain.Notifications;
using Everest.Domain.Tasks;
using Everest.Domain.Treasury;
using Everest.Infrastructure.Identity;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Everest.Api.Employees;

public record SaveAssetRequest(AssetKind Kind, string? Name, string? Identifier, DateOnly? GivenOn, string? Note);

public record ReturnAssetRequest(DateOnly? ReturnedOn, string? Note);

public record AssetRow(
    Guid Id, AssetKind Kind, string Name, string? Identifier, DateOnly GivenOn, DateOnly? ReturnedOn, string? ReturnNote,
    NamedRef? ReturnedTo, string? Note);

public record OpenDepartureRequest(DateOnly LastDay, string? Reason);

/// <param name="Decision">Stop or Handover.</param>
/// <param name="HandoverUntil">For a handover: when the account stops by itself.</param>
/// <param name="Permissions">For a handover: all the account may still do, out of its position's permissions.</param>
public record DecideDepartureRequest(DepartureDecision Decision, string? Note, DateTimeOffset? HandoverUntil, List<string>? Permissions);

public record ReassignTasksRequest(Guid ToUserId);

public record CloseDepartureRequest(string? Note);

/// <summary>An open balance in the treasury between the company and the leaving employee.</summary>
public record DepartureMoney(Guid Id, string Reason, decimal Balance, Currency Currency, DateOnly? DueOn);

/// <summary>
/// What the leaving employee still holds, and the money open between them and the company. Assets, tasks, custodies
/// and what they owe the company must be cleared before the departure closes.
/// </summary>
public record DepartureChecklist(
    List<AssetRow> AssetsHeld,
    List<NamedRef> OpenTasks,
    /// <summary>Custodies and safes of company money still in their name.</summary>
    List<NamedRef> CashLocations,
    /// <summary>Permissions given to them on top of their position's: taken back when the departure closes.</summary>
    int ExtraPermissions,
    /// <summary>Students they are responsible for: handed to someone else from here.</summary>
    int Students,
    /// <summary>How many debts and advances they still owe the company (R09-04).</summary>
    int OwesCompany,
    /// <summary>Those, one by one: for whoever sees the treasury, null for anyone else.</summary>
    List<DepartureMoney>? OwedByThem,
    /// <summary>What the company still owes them, their unpaid pay included. Shown, and holds nothing.</summary>
    List<DepartureMoney>? OwedToThem,
    bool Settled);

public record DepartureView(
    Guid Id,
    NamedRef Employee,
    /// <summary>The employee's account, if they have one.</summary>
    Guid? UserId,
    string? Position,
    bool AccountActive,
    DateOnly LastDay,
    string? Reason,
    NamedRef OpenedBy,
    DateTimeOffset OpenedAt,
    DepartureStatus Status,
    DepartureDecision Decision,
    NamedRef? DecidedBy,
    DateTimeOffset? DecidedAt,
    string? DecisionNote,
    DateTimeOffset? HandoverUntil,
    List<string> HandoverPermissions,
    /// <summary>The handover time ran out: the account no longer works.</summary>
    bool HandoverOver,
    NamedRef? ClosedBy,
    DateTimeOffset? ClosedAt,
    string? SettlementNote,
    DepartureChecklist Checklist,
    /// <summary>What the position holds: the most a handover can leave.</summary>
    List<string> PositionPermissions);

/// <summary>
/// What an employee holds, and their leaving (owner spec R09-04). The management decides on the account: stopped at
/// once, or kept narrow and temporary for the handover. The departure closes only when devices, accounts and keys
/// are given back, open tasks handed on, custodies closed and what they owe the company paid back or set against
/// what it owes them. The employee's record stays.
/// </summary>
internal static class DepartureEndpoints
{
    public static void MapDepartureEndpoints(this IEndpointRouteBuilder api)
    {
        var employees = api.MapGroup("/employees").WithTags("Departures").RequireAuthorization(Policies.Admin);
        employees.MapGet("/{id:guid}/assets", AssetsAsync);
        employees.MapPost("/{id:guid}/assets", AddAssetAsync);
        employees.MapGet("/{id:guid}/departure", OfEmployeeAsync);
        employees.MapPost("/{id:guid}/departure", OpenAsync);

        var assets = api.MapGroup("/employee-assets").WithTags("Departures").RequireAuthorization(Policies.Admin);
        assets.MapPut("/{id:guid}", UpdateAssetAsync);
        assets.MapPost("/{id:guid}/return", ReturnAssetAsync);

        var departures = api.MapGroup("/departures").WithTags("Departures").RequireAuthorization(Policies.Admin);
        departures.MapGet("/", OpenListAsync);
        departures.MapPost("/{id:guid}/decide", DecideAsync);
        departures.MapPost("/{id:guid}/reassign-tasks", ReassignTasksAsync);
        departures.MapPost("/{id:guid}/reassign-students", ReassignStudentsAsync);
        departures.MapPost("/{id:guid}/complete", CompleteAsync);
        departures.MapPost("/{id:guid}/cancel", CancelAsync);
    }

    // ---- What the employee holds ----

    private static async Task<Results<Ok<List<AssetRow>>, NotFound>> AssetsAsync(Guid id, EverestDbContext db)
    {
        if (!await db.Employees.AnyAsync(e => e.Id == id))
        {
            return TypedResults.NotFound();
        }

        var assets = await db.EmployeeAssets.AsNoTracking().Where(a => a.EmployeeId == id)
            .OrderBy(a => a.ReturnedOn != null).ThenBy(a => a.GivenOn).ThenBy(a => a.CreatedAt).ToListAsync();
        return TypedResults.Ok(await RowsAsync(db, assets));
    }

    private static async Task<Results<Created<AssetRow>, NotFound, ValidationProblem>> AddAssetAsync(
        Guid id, SaveAssetRequest request, HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        if (!await db.Employees.AnyAsync(e => e.Id == id))
        {
            return TypedResults.NotFound();
        }

        var givenOn = request.GivenOn ?? clock.Today;
        if (givenOn > clock.Today)
        {
            return Problems.Validation("givenOn", "It can't be handed over in the future.");
        }

        EmployeeAsset asset;
        try
        {
            asset = new EmployeeAsset(id, request.Kind, request.Name, request.Identifier, givenOn, request.Note, http.User.UserId());
        }
        catch (DomainException ex)
        {
            return Problems.Validation("name", ex);
        }

        db.EmployeeAssets.Add(asset);
        await db.SaveChangesAsync();
        return TypedResults.Created($"/api/employee-assets/{asset.Id}", (await RowsAsync(db, [asset]))[0]);
    }

    private static async Task<Results<Ok<AssetRow>, NotFound, ValidationProblem, ProblemHttpResult>> UpdateAssetAsync(
        Guid id, SaveAssetRequest request, EverestDbContext db)
    {
        var asset = await db.EmployeeAssets.SingleOrDefaultAsync(a => a.Id == id);
        if (asset is null)
        {
            return TypedResults.NotFound();
        }

        if (!asset.IsHeld)
        {
            return Problems.Conflict("already_returned", "It was already given back.");
        }

        try
        {
            asset.Update(request.Kind, request.Name, request.Identifier, request.Note);
        }
        catch (DomainException ex)
        {
            return Problems.Validation("name", ex);
        }

        await db.SaveChangesAsync();
        return TypedResults.Ok((await RowsAsync(db, [asset]))[0]);
    }

    private static async Task<Results<Ok<AssetRow>, NotFound, ValidationProblem, ProblemHttpResult>> ReturnAssetAsync(
        Guid id, ReturnAssetRequest request, HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        var asset = await db.EmployeeAssets.SingleOrDefaultAsync(a => a.Id == id);
        if (asset is null)
        {
            return TypedResults.NotFound();
        }

        if (!asset.IsHeld)
        {
            return Problems.Conflict("already_returned", "It was already given back.");
        }

        // The checklist a departure closes on: someone else confirms what one gave back.
        if (await db.Employees.AnyAsync(e => e.Id == asset.EmployeeId && e.UserId == http.User.UserId()))
        {
            return Problems.Forbidden("own_asset", "Someone else confirms what you gave back.");
        }

        var on = request.ReturnedOn ?? clock.Today;
        if (on > clock.Today)
        {
            return Problems.Validation("returnedOn", "It can't be given back in the future.");
        }

        try
        {
            asset.Return(on, request.Note, http.User.UserId());
        }
        catch (DomainException ex)
        {
            return Problems.Validation("returnedOn", ex);
        }

        await db.SaveChangesAsync();
        return TypedResults.Ok((await RowsAsync(db, [asset]))[0]);
    }

    // ---- Leaving ----

    /// <summary>The employee's departure in progress, or their latest one; 204 when they never had one.</summary>
    private static async Task<Results<Ok<DepartureView>, NoContent, NotFound>> OfEmployeeAsync(
        Guid id, HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        if (!await db.Employees.AnyAsync(e => e.Id == id))
        {
            return TypedResults.NotFound();
        }

        var departure = await db.Departures.AsNoTracking().Where(d => d.EmployeeId == id)
            .OrderBy(d => d.Status != DepartureStatus.Open).ThenByDescending(d => d.OpenedAt).FirstOrDefaultAsync();
        return departure is null ? TypedResults.NoContent() : TypedResults.Ok(await ViewAsync(db, departure, clock.Now, http.User));
    }

    /// <summary>Departures in progress, the earliest last day first.</summary>
    private static async Task<Ok<List<DepartureView>>> OpenListAsync(HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        var open = await db.Departures.AsNoTracking().Where(d => d.Status == DepartureStatus.Open).OrderBy(d => d.LastDay).ToListAsync();
        var views = new List<DepartureView>();
        foreach (var departure in open)
        {
            views.Add(await ViewAsync(db, departure, clock.Now, http.User));
        }

        return TypedResults.Ok(views);
    }

    private static async Task<Results<Created<DepartureView>, NotFound, ValidationProblem, ProblemHttpResult>> OpenAsync(
        Guid id, OpenDepartureRequest request, HttpContext http, EverestDbContext db, CompanyClock clock, Notifier notifier)
    {
        var employee = await db.Employees.SingleOrDefaultAsync(e => e.Id == id);
        if (employee is null)
        {
            return TypedResults.NotFound();
        }

        if (await RefusalAsync(http.User, db, employee.UserId) is { } refusal)
        {
            return refusal;
        }

        if (employee.Status == EmployeeStatus.Left)
        {
            return Problems.Conflict("already_left", "This employee has already left.");
        }

        if (request.LastDay < employee.HiredOn)
        {
            return Problems.Validation("lastDay", "The last day can't be before the hire date.");
        }

        Departure departure;
        try
        {
            departure = new Departure(id, request.LastDay, request.Reason, http.User.UserId(), clock.Now);
            db.Departures.Add(departure);
            await db.SaveChangesAsync();
        }
        catch (DomainException ex)
        {
            return Problems.Validation("reason", ex);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return Problems.Conflict("departure_open", "This employee's departure is already in progress.");
        }

        // The management decides on the account (R09-04).
        await notifier.ToPositionsAsync([Positions.Ceo, Positions.Deputy], NotificationType.DepartureOpened,
            new Dictionary<string, string> { ["employee"] = employee.FullName, ["date"] = request.LastDay.ToString("yyyy-MM-dd") },
            $"/employees/{id}", http.User.UserId());
        return TypedResults.Created($"/api/employees/{id}/departure", await ViewAsync(db, departure, clock.Now, http.User));
    }

    /// <summary>
    /// The management's decision on the account: stop it now, or keep a narrow scope until a set time for the handover.
    /// It can be changed while the departure is open (e.g. cut a handover short).
    /// </summary>
    private static async Task<Results<Ok<DepartureView>, NotFound, ValidationProblem, ProblemHttpResult>> DecideAsync(
        Guid id, DecideDepartureRequest request, HttpContext http, EverestDbContext db, CompanyClock clock,
        UserManager<ApplicationUser> userManager)
    {
        var departure = await db.Departures.SingleOrDefaultAsync(d => d.Id == id);
        if (departure is null)
        {
            return TypedResults.NotFound();
        }

        if (!departure.IsOpen)
        {
            return Problems.Conflict("departure_closed", "This departure is already closed.");
        }

        var userId = await db.Employees.Where(e => e.Id == departure.EmployeeId).Select(e => e.UserId).SingleAsync();
        var user = userId is { } uid ? await userManager.FindByIdAsync(uid.ToString()) : null;
        if (await RefusalAsync(http.User, db, userId) is { } refusal)
        {
            return refusal;
        }

        await using var tx = await db.Database.BeginTransactionAsync();
        try
        {
            switch (request.Decision)
            {
                case DepartureDecision.Stop:
                    if (user is not null && await IsLastActiveAdminAsync(userManager, user))
                    {
                        return Problems.Conflict("last_admin", "There must always be at least one active admin.");
                    }

                    departure.Stop(http.User.UserId(), clock.Now, request.Note);
                    break;

                case DepartureDecision.Handover:
                    if (user is null)
                    {
                        return Problems.Conflict("no_account", "This employee has no account to keep for a handover.");
                    }

                    if (request.HandoverUntil is not { } until)
                    {
                        return Problems.Validation("handoverUntil", "Say when the handover ends.");
                    }

                    var scope = (request.Permissions ?? []).Distinct().ToList();
                    if (scope.Except(Permissions.For(user.Position)).Any())
                    {
                        return Problems.Validation("permissions", "A handover only keeps part of what the position already does.");
                    }

                    departure.AllowHandover(http.User.UserId(), clock.Now, until, scope, request.Note);
                    break;

                default:
                    return Problems.Validation("decision", "Choose to stop the account or to allow a handover.");
            }
        }
        catch (DomainException ex)
        {
            return Problems.Validation(request.Decision == DepartureDecision.Handover ? "handoverUntil" : "note", ex);
        }

        await db.SaveChangesAsync();
        if (user is not null)
        {
            // Stopped accounts can't sign in; a handover needs the account working. Either way open sessions start over.
            user.IsActive = departure.Decision == DepartureDecision.Handover;
            await userManager.UpdateAsync(user);
            await userManager.UpdateSecurityStampAsync(user);
        }

        await tx.CommitAsync();
        return TypedResults.Ok(await ViewAsync(db, departure, clock.Now, http.User));
    }

    /// <summary>Hands the employee's unfinished tasks to someone else.</summary>
    private static async Task<Results<Ok<DepartureView>, NotFound, ValidationProblem, ProblemHttpResult>> ReassignTasksAsync(
        Guid id, ReassignTasksRequest request, HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        var departure = await db.Departures.SingleOrDefaultAsync(d => d.Id == id);
        if (departure is null)
        {
            return TypedResults.NotFound();
        }

        if (!departure.IsOpen)
        {
            return Problems.Conflict("departure_closed", "This departure is already closed.");
        }

        var userId = await db.Employees.Where(e => e.Id == departure.EmployeeId).Select(e => e.UserId).SingleAsync();
        if (request.ToUserId == userId || !await TaskEndpoints.CompanyUsers(db).AnyAsync(u => u.Id == request.ToUserId))
        {
            return Problems.Validation("toUserId", "Choose another active employee.");
        }

        if (userId is { } uid)
        {
            var tasks = await db.Tasks.Where(t => t.AssigneeId == uid && t.Status == WorkTaskStatus.Open).ToListAsync();
            foreach (var task in tasks)
            {
                task.Reassign(request.ToUserId);
            }

            await db.SaveChangesAsync();
        }

        return TypedResults.Ok(await ViewAsync(db, departure, clock.Now, http.User));
    }

    /// <summary>Every student in their name goes to one other employee.</summary>
    private static async Task<Results<Ok<DepartureView>, NotFound, ValidationProblem, ProblemHttpResult>> ReassignStudentsAsync(
        Guid id, ReassignTasksRequest request, HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        var departure = await db.Departures.SingleOrDefaultAsync(d => d.Id == id);
        if (departure is null)
        {
            return TypedResults.NotFound();
        }

        if (!departure.IsOpen)
        {
            return Problems.Conflict("departure_closed", "This departure is already closed.");
        }

        var userId = await db.Employees.Where(e => e.Id == departure.EmployeeId).Select(e => e.UserId).SingleAsync();
        if (request.ToUserId == userId || !await TaskEndpoints.CompanyUsers(db).AnyAsync(u => u.Id == request.ToUserId))
        {
            return Problems.Validation("toUserId", "Choose another active employee.");
        }

        if (userId is { } uid)
        {
            foreach (var student in await db.Students.Include(s => s.Responsibles).Where(s => s.ResponsibleId == uid).ToListAsync())
            {
                student.SetResponsible(request.ToUserId, http.User.UserId(), clock.Now);
            }

            await db.SaveChangesAsync();
        }

        return TypedResults.Ok(await ViewAsync(db, departure, clock.Now, http.User));
    }

    /// <summary>
    /// Closes it once nothing is left with the employee: they are marked as left on their last day, the account stops
    /// and the extra permissions they held end. Their record and everything they did stay.
    /// </summary>
    private static async Task<Results<Ok<DepartureView>, NotFound, ValidationProblem, ProblemHttpResult>> CompleteAsync(
        Guid id, CloseDepartureRequest request, HttpContext http, EverestDbContext db, CompanyClock clock,
        UserManager<ApplicationUser> userManager)
    {
        var departure = await db.Departures.SingleOrDefaultAsync(d => d.Id == id);
        if (departure is null)
        {
            return TypedResults.NotFound();
        }

        if (!departure.IsOpen)
        {
            return Problems.Conflict("departure_closed", "This departure is already closed.");
        }

        if (departure.Decision == DepartureDecision.Pending)
        {
            return Problems.Conflict("not_decided", "The management decides on the account first.");
        }

        var employee = await db.Employees.SingleAsync(e => e.Id == departure.EmployeeId);
        // Closing stops the account for good.
        if (await RefusalAsync(http.User, db, employee.UserId) is { } refusal)
        {
            return refusal;
        }

        var checklist = await ChecklistAsync(db, employee.Id, employee.UserId, clock.Now, http.User);
        // What they owe the company holds the close like anything else they hold (R09-04). Only the CEO lets them go
        // owing, and in writing: nothing is forgiven, the debt stays open in the treasury under their name.
        var holding = checklist.AssetsHeld.Count > 0 || checklist.OpenTasks.Count > 0 || checklist.CashLocations.Count > 0;
        var letGo = !holding && http.User.Can(Permissions.ApprovePayroll) && !string.IsNullOrWhiteSpace(request.Note);
        if (!checklist.Settled && !letGo)
        {
            return Problems.Conflict("not_settled",
                "Something is still with the employee: devices, accounts or keys, open tasks, a custody, or money they owe the company.",
                new Dictionary<string, object?>
                {
                    ["assets"] = checklist.AssetsHeld.Count,
                    ["tasks"] = checklist.OpenTasks.Count,
                    ["cashLocations"] = checklist.CashLocations.Count,
                    ["owed"] = checklist.OwesCompany,
                });
        }

        var user = employee.UserId is { } uid ? await userManager.FindByIdAsync(uid.ToString()) : null;
        if (user is { IsActive: true } && await IsLastActiveAdminAsync(userManager, user))
        {
            return Problems.Conflict("last_admin", "There must always be at least one active admin.");
        }

        await using var tx = await db.Database.BeginTransactionAsync();
        try
        {
            departure.Complete(http.User.UserId(), clock.Now, request.Note);
            employee.MarkLeft(departure.LastDay);
        }
        catch (DomainException ex)
        {
            return Problems.Validation("note", ex);
        }

        if (user is not null)
        {
            // What they gave others stays: it belongs to the job, and the management can take it back.
            foreach (var extra in await db.ExtraPermissions.Where(p => p.UserId == user.Id && p.RevokedAt == null).ToListAsync())
            {
                extra.Revoke(http.User.UserId(), clock.Now);
            }
        }

        await db.SaveChangesAsync();
        if (user is { IsActive: true })
        {
            user.IsActive = false;
            await userManager.UpdateAsync(user);
            await userManager.UpdateSecurityStampAsync(user);
        }

        await tx.CommitAsync();
        return TypedResults.Ok(await ViewAsync(db, departure, clock.Now, http.User));
    }

    /// <summary>The employee stays after all. An account the decision stopped is turned back on.</summary>
    private static async Task<Results<Ok<DepartureView>, NotFound, ValidationProblem, ProblemHttpResult>> CancelAsync(
        Guid id, CloseDepartureRequest request, HttpContext http, EverestDbContext db, CompanyClock clock,
        UserManager<ApplicationUser> userManager)
    {
        var departure = await db.Departures.SingleOrDefaultAsync(d => d.Id == id);
        if (departure is null)
        {
            return TypedResults.NotFound();
        }

        if (!departure.IsOpen)
        {
            return Problems.Conflict("departure_closed", "This departure is already closed.");
        }

        // Calling it off gives a stopped or narrowed account everything back.
        var userId = await db.Employees.Where(e => e.Id == departure.EmployeeId).Select(e => e.UserId).SingleAsync();
        if (await RefusalAsync(http.User, db, userId) is { } refusal)
        {
            return refusal;
        }

        var stopped = departure.Decision == DepartureDecision.Stop;
        try
        {
            departure.Cancel(http.User.UserId(), clock.Now, request.Note);
        }
        catch (DomainException ex)
        {
            return Problems.Validation("note", ex);
        }

        await using var tx = await db.Database.BeginTransactionAsync();
        await db.SaveChangesAsync();
        if (stopped && userId is { } uid && await userManager.FindByIdAsync(uid.ToString()) is { IsActive: false } user)
        {
            user.IsActive = true;
            await userManager.UpdateAsync(user);
        }

        await tx.CommitAsync();
        return TypedResults.Ok(await ViewAsync(db, departure, clock.Now, http.User));
    }

    // ---- Shared ----

    private static async Task<bool> IsLastActiveAdminAsync(UserManager<ApplicationUser> userManager, ApplicationUser user) =>
        await userManager.IsInRoleAsync(user, Roles.Admin)
        && !(await userManager.GetUsersInRoleAsync(Roles.Admin)).Any(a => a.Id != user.Id && a.IsActive);

    private static async Task<DepartureChecklist> ChecklistAsync(
        EverestDbContext db, Guid employeeId, Guid? userId, DateTimeOffset now, ClaimsPrincipal viewer)
    {
        var held = await db.EmployeeAssets.AsNoTracking().Where(a => a.EmployeeId == employeeId && a.ReturnedOn == null)
            .OrderBy(a => a.GivenOn).ToListAsync();
        var assets = await RowsAsync(db, held);
        var seesMoney = viewer.Can(Permissions.ViewTreasury);
        if (userId is not { } uid)
        {
            return new DepartureChecklist(assets, [], [], 0, 0, 0, seesMoney ? [] : null, seesMoney ? [] : null, assets.Count == 0);
        }

        var tasks = await db.Tasks.Where(t => t.AssigneeId == uid && t.Status == WorkTaskStatus.Open)
            .OrderBy(t => t.DueOn).Select(t => new NamedRef(t.Id, t.Title)).ToListAsync();
        var cash = await db.CashLocations.Where(l => l.HolderId == uid && l.ClosedOn == null)
            .OrderBy(l => l.Name).Select(l => new NamedRef(l.Id, l.Name)).ToListAsync();
        var extra = await db.ExtraPermissions.CountAsync(p => p.UserId == uid && p.RevokedAt == null);
        var students = await db.Students.CountAsync(s => s.ResponsibleId == uid);
        // The money open between them and the company (R09-04). An employee is named on a debt by their account, so one
        // without an account has none. The figures are the treasury's: only whoever sees it reads them here.
        var money = await db.Obligations.AsNoTracking()
            .Where(o => o.PartyKind == PartyKind.Employee && o.PartyId == uid && o.CancelledAt == null && o.Amount > o.Settled)
            .OrderBy(o => o.OpenedOn)
            .ToListAsync();
        var owes = money.Count(o => o.Direction == ObligationDirection.OwedToUs);
        List<DepartureMoney>? Rows(ObligationDirection direction) => seesMoney
            ? money.Where(o => o.Direction == direction).Select(o => new DepartureMoney(o.Id, o.Reason, o.Balance, o.Currency, o.DueOn)).ToList()
            : null;
        return new DepartureChecklist(assets, tasks, cash, extra, students, owes,
            Rows(ObligationDirection.OwedToUs), Rows(ObligationDirection.OwedByUs),
            assets.Count == 0 && tasks.Count == 0 && cash.Count == 0 && owes == 0);
    }

    /// <summary>
    /// Whether the user handles the leaving of the employee with this account: starting it, the decision on the
    /// account, closing it, calling it off. Never the employee themself, whatever their position; and what happens to
    /// a manager's account or the CEO's is the CEO's to decide, here as on the accounts page (R11-01). An employee
    /// without an account has none to protect.
    /// </summary>
    internal static async Task<bool> MayHandleAsync(ClaimsPrincipal user, EverestDbContext db, Guid? accountId) =>
        await RefusalAsync(user, db, accountId) is null;

    private static async Task<ProblemHttpResult?> RefusalAsync(ClaimsPrincipal user, EverestDbContext db, Guid? accountId)
    {
        if (accountId is not { } id)
        {
            return null;
        }

        if (id == user.UserId())
        {
            return Problems.Forbidden("own_departure", "Someone else handles your own leaving.");
        }

        var position = await db.Users.Where(u => u.Id == id).Select(u => u.Position).SingleOrDefaultAsync();
        return UserEndpoints.MayManage(user, position) ? null : UserEndpoints.CeoOnly;
    }

    private static async Task<DepartureView> ViewAsync(EverestDbContext db, Departure d, DateTimeOffset now, ClaimsPrincipal viewer)
    {
        var employee = await db.Employees.Where(e => e.Id == d.EmployeeId).Select(e => new { e.Id, e.FullName, e.UserId }).SingleAsync();
        var account = employee.UserId is { } uid
            ? await db.Users.Where(u => u.Id == uid).Select(u => new { u.Position, u.IsActive }).SingleOrDefaultAsync()
            : null;
        var ids = new[] { d.OpenedById, d.DecidedById ?? d.OpenedById, d.ClosedById ?? d.OpenedById }.Distinct().ToList();
        var names = await db.Users.Where(u => ids.Contains(u.Id)).Select(u => new { u.Id, u.FullName }).ToDictionaryAsync(u => u.Id, u => u.FullName);
        NamedRef Person(Guid id) => new(id, names.GetValueOrDefault(id, ""));

        return new DepartureView(
            d.Id, new NamedRef(employee.Id, employee.FullName), employee.UserId, account?.Position, account?.IsActive ?? false,
            d.LastDay, d.Reason, Person(d.OpenedById), d.OpenedAt, d.Status, d.Decision,
            d.DecidedById is { } by ? Person(by) : null, d.DecidedAt, d.DecisionNote,
            d.HandoverUntil, d.HandoverPermissions,
            d.IsOpen && d.Decision == DepartureDecision.Handover && d.BlocksAccess(now),
            d.ClosedById is { } cb ? Person(cb) : null, d.ClosedAt, d.SettlementNote,
            await ChecklistAsync(db, employee.Id, employee.UserId, now, viewer),
            Permissions.For(account?.Position).ToList());
    }

    private static async Task<List<AssetRow>> RowsAsync(EverestDbContext db, List<EmployeeAsset> assets)
    {
        var ids = assets.Where(a => a.ReturnedToId != null).Select(a => a.ReturnedToId!.Value).Distinct().ToList();
        var names = ids.Count == 0
            ? []
            : await db.Users.Where(u => ids.Contains(u.Id)).Select(u => new { u.Id, u.FullName }).ToDictionaryAsync(u => u.Id, u => u.FullName);
        return assets.Select(a => new AssetRow(
                a.Id, a.Kind, a.Name, a.Identifier, a.GivenOn, a.ReturnedOn, a.ReturnNote,
                a.ReturnedToId is { } to ? new NamedRef(to, names.GetValueOrDefault(to, "")) : null, a.Note))
            .ToList();
    }
}
