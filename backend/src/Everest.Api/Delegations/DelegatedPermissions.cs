using System.Security.Claims;
using Everest.Api.Auth;
using Everest.Api.Common;
using Everest.Domain.Access;
using Everest.Infrastructure.Identity;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Delegations;

/// <summary>
/// Adds, on every request, the permissions lent to the user by delegations in force at this very moment (R11-03).
/// Nothing is kept in the sign-in cookie, so a delegation stops working the moment it ends or is revoked.
/// </summary>
internal sealed class DelegatedPermissions(EverestDbContext db, CompanyClock clock) : IClaimsTransformation
{
    private const string Marker = "everest-delegations";

    public async Task<ClaimsPrincipal> TransformAsync(ClaimsPrincipal principal)
    {
        if (principal.Identities.Any(i => i.AuthenticationType == Marker)
            || !principal.IsStaff()
            || !Guid.TryParse(principal.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var userId))
        {
            return principal;
        }

        var lent = await ActiveAsync(db, userId, clock.Now);
        var identity = new ClaimsIdentity(lent.Select(p => new Claim(EverestClaims.Delegated, p)), Marker);
        return new ClaimsPrincipal(principal.Identities.Append(identity));
    }

    /// <summary>What is lent to this user right now, never including what can't be lent.</summary>
    public static async Task<List<string>> ActiveAsync(EverestDbContext db, Guid userId, DateTimeOffset now)
    {
        // Only what the manager's own position still holds, and only while their account is active.
        var scopes = await (
            from d in db.Delegations.AsNoTracking()
            join u in db.Users.AsNoTracking() on d.DelegatorId equals u.Id
            where d.DelegateId == userId && d.Status == DelegationStatus.Approved && d.StartsAt <= now && d.EndsAt > now && u.IsActive
            select new { d.Permissions, u.Position }).ToListAsync();
        return scopes
            .SelectMany(s => s.Permissions.Where(p => Permissions.Has(s.Position, p)))
            .Where(p => !Permissions.NonDelegable.Contains(p))
            .Distinct()
            .ToList();
    }
}
