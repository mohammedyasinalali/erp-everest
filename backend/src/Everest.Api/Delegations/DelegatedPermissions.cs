using System.Security.Claims;
using Everest.Api.Auth;
using Everest.Api.Common;
using Everest.Domain.Access;
using Everest.Domain.Employees;
using Everest.Infrastructure.Identity;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Delegations;

/// <summary>What changes a company account's access at this very moment, beyond its position.</summary>
/// <param name="Blocked">The employee is leaving and the account was stopped, or its handover time ran out (R09-04).</param>
/// <param name="HandoverUntil">Set while a leaving employee's account is kept for the handover.</param>
/// <param name="Handover">All the account may do during the handover.</param>
/// <param name="Lent">Permissions lent by delegations in force (R11-03); none during a handover.</param>
internal sealed record AccessNow(bool Blocked, DateTimeOffset? HandoverUntil, List<string> Handover, List<string> Lent)
{
    public bool InHandover => HandoverUntil is not null;

    /// <summary>Everything the account may do right now.</summary>
    public IReadOnlyList<string> Effective(string? position) =>
        Blocked ? [] : InHandover ? Handover : Permissions.For(position).Concat(Lent).Distinct().ToList();

    public static async Task<AccessNow> ReadAsync(EverestDbContext db, Guid userId, DateTimeOffset now)
    {
        var departure = await (
            from d in db.Departures.AsNoTracking()
            join e in db.Employees.AsNoTracking() on d.EmployeeId equals e.Id
            where e.UserId == userId && d.Status == DepartureStatus.Open && d.Decision != DepartureDecision.Pending
            select d).SingleOrDefaultAsync();
        if (departure is not null && departure.BlocksAccess(now))
        {
            return new AccessNow(true, null, [], []);
        }

        if (departure is not null)
        {
            // Narrow: only what the management named, and only what the position holds anyway.
            var position = await db.Users.Where(u => u.Id == userId).Select(u => u.Position).SingleOrDefaultAsync();
            return new AccessNow(
                false, departure.HandoverUntil, departure.HandoverPermissions.Where(p => Permissions.Has(position, p)).ToList(), []);
        }

        // Only what the manager's own position still holds, and only while their account is active.
        var scopes = await (
            from d in db.Delegations.AsNoTracking()
            join u in db.Users.AsNoTracking() on d.DelegatorId equals u.Id
            where d.DelegateId == userId && d.Status == DelegationStatus.Approved && d.StartsAt <= now && d.EndsAt > now && u.IsActive
            select new { d.Permissions, u.Position }).ToListAsync();
        var lent = scopes
            .SelectMany(s => s.Permissions.Where(p => Permissions.Has(s.Position, p)))
            .Where(p => !Permissions.NonDelegable.Contains(p))
            .Distinct()
            .ToList();
        return new AccessNow(false, null, [], lent);
    }
}

/// <summary>
/// Adds, on every request, what the database says about the account right now: permissions lent by delegations in
/// force (R11-03), or the narrow scope of a leaving employee's handover (R09-04), and the markets they work with. Nothing of it is kept in the
/// sign-in cookie, so it stops working the moment it ends, even for a page that was already open.
/// </summary>
internal sealed class DelegatedPermissions(EverestDbContext db, CompanyClock clock, IHttpContextAccessor http) : IClaimsTransformation
{
    /// <summary>Set on the request when the account is blocked, so that it gets a 401.</summary>
    public const string BlockedItem = "everest.access-blocked";

    private const string Marker = "everest-access";

    public async Task<ClaimsPrincipal> TransformAsync(ClaimsPrincipal principal)
    {
        if (principal.Identities.Any(i => i.AuthenticationType == Marker)
            || !principal.IsStaff()
            || !Guid.TryParse(principal.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var userId))
        {
            return principal;
        }

        var access = await AccessNow.ReadAsync(db, userId, clock.Now);
        if (access.Blocked)
        {
            // Not signed in any more, whatever the cookie says.
            http.HttpContext?.Items[BlockedItem] = true;
            return new ClaimsPrincipal(new ClaimsIdentity());
        }

        var markets = await db.UserMarkets.AsNoTracking().Where(m => m.UserId == userId).Select(m => m.MarketId).ToListAsync();
        var claims = (access.InHandover
            ? access.Handover.Select(p => new Claim(EverestClaims.HandoverPermission, p)).Prepend(new Claim(EverestClaims.Handover, "true"))
            : access.Lent.Select(p => new Claim(EverestClaims.Delegated, p)))
            .Concat(markets.Select(m => new Claim(EverestClaims.Market, m.ToString())));
        return new ClaimsPrincipal(principal.Identities.Append(new ClaimsIdentity(claims, Marker)));
    }
}
