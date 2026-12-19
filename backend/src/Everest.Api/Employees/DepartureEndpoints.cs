using System.Security.Claims;
using Everest.Api.Audit;
using Everest.Api.Auth;
using Everest.Api.Common;
using Everest.Api.Notifications;
using Everest.Api.Students;
using Everest.Api.Tasks;
using Everest.Domain.Access;
using Everest.Domain.Common;
using Everest.Domain.Employees;
using Everest.Domain.Notifications;
using Everest.Domain.Tasks;
using Everest.Infrastructure.Identity;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Employees;

/// <summary>
/// What an employee holds and their departure file (owner spec R09-04). HR tracks devices, outside accounts and keys,
/// and opens the file when someone leaves. The management then decides on the account: stopped at once, or kept narrow
/// and temporary for the handover. The file closes only when everything was given back and the open work handed over;
/// the employee's record stays for all they did.
/// </summary>
internal static class DepartureEndpoints
{
    public static void MapDepartureEndpoints(this IEndpointRouteBuilder api)
    {
        var assets = api.MapGroup("/employees/{employeeId:guid}/assets").WithTags("Employee assets").RequireAuthorization(Policies.Hr);
        assets.MapGet("/", AssetsAsync);
        assets.MapPost("/", AddAssetAsync);

        var asset = api.MapGroup("/employee-assets/{id:guid}").WithTags("Employee assets").RequireAuthorization(Policies.Hr);
        asset.MapPut("/", UpdateAssetAsync);
        asset.MapPost("/return", ReturnAssetAsync);

        api.MapPost("/employees/{employeeId:guid}/departure", OpenAsync).WithTags("Departures").RequireAuthorization(Policies.Hr);

        var departures = api.MapGroup("/departures").WithTags("Departures").RequireAuthorization(Policies.Hr);
        departures.MapGet("/", ListAsync);
        departures.MapGet("/{id:guid}", GetAsync).AuditView("Departure");
        departures.MapPost("/{id:guid}/tasks/reassign", ReassignTasksAsync);

        // The decision on the account, and closing the file, are the management's.
        var decide = api.MapGroup("/departures").WithTags("Departures").RequireAuthorization(Policies.Admin);
        decide.MapPost("/{id:guid}/stop", StopAsync);
        decide.MapPost("/{id:guid}/handover", AllowHandoverAsync);
        decide.MapPost("/{id:guid}/complete", CompleteAsync);
        decide.MapPost("/{id:guid}/cancel", CancelAsync);
    }

    // ---- What the employee holds ----

    private static async Task<Results<Ok<List<AssetRow>>, NotFound>> AssetsAsync(Guid employeeId, EverestDbContext db)
    {
        if (!await db.Employees.AnyAsync(e => e.Id == employeeId))
        {
            return TypedResults.NotFound();
        }

        return TypedResults.Ok(await AssetRowsAsync(db, employeeId));
    }

    private static async Task<Results<Created<AssetRow>, NotFound, ValidationProblem>> AddAssetAsync(
        Guid employeeId, SaveAssetRequest request, HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        var employee = await db.Employees.AsNoTracking().SingleOrDefaultAsync(e => e.Id == employeeId);
        if (employee is null)
        {
            return TypedResults.NotFound();
        }

        if (employee.Status != EmployeeStatus.Active)
        {
            return Problems.Validation("employeeId", "This employee has left.");
        }

        var givenOn = request.GivenOn ?? clock.Today;
        if (givenOn > clock.Today)
        {
            return Problems.Validation("givenOn", "It can't be handed over in the future.");
        }

        EmployeeAsset asset;
        try
        {
            asset = new EmployeeAsset(employeeId, request.Kind, request.Name, request.Identifier, givenOn, request.Note, http.User.UserId());
        }
        catch (DomainException ex)
        {
            return Problems.Validation(AssetField(ex), ex.Message);
        }

        db.EmployeeAssets.Add(asset);
        await db.SaveChangesAsync();
        return TypedResults.Created($"/api/employee-assets/{asset.Id}", (await AssetRowsAsync(db, employeeId)).Single(a => a.Id == asset.Id));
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
            await db.SaveChangesAsync();
        }
        catch (DomainException ex)
        {
            return Problems.Validation(AssetField(ex), ex.Message);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Problems.Conflict("changed", "It was just changed by someone else. Reload and try again.");
        }

        return TypedResults.Ok((await AssetRowsAsync(db, asset.EmployeeId)).Single(a => a.Id == id));
    }

    /// <summary>Given back, or settled another way with a note (an outside account closed, a lost key replaced).</summary>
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

        var on = request.ReturnedOn ?? clock.Today;
        if (on > clock.Today)
        {
            return Problems.Validation("returnedOn", "It can't be given back in the future.");
        }

        try
        {
            asset.Return(on, request.Note, http.User.UserId());
            await db.SaveChangesAsync();
        }
        catch (DomainException ex)
        {
            return Problems.Validation(ex.Message.Contains("note", StringComparison.OrdinalIgnoreCase) ? "note" : "returnedOn", ex.Message);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Problems.Conflict("already_returned", "It was just given back by someone else.");
        }

        return TypedResults.Ok((await AssetRowsAsync(db, asset.EmployeeId)).Single(a => a.Id == id));
    }

    private static string AssetField(DomainException ex) =>
        ex.Message.Contains("kind", StringComparison.OrdinalIgnoreCase) ? "kind"
        : ex.Message.Contains("identifier", StringComparison.OrdinalIgnoreCase) ? "identifier"
        : ex.Message.Contains("note", StringComparison.OrdinalIgnoreCase) ? "note"
        : "name";

    /// <summary>What they still hold first, then what was given back, newest first.</summary>
    private static async Task<List<AssetRow>> AssetRowsAsync(EverestDbContext db, Guid employeeId)
    {
        var assets = await db.EmployeeAssets.AsNoTracking().Where(a => a.EmployeeId == employeeId)
            .OrderBy(a => a.ReturnedOn != null).ThenByDescending(a => a.GivenOn).ThenBy(a => a.Name)
            .ToListAsync();
        var names = await NamesAsync(db, assets.Where(a => a.ReturnedToId != null).Select(a => a.ReturnedToId!.Value));
        return assets.Select(a => new AssetRow(
                a.Id, a.EmployeeId, a.Kind, a.Name, a.Identifier, a.GivenOn, a.Note, a.IsHeld, a.ReturnedOn, a.ReturnNote,
                a.ReturnedToId is { } to ? new NamedRef(to, names.GetValueOrDefault(to, "")) : null))
            .ToList();
    }

    // ---- The departure file ----

    private static async Task<Ok<List<DepartureRow>>> ListAsync(EverestDbContext db, CompanyClock clock, DepartureStatus? status = null)
    {
        var rows = await (
                from d in db.Departures.AsNoTracking()
                join e in db.Employees.AsNoTracking() on d.EmployeeId equals e.Id
                where status == null || d.Status == status
                orderby d.Status != DepartureStatus.Open, d.OpenedAt descending
                select new { Departure = d, e.FullName, e.Department })
            .Take(500).ToListAsync();
        var now = clock.Now;
        return TypedResults.Ok(rows.Select(r => new DepartureRow(
                r.Departure.Id, new NamedRef(r.Departure.EmployeeId, r.FullName), r.Department, r.Departure.LastDay,
                r.Departure.Status, r.Departure.Decision, r.Departure.HandoverUntil, r.Departure.BlocksAccess(now),
                r.Departure.OpenedAt, r.Departure.ClosedAt))
            .ToList());
    }

    private static async Task<Results<Ok<DepartureFile>, NotFound>> GetAsync(Guid id, HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        var departure = await db.Departures.AsNoTracking().SingleOrDefaultAsync(d => d.Id == id);
        return departure is null ? TypedResults.NotFound() : TypedResults.Ok(await FileAsync(db, http.User, clock.Now, departure));
    }

    private static async Task<Results<Created<DepartureFile>, NotFound, ValidationProblem, ProblemHttpResult>> OpenAsync(
        Guid employeeId, OpenDepartureRequest request, HttpContext http, EverestDbContext db, CompanyClock clock, Notifier notifier)
    {
        var employee = await db.Employees.AsNoTracking().SingleOrDefaultAsync(e => e.Id == employeeId);
        if (employee is null)
        {
            return TypedResults.NotFound();
        }

        if (employee.Status != EmployeeStatus.Active)
        {
            return Problems.Conflict("already_left", "This employee has already left.");
        }

        if (request.LastDay < employee.HiredOn)
        {
            return Problems.Validation("lastDay", "The last day can't be before the hire date.");
        }

        if (await db.Departures.AnyAsync(d => d.EmployeeId == employeeId && d.Status == DepartureStatus.Open))
        {
            return Problems.Conflict("departure_open", "This employee already has a departure file open.");
        }

        Departure departure;
        try
        {
            departure = new Departure(employeeId, request.LastDay, request.Reason, http.User.UserId(), clock.Now);
            db.Departures.Add(departure);
            await db.SaveChangesAsync();
        }
        catch (DomainException ex)
        {
            return Problems.Validation("reason", ex.Message);
        }
        catch (DbUpdateException)
        {
            // Two people opened it at the same moment: the database keeps one.
            return Problems.Conflict("departure_open", "This employee already has a departure file open.");
        }

        // The management decides on the account; the one leaving isn't asked about their own departure.
        await notifier.ToPositionsAsync([Positions.Ceo, Positions.Deputy], NotificationType.DepartureOpened,
            new Dictionary<string, string> { ["employee"] = employee.FullName, ["date"] = departure.LastDay.ToString("yyyy-MM-dd") },
            $"/departures/{departure.Id}", employee.UserId ?? http.User.UserId());
        return TypedResults.Created($"/api/departures/{departure.Id}", await FileAsync(db, http.User, clock.Now, departure));
    }

    /// <summary>The account stops at once, and so does everything lent to it or by it.</summary>
    private static async Task<Results<Ok<DepartureFile>, NotFound, ValidationProblem, ProblemHttpResult>> StopAsync(
        Guid id, StopAccessRequest request, HttpContext http, EverestDbContext db, CompanyClock clock, Notifier notifier)
    {
        var departure = await db.Departures.SingleOrDefaultAsync(d => d.Id == id);
        if (departure is null)
        {
            return TypedResults.NotFound();
        }

        var userId = await UserIdAsync(db, departure.EmployeeId);
        if (Refuse(http.User, departure, userId) is { } refused)
        {
            return refused;
        }

        await using var tx = await db.Database.BeginTransactionAsync();
        if (userId is { } account && await IsLastAdminAsync(db, account))
        {
            return LastAdmin;
        }

        try
        {
            departure.Stop(http.User.UserId(), clock.Now, request.Note);
            await RevokeDelegationsAsync(db, userId, http.User.UserId(), clock.Now);
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }
        catch (DomainException ex)
        {
            return Problems.Validation("note", ex.Message);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Changed;
        }

        await NotifyDecisionAsync(db, notifier, departure, http.User.UserId(), null);
        return TypedResults.Ok(await FileAsync(db, http.User, clock.Now, departure));
    }

    /// <summary>
    /// The account stays until a set time, and may do only what's named here, to hand the work over. It then stops by
    /// itself: nothing has to be done at the end.
    /// </summary>
    private static async Task<Results<Ok<DepartureFile>, NotFound, ValidationProblem, ProblemHttpResult>> AllowHandoverAsync(
        Guid id, AllowHandoverRequest request, HttpContext http, EverestDbContext db, CompanyClock clock, Notifier notifier)
    {
        var departure = await db.Departures.SingleOrDefaultAsync(d => d.Id == id);
        if (departure is null)
        {
            return TypedResults.NotFound();
        }

        var userId = await UserIdAsync(db, departure.EmployeeId);
        if (Refuse(http.User, departure, userId) is { } refused)
        {
            return refused;
        }

        var user = userId is { } account ? await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == account) : null;
        if (user is null || !user.IsActive)
        {
            return Problems.Validation("until", "This employee has no active account to keep for a handover.");
        }

        var asked = (request.Permissions ?? []).Distinct().ToList();
        if (asked.Except(HandoverOptions(user.Position)).Any())
        {
            return Problems.Validation("permissions", "A handover keeps only part of what the employee's position may do, never what stays with the management.");
        }

        await using var tx = await db.Database.BeginTransactionAsync();
        if (await IsLastAdminAsync(db, user.Id))
        {
            return LastAdmin;
        }

        try
        {
            departure.AllowHandover(http.User.UserId(), clock.Now, request.Until, asked, request.Note);
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }
        catch (DomainException ex)
        {
            return Problems.Validation(ex.Message.Contains("note", StringComparison.OrdinalIgnoreCase) ? "note" : "until", ex.Message);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Changed;
        }

        await NotifyDecisionAsync(db, notifier, departure, http.User.UserId(), user.Id);
        return TypedResults.Ok(await FileAsync(db, http.User, clock.Now, departure));
    }

    /// <summary>Hands the employee's unfinished tasks to someone else.</summary>
    private static async Task<Results<Ok<DepartureFile>, NotFound, ValidationProblem, ProblemHttpResult>> ReassignTasksAsync(
        Guid id, ReassignTasksRequest request, HttpContext http, EverestDbContext db, CompanyClock clock, Notifier notifier)
    {
        var departure = await db.Departures.AsNoTracking().SingleOrDefaultAsync(d => d.Id == id);
        if (departure is null)
        {
            return TypedResults.NotFound();
        }

        if (!departure.IsOpen)
        {
            return Closed;
        }

        var userId = await UserIdAsync(db, departure.EmployeeId);
        if (userId is null || request.ToUserId == userId || !await TaskEndpoints.CompanyUsers(db).AnyAsync(u => u.Id == request.ToUserId))
        {
            return Problems.Validation("toUserId", "Choose another active company user.");
        }

        // Not someone who is leaving too.
        if ((await AccessNow.ReadAsync(db, request.ToUserId, clock.Now)) is { Blocked: true } or { InHandover: true })
        {
            return Problems.Validation("toUserId", "Choose another active company user.");
        }

        var tasks = await db.Tasks.Where(t => t.AssigneeId == userId && t.Status == WorkTaskStatus.Open).ToListAsync();
        if (request.TaskIds is { } only)
        {
            if (only.Except(tasks.Select(t => t.Id)).Any())
            {
                return Problems.Validation("taskIds", "These aren't all open tasks of this employee.");
            }

            tasks = tasks.Where(t => only.Contains(t.Id)).ToList();
        }

        try
        {
            tasks.ForEach(t => t.Reassign(request.ToUserId));
            await db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            return Changed;
        }

        if (tasks.Count > 0 && request.ToUserId != http.User.UserId())
        {
            var name = await db.Employees.Where(e => e.Id == departure.EmployeeId).Select(e => e.FullName).SingleAsync();
            await notifier.ToUsersAsync([request.ToUserId], NotificationType.DepartureTasksHandedOver,
                new Dictionary<string, string> { ["employee"] = name, ["count"] = tasks.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) },
                "/tasks");
        }

        return TypedResults.Ok(await FileAsync(db, http.User, clock.Now, departure));
    }

    /// <summary>
    /// Closes the file once everything was given back and handed over: the employee is marked as left on their last
    /// day and their account is turned off for good. Their record, and the account's name on everything it did, stay.
    /// </summary>
    private static async Task<Results<Ok<DepartureFile>, NotFound, ValidationProblem, ProblemHttpResult>> CompleteAsync(
        Guid id, CloseDepartureRequest request, HttpContext http, EverestDbContext db, CompanyClock clock,
        UserManager<ApplicationUser> userManager)
    {
        var departure = await db.Departures.SingleOrDefaultAsync(d => d.Id == id);
        if (departure is null)
        {
            return TypedResults.NotFound();
        }

        var employee = await db.Employees.SingleAsync(e => e.Id == departure.EmployeeId);
        if (Refuse(http.User, departure, employee.UserId) is { } refused)
        {
            return refused;
        }

        var blockers = await BlockersAsync(db, departure, employee.UserId);
        if (blockers.Count > 0)
        {
            return Problems.Conflict(
                "not_settled", "Everything must be given back and handed over first.",
                new Dictionary<string, object?> { ["blockers"] = blockers });
        }

        await using var tx = await db.Database.BeginTransactionAsync();
        var user = employee.UserId is { } account ? await userManager.FindByIdAsync(account.ToString()) : null;
        if (user is not null && await IsLastAdminAsync(db, user.Id))
        {
            return LastAdmin;
        }

        try
        {
            departure.Complete(http.User.UserId(), clock.Now, request.Note);
            employee.MarkLeft(departure.LastDay);
            await RevokeDelegationsAsync(db, employee.UserId, http.User.UserId(), clock.Now);
            await db.SaveChangesAsync();
            if (user is { IsActive: true })
            {
                user.IsActive = false;
                await userManager.UpdateAsync(user);
                // Invalidates the account's existing sessions.
                await userManager.UpdateSecurityStampAsync(user);
            }

            await tx.CommitAsync();
        }
        catch (DomainException ex)
        {
            return Problems.Validation("note", ex.Message);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Changed;
        }

        return TypedResults.Ok(await FileAsync(db, http.User, clock.Now, departure));
    }

    /// <summary>The employee stays after all: the account works again as before. Needs a reason.</summary>
    private static async Task<Results<Ok<DepartureFile>, NotFound, ValidationProblem, ProblemHttpResult>> CancelAsync(
        Guid id, CloseDepartureRequest request, HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        var departure = await db.Departures.SingleOrDefaultAsync(d => d.Id == id);
        if (departure is null)
        {
            return TypedResults.NotFound();
        }

        if (Refuse(http.User, departure, await UserIdAsync(db, departure.EmployeeId)) is { } refused)
        {
            return refused;
        }

        try
        {
            departure.Cancel(http.User.UserId(), clock.Now, request.Note);
            await db.SaveChangesAsync();
        }
        catch (DomainException ex)
        {
            return Problems.Validation("note", ex.Message);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Changed;
        }

        return TypedResults.Ok(await FileAsync(db, http.User, clock.Now, departure));
    }

    /// <summary>Tells whoever opened the file, and for a handover the employee: how long their account stays.</summary>
    private static async Task NotifyDecisionAsync(EverestDbContext db, Notifier notifier, Departure departure, Guid byId, Guid? handoverUserId)
    {
        var name = await db.Employees.Where(e => e.Id == departure.EmployeeId).Select(e => e.FullName).SingleAsync();
        var data = new Dictionary<string, string> { ["employee"] = name, ["decision"] = departure.Decision.ToString() };
        if (departure.HandoverUntil is { } until)
        {
            data["until"] = until.ToString("O", System.Globalization.CultureInfo.InvariantCulture);
        }

        var to = new List<Guid> { departure.OpenedById }.Where(u => u != byId && u != handoverUserId).ToList();
        await notifier.ToUsersAsync(to, NotificationType.DepartureDecided, data, $"/departures/{departure.Id}");
        if (handoverUserId is { } account)
        {
            // Their own file isn't theirs to open: the link goes nowhere.
            await notifier.ToUsersAsync([account], NotificationType.DepartureDecided, new Dictionary<string, string>(data) { ["mine"] = "true" }, null);
        }
    }

    private static ProblemHttpResult Closed => Problems.Conflict("already_closed", "This departure is already closed.");

    private static ProblemHttpResult Changed => Problems.Conflict("changed", "This departure just changed. Reload and try again.");

    private static ProblemHttpResult LastAdmin =>
        Problems.Conflict("last_admin", "There must always be at least one active admin. Give someone else the management first.");

    /// <summary>Nobody decides on their own departure, and a closed file doesn't change.</summary>
    private static ProblemHttpResult? Refuse(ClaimsPrincipal user, Departure departure, Guid? employeeUserId) =>
        employeeUserId == user.UserId() ? Problems.Forbidden("own_departure", "Someone else decides on your own departure.")
        : !departure.IsOpen ? Closed
        : null;

    private static Task<Guid?> UserIdAsync(EverestDbContext db, Guid employeeId) =>
        db.Employees.Where(e => e.Id == employeeId).Select(e => e.UserId).SingleAsync();

    /// <summary>What a handover may leave an account: its position's own permissions, without those never lent.</summary>
    private static List<string> HandoverOptions(string? position) =>
        Permissions.For(position).Where(p => !Permissions.NonDelegable.Contains(p)).ToList();

    /// <summary>
    /// Whether stopping this account would leave the company without an admin who can sign in. Takes the same lock as
    /// the users screen, held until the transaction ends.
    /// </summary>
    private static async Task<bool> IsLastAdminAsync(EverestDbContext db, Guid userId)
    {
        await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(hashtext('everest.admins'))");
        var admins = await (
            from u in db.Users
            join ur in db.UserRoles on u.Id equals ur.UserId
            join r in db.Roles on ur.RoleId equals r.Id
            where r.Name == Roles.Admin && u.IsActive
            select u.Id).ToListAsync();
        if (!admins.Contains(userId))
        {
            return false;
        }

        // Admins who are leaving themselves, with a decision on their account, don't count.
        var leaving = await (
            from d in db.Departures
            join e in db.Employees on d.EmployeeId equals e.Id
            where d.Status == DepartureStatus.Open && d.Decision != DepartureDecision.Pending && e.UserId != null
            select e.UserId!.Value).ToListAsync();
        return !admins.Any(a => a != userId && !leaving.Contains(a));
    }

    /// <summary>Ends what was lent to the account or by it: a stopped account neither uses nor lends permissions.</summary>
    private static async Task RevokeDelegationsAsync(EverestDbContext db, Guid? userId, Guid byId, DateTimeOffset now)
    {
        if (userId is not { } account)
        {
            return;
        }

        var open = await db.Delegations
            .Where(d => (d.DelegatorId == account || d.DelegateId == account)
                && (d.Status == DelegationStatus.Pending || d.Status == DelegationStatus.Approved))
            .ToListAsync();
        open.ForEach(d => d.Revoke(byId, now));
    }

    private static async Task<List<DepartureTask>> OpenTasksAsync(EverestDbContext db, Guid? userId) =>
        userId is not { } account
            ? []
            : await db.Tasks.AsNoTracking().Where(t => t.AssigneeId == account && t.Status == WorkTaskStatus.Open)
                .OrderBy(t => t.DueOn == null).ThenBy(t => t.DueOn).ThenBy(t => t.Title)
                .Select(t => new DepartureTask(t.Id, t.Title, t.Department, t.DueOn, t.Priority))
                .ToListAsync();

    private static async Task<List<DepartureCash>> CashHeldAsync(EverestDbContext db, Guid? userId) =>
        userId is not { } account
            ? []
            : (await db.CashLocations.AsNoTracking().Where(l => l.HolderId == account && l.ClosedOn == null).OrderBy(l => l.Name).ToListAsync())
                .Select(l => new DepartureCash(l.Id, l.Name, l.Currency.ToString())).ToList();

    private static async Task<List<string>> BlockersAsync(EverestDbContext db, Departure departure, Guid? userId)
    {
        var blockers = new List<string>();
        if (departure.Decision == DepartureDecision.Pending)
        {
            blockers.Add("decision_pending");
        }

        if (await db.EmployeeAssets.AnyAsync(a => a.EmployeeId == departure.EmployeeId && a.ReturnedOn == null))
        {
            blockers.Add("assets_held");
        }

        if (userId is { } account)
        {
            if (await db.Tasks.AnyAsync(t => t.AssigneeId == account && t.Status == WorkTaskStatus.Open))
            {
                blockers.Add("tasks_open");
            }

            if (await db.CashLocations.AnyAsync(l => l.HolderId == account && l.ClosedOn == null))
            {
                blockers.Add("cash_held");
            }
        }

        return blockers;
    }

    private static async Task<Dictionary<Guid, string>> NamesAsync(EverestDbContext db, IEnumerable<Guid> userIds)
    {
        var ids = userIds.Distinct().ToList();
        return await db.Users.Where(u => ids.Contains(u.Id)).Select(u => new { u.Id, u.FullName }).ToDictionaryAsync(u => u.Id, u => u.FullName);
    }

    private static async Task<DepartureFile> FileAsync(EverestDbContext db, ClaimsPrincipal viewer, DateTimeOffset now, Departure d)
    {
        var employee = await db.Employees.AsNoTracking().SingleAsync(e => e.Id == d.EmployeeId);
        var position = employee.UserId is { } account
            ? await db.Users.Where(u => u.Id == account).Select(u => u.Position).SingleOrDefaultAsync()
            : null;
        var names = await NamesAsync(db, new[] { d.OpenedById, d.DecidedById ?? d.OpenedById, d.ClosedById ?? d.OpenedById });
        NamedRef Person(Guid id) => new(id, names.GetValueOrDefault(id, ""));

        // Once closed, nothing is pending any more: the file shows what was there, not what the account does today.
        var open = d.IsOpen;
        return new DepartureFile(
            d.Id, new NamedRef(employee.Id, employee.FullName), employee.JobTitle, employee.Department, employee.UserId, position,
            d.LastDay, d.Reason, Person(d.OpenedById), d.OpenedAt, d.Status, d.Decision,
            d.DecidedById is { } by ? Person(by) : null, d.DecidedAt, d.DecisionNote,
            d.HandoverUntil, d.HandoverPermissions, d.InHandover(now), d.BlocksAccess(now),
            HandoverOptions(position), Departure.MaxHandoverDays,
            await AssetRowsAsync(db, employee.Id),
            open ? await OpenTasksAsync(db, employee.UserId) : [],
            open ? await CashHeldAsync(db, employee.UserId) : [],
            open ? await BlockersAsync(db, d, employee.UserId) : [],
            d.ClosedById is { } closer ? Person(closer) : null, d.ClosedAt, d.SettlementNote,
            open && viewer.IsInRole(Roles.Admin) && employee.UserId != viewer.UserId());
    }
}
