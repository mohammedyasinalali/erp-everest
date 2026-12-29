using System.Security.Claims;
using Everest.Api.Auth;
using Everest.Api.Common;
using Everest.Api.Notifications;
using Everest.Api.Students;
using Everest.Api.Tasks;
using Everest.Domain.Access;
using Everest.Domain.Employees;
using Everest.Domain.Notifications;
using Everest.Infrastructure.Identity;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Everest.Api.ExtraPermissions;

public record GrantPermissions(Guid UserId, List<string>? Permissions);

public record ExtraPermissionRow(
    Guid Id, NamedRef User, string? Position, string Permission, NamedRef GrantedBy, DateTimeOffset GrantedAt);

/// <param name="Holds">What they may do already, by position or given.</param>
public record GrantCandidate(Guid Id, string Name, string? Position, IReadOnlyList<string> Holds);

public record GrantOption(string Permission, string? Needs);

/// <param name="Permissions">What the user can give, and what each one doesn't work without.</param>
public record GrantOptions(List<GrantOption> Permissions, List<GrantCandidate> People);

/// <summary>
/// Extra permissions: a manager gives an employee some of what their own position may do, on top of the employee's. No
/// approval and no end date; the manager who gave it, the deputy or the CEO takes it back at any time.
/// </summary>
internal static class ExtraPermissionEndpoints
{
    public static void MapExtraPermissionEndpoints(this IEndpointRouteBuilder api)
    {
        var group = api.MapGroup("/extra-permissions").WithTags("Extra permissions").RequireAuthorization(Policies.Staff)
            .AddEndpointFilter(async (context, next) => Manages(context.HttpContext.User)
                ? await next(context)
                : Problems.Forbidden("managers_only", "Only managers give permissions."));
        group.MapGet("/", ListAsync);
        group.MapGet("/options", OptionsAsync);
        group.MapPost("/", GrantAsync);
        group.MapPost("/{id:guid}/revoke", RevokeAsync);
    }

    /// <summary>A manager still in their job: not one whose account is only kept for the handover.</summary>
    private static bool Manages(ClaimsPrincipal user) =>
        Positions.IsManager(user.Position()) && !user.HasClaim(c => c.Type == EverestClaims.Handover);

    /// <summary>What's in force: all of it for the deputy and the CEO, what they gave for any other manager.</summary>
    private static IQueryable<ExtraPermission> Visible(EverestDbContext db, ClaimsPrincipal user)
    {
        var me = user.UserId();
        var all = user.IsInRole(Roles.Admin);
        return db.ExtraPermissions.Where(p => p.RevokedAt == null && (all || p.GrantedById == me));
    }

    private static async Task<Ok<List<ExtraPermissionRow>>> ListAsync(HttpContext http, EverestDbContext db) =>
        TypedResults.Ok(await RowsAsync(db, Visible(db, http.User)));

    private static async Task<List<ExtraPermissionRow>> RowsAsync(EverestDbContext db, IQueryable<ExtraPermission> query) =>
        await (
            from p in query.AsNoTracking()
            join u in db.Users on p.UserId equals u.Id
            join g in db.Users on p.GrantedById equals g.Id
            orderby u.FullName, u.Id, p.GrantedAt, p.Permission
            select new ExtraPermissionRow(
                p.Id, new NamedRef(u.Id, u.FullName), u.Position, p.Permission, new NamedRef(g.Id, g.FullName), p.GrantedAt)).ToListAsync();

    /// <summary>Active employees other than the user, without those who are leaving: their account is narrowed or stopped.</summary>
    private static IQueryable<ApplicationUser> Candidates(EverestDbContext db, Guid me) =>
        TaskEndpoints.CompanyUsers(db).Where(u => u.Id != me && !db.Departures.Any(d =>
            d.Status == DepartureStatus.Open && d.Decision != DepartureDecision.Pending
            && db.Employees.Any(e => e.Id == d.EmployeeId && e.UserId == u.Id)));

    private static async Task<List<GrantCandidate>> CandidatesAsync(EverestDbContext db, IQueryable<ApplicationUser> query)
    {
        var people = await query.OrderBy(u => u.FullName).Select(u => new
        {
            u.Id,
            u.FullName,
            u.Position,
            Extra = db.ExtraPermissions.Where(p => p.UserId == u.Id && p.RevokedAt == null).Select(p => p.Permission).ToList(),
        }).ToListAsync();
        return people
            .Select(p => new GrantCandidate(p.Id, p.FullName, p.Position, Permissions.For(p.Position).Union(p.Extra).ToList()))
            .ToList();
    }

    private static async Task<Ok<GrantOptions>> OptionsAsync(HttpContext http, EverestDbContext db) =>
        TypedResults.Ok(new GrantOptions(
            Permissions.GrantableBy(http.User.Position()).Select(p => new GrantOption(p, Permissions.BaseOf(p))).ToList(),
            await CandidatesAsync(db, Candidates(db, http.User.UserId()))));

    private static async Task<Results<Ok<List<ExtraPermissionRow>>, ValidationProblem, ProblemHttpResult>> GrantAsync(
        GrantPermissions request, HttpContext http, EverestDbContext db, CompanyClock clock, Notifier notifier)
    {
        var me = http.User.UserId();
        var asked = (request.Permissions ?? []).Distinct().ToList();
        if (asked.Count == 0)
        {
            return Problems.Validation("permissions", "Choose at least one permission.");
        }

        // The position's own only: what was given to a manager isn't theirs to pass on.
        if (asked.Except(Permissions.GrantableBy(http.User.Position())).Any())
        {
            return Problems.Validation("permissions", "You can only give what your own position may do.");
        }

        var person = (await CandidatesAsync(db, Candidates(db, me).Where(u => u.Id == request.UserId))).SingleOrDefault();
        if (person is null)
        {
            return Problems.Validation("userId", "Choose an active employee other than yourself.");
        }

        var given = asked.Concat(asked.Select(Permissions.BaseOf).OfType<string>()).Distinct().Except(person.Holds).ToList();
        if (given.Count == 0)
        {
            return Problems.Conflict("already_held", "They already have these permissions.");
        }

        db.ExtraPermissions.AddRange(given.Select(p => new ExtraPermission(person.Id, p, me, clock.Now)));
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return Problems.Conflict("already_held", "Someone just gave them one of these permissions. Reload and try again.");
        }

        await TellAsync(notifier, NotificationType.PermissionsGranted, person.Id, http.User, given);
        return TypedResults.Ok(await RowsAsync(db, Visible(db, http.User).Where(p => p.UserId == person.Id)));
    }

    /// <summary>
    /// Takes one back at once, with those that don't work without it: whatever page they opened is closed now, unless the
    /// employee's position opens it.
    /// </summary>
    private static async Task<Results<NoContent, NotFound, ProblemHttpResult>> RevokeAsync(
        Guid id, HttpContext http, EverestDbContext db, CompanyClock clock, Notifier notifier)
    {
        var permission = await Visible(db, http.User).SingleOrDefaultAsync(p => p.Id == id);
        if (permission is null)
        {
            return TypedResults.NotFound();
        }

        var others = await db.ExtraPermissions
            .Where(p => p.UserId == permission.UserId && p.RevokedAt == null && p.Id != id).ToListAsync();
        List<ExtraPermission> ended = [permission, .. others.Where(p => Permissions.BaseOf(p.Permission) == permission.Permission)];
        foreach (var p in ended)
        {
            p.Revoke(http.User.UserId(), clock.Now);
        }

        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            return Problems.Conflict("already_revoked", "Someone just took this permission back. Reload the page.");
        }

        if (permission.UserId != http.User.UserId())
        {
            await TellAsync(notifier, NotificationType.PermissionsRevoked, permission.UserId, http.User, ended.Select(p => p.Permission));
        }

        return TypedResults.NoContent();
    }

    private static Task TellAsync(Notifier notifier, NotificationType type, Guid userId, ClaimsPrincipal by, IEnumerable<string> permissions) =>
        notifier.ToUsersAsync([userId], type, new Dictionary<string, string>
        {
            ["by"] = by.FindFirst(EverestClaims.FullName)?.Value ?? "",
            ["permissions"] = string.Join(' ', permissions),
        }, null);
}
