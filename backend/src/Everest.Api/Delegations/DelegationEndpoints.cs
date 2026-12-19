using System.Security.Claims;
using Everest.Api.Auth;
using Everest.Api.Common;
using Everest.Api.Notifications;
using Everest.Api.Students;
using Everest.Api.Tasks;
using Everest.Domain.Access;
using Everest.Domain.Common;
using Everest.Domain.Notifications;
using Everest.Infrastructure.Identity;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Delegations;

/// <param name="StartsAt">Defaults to now.</param>
public record RequestDelegation(Guid DelegateId, List<string>? Permissions, string? Reason, DateTimeOffset? StartsAt, DateTimeOffset EndsAt);

public record DecideDelegation(string? Note);

public record DelegationRow(
    Guid Id,
    string Code,
    NamedRef Delegator,
    NamedRef Delegate,
    List<string> Permissions,
    string Reason,
    DateTimeOffset StartsAt,
    DateTimeOffset EndsAt,
    DelegationStatus Status,
    /// <summary>Approved, started and not over yet.</summary>
    bool InForce,
    /// <summary>Approved, but its time is over.</summary>
    bool Expired,
    DateTimeOffset RequestedAt,
    NamedRef? DecidedBy,
    DateTimeOffset? DecidedAt,
    string? DecisionNote,
    NamedRef? RevokedBy,
    DateTimeOffset? RevokedAt,
    bool CanDecide,
    bool CanRevoke);

/// <param name="CanRequest">The user holds a manager's position.</param>
/// <param name="Delegable">What their position lets them lend.</param>
public record DelegationOptions(bool CanRequest, bool CanApprove, List<string> Delegable, int MaxDays);

/// <summary>
/// A manager lends part of their permissions to an employee for a set time, once the deputy (or the CEO) approves
/// (owner spec R11-03). Approving what's paid out is never lent.
/// </summary>
internal static class DelegationEndpoints
{
    public static void MapDelegationEndpoints(this IEndpointRouteBuilder api)
    {
        var group = api.MapGroup("/delegations").WithTags("Delegations").RequireAuthorization(Policies.Staff);
        group.MapGet("/", ListAsync);
        group.MapGet("/options", Options);
        group.MapPost("/", RequestAsync);
        group.MapPost("/{id:guid}/approve", ApproveAsync).RequireAuthorization(Policies.For(Permissions.ApproveDelegations));
        group.MapPost("/{id:guid}/reject", RejectAsync).RequireAuthorization(Policies.For(Permissions.ApproveDelegations));
        group.MapPost("/{id:guid}/revoke", RevokeAsync);
    }

    /// <summary>What this position can lend: its own permissions, never the ones kept with the CEO.</summary>
    private static List<string> Delegable(string? position) =>
        Positions.IsManager(position) ? Permissions.For(position).Where(p => !Permissions.NonDelegable.Contains(p)).ToList() : [];

    private static Ok<DelegationOptions> Options(HttpContext http) =>
        TypedResults.Ok(new DelegationOptions(
            Positions.IsManager(http.User.Position()), http.User.Can(Permissions.ApproveDelegations),
            Delegable(http.User.Position()), Delegation.MaxDays));

    /// <summary>The deputy and the CEO see every delegation; everyone else the ones they are part of. Newest first.</summary>
    private static async Task<Ok<List<DelegationRow>>> ListAsync(HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        var me = http.User.UserId();
        var query = db.Delegations.AsNoTracking();
        if (!http.User.Can(Permissions.ApproveDelegations))
        {
            query = query.Where(d => d.DelegatorId == me || d.DelegateId == me);
        }

        var rows = await query.OrderByDescending(d => d.Number).Take(500).ToListAsync();
        return TypedResults.Ok(await RowsAsync(db, http.User, clock.Now, rows));
    }

    private static async Task<Results<Created<DelegationRow>, ValidationProblem, ProblemHttpResult>> RequestAsync(
        RequestDelegation request, HttpContext http, EverestDbContext db, CompanyClock clock, Notifier notifier)
    {
        var delegable = Delegable(http.User.Position());
        if (delegable.Count == 0)
        {
            return Problems.Forbidden("managers_only", "Only a manager delegates part of their work.");
        }

        var asked = (request.Permissions ?? []).Distinct().ToList();
        if (asked.FirstOrDefault(Permissions.NonDelegable.Contains) is { } kept)
        {
            return Problems.Validation("permissions", $"'{kept}' is never delegated.");
        }

        if (asked.Except(delegable).Any())
        {
            return Problems.Validation("permissions", "You can only delegate what your own position may do.");
        }

        if (!await TaskEndpoints.CompanyUsers(db).AnyAsync(u => u.Id == request.DelegateId))
        {
            return Problems.Validation("delegateId", "Choose an active employee.");
        }

        Delegation delegation;
        try
        {
            delegation = new Delegation(
                http.User.UserId(), request.DelegateId, asked, request.Reason, request.StartsAt ?? clock.Now, request.EndsAt, clock.Now);
        }
        catch (DomainException ex)
        {
            return Problems.Validation(Field(ex), ex.Message);
        }

        db.Delegations.Add(delegation);
        await db.SaveChangesAsync();

        var row = (await RowsAsync(db, http.User, clock.Now, [delegation]))[0];
        await notifier.ToPositionsAsync(Permissions.PositionsWith(Permissions.ApproveDelegations), NotificationType.DelegationRequested,
            new Dictionary<string, string> { ["code"] = row.Code, ["manager"] = row.Delegator.Name, ["employee"] = row.Delegate.Name },
            "/delegations", http.User.UserId());
        return TypedResults.Created($"/api/delegations/{delegation.Id}", row);
    }

    private static Task<Results<Ok<DelegationRow>, NotFound, ValidationProblem, ProblemHttpResult>> ApproveAsync(
        Guid id, DecideDelegation body, HttpContext http, EverestDbContext db, CompanyClock clock, Notifier notifier) =>
        DecideAsync(id, http, db, clock, notifier, "Approved", d => d.Approve(http.User.UserId(), clock.Now, body.Note));

    private static Task<Results<Ok<DelegationRow>, NotFound, ValidationProblem, ProblemHttpResult>> RejectAsync(
        Guid id, DecideDelegation body, HttpContext http, EverestDbContext db, CompanyClock clock, Notifier notifier) =>
        DecideAsync(id, http, db, clock, notifier, "Rejected", d => d.Reject(http.User.UserId(), clock.Now, body.Note));

    private static async Task<Results<Ok<DelegationRow>, NotFound, ValidationProblem, ProblemHttpResult>> DecideAsync(
        Guid id, HttpContext http, EverestDbContext db, CompanyClock clock, Notifier notifier, string outcome, Action<Delegation> decide)
    {
        var delegation = await db.Delegations.SingleOrDefaultAsync(d => d.Id == id);
        if (delegation is null)
        {
            return TypedResults.NotFound();
        }

        var me = http.User.UserId();
        if (me == delegation.DelegatorId || me == delegation.DelegateId)
        {
            return Problems.Forbidden("own_delegation", "Someone else decides a delegation you are part of.");
        }

        if (delegation.Status != DelegationStatus.Pending)
        {
            return Problems.Conflict("already_decided", "This delegation was already decided.");
        }

        try
        {
            decide(delegation);
            await db.SaveChangesAsync();
        }
        catch (DomainException ex)
        {
            return Problems.Validation("note", ex.Message);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Problems.Conflict("already_decided", "This delegation was just decided by someone else.");
        }

        var row = (await RowsAsync(db, http.User, clock.Now, [delegation]))[0];
        await notifier.ToUsersAsync([delegation.DelegatorId, delegation.DelegateId], NotificationType.DelegationDecided,
            new Dictionary<string, string> { ["code"] = row.Code, ["outcome"] = outcome, ["manager"] = row.Delegator.Name, ["employee"] = row.Delegate.Name },
            "/delegations");
        return TypedResults.Ok(row);
    }

    /// <summary>The manager, the deputy or the CEO end it early; the manager can also withdraw a request.</summary>
    private static async Task<Results<Ok<DelegationRow>, NotFound, ProblemHttpResult>> RevokeAsync(
        Guid id, HttpContext http, EverestDbContext db, CompanyClock clock, Notifier notifier)
    {
        var delegation = await db.Delegations.SingleOrDefaultAsync(d => d.Id == id);
        var me = http.User.UserId();
        if (delegation is null
            || !(http.User.Can(Permissions.ApproveDelegations) || delegation.DelegatorId == me || delegation.DelegateId == me))
        {
            return TypedResults.NotFound();
        }

        if (!(delegation.DelegatorId == me || http.User.Can(Permissions.ApproveDelegations)))
        {
            return Problems.Forbidden("not_yours", "Only the manager or the management ends a delegation.");
        }

        var wasApproved = delegation.Status == DelegationStatus.Approved;
        try
        {
            delegation.Revoke(me, clock.Now);
            await db.SaveChangesAsync();
        }
        catch (DomainException ex)
        {
            return Problems.Conflict("already_closed", ex.Message);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Problems.Conflict("already_closed", "This delegation just changed. Reload and try again.");
        }

        var row = (await RowsAsync(db, http.User, clock.Now, [delegation]))[0];
        if (wasApproved)
        {
            var to = new List<Guid> { delegation.DelegatorId, delegation.DelegateId }.Where(u => u != me).ToList();
            await notifier.ToUsersAsync(to, NotificationType.DelegationRevoked,
                new Dictionary<string, string> { ["code"] = row.Code, ["manager"] = row.Delegator.Name, ["employee"] = row.Delegate.Name },
                "/delegations");
        }

        return TypedResults.Ok(row);
    }

    private static bool CanRevoke(ClaimsPrincipal user, Delegation d) =>
        d.Status is DelegationStatus.Pending or DelegationStatus.Approved
        && (d.DelegatorId == user.UserId() || user.Can(Permissions.ApproveDelegations));

    private static string Field(DomainException ex) =>
        ex.Message.Contains("reason", StringComparison.OrdinalIgnoreCase) ? "reason"
        : ex.Message.Contains("yourself", StringComparison.Ordinal) ? "delegateId"
        : ex.Message.Contains("Choose", StringComparison.Ordinal) ? "permissions"
        : "endsAt";

    private static async Task<List<DelegationRow>> RowsAsync(EverestDbContext db, ClaimsPrincipal user, DateTimeOffset now, List<Delegation> rows)
    {
        var ids = rows.SelectMany(d => new[] { d.DelegatorId, d.DelegateId, d.DecidedById ?? d.DelegatorId, d.RevokedById ?? d.DelegatorId })
            .Distinct().ToList();
        var names = await db.Users.Where(u => ids.Contains(u.Id)).Select(u => new { u.Id, u.FullName }).ToDictionaryAsync(u => u.Id, u => u.FullName);
        NamedRef Person(Guid id) => new(id, names.GetValueOrDefault(id, ""));
        var me = user.UserId();
        var approves = user.Can(Permissions.ApproveDelegations);

        return rows.Select(d => new DelegationRow(
                d.Id, d.Code, Person(d.DelegatorId), Person(d.DelegateId), d.Permissions, d.Reason, d.StartsAt, d.EndsAt, d.Status,
                d.IsActive(now), d.Status == DelegationStatus.Approved && now >= d.EndsAt,
                d.RequestedAt,
                d.DecidedById is { } by ? Person(by) : null, d.DecidedAt, d.DecisionNote,
                d.RevokedById is { } rb ? Person(rb) : null, d.RevokedAt,
                d.Status == DelegationStatus.Pending && approves && me != d.DelegatorId && me != d.DelegateId,
                CanRevoke(user, d)))
            .ToList();
    }
}
