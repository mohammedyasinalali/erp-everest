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
/// Adds, on every request, what the database says about the account at this very moment: the permissions lent to the
/// user by delegations in force (R11-03), or the state of a leaving employee's account (R09-04): stopped, or kept
/// narrow for the handover. Nothing of it is kept in the sign-in cookie, so a delegation or a handover stops working
/// the moment it ends, even from a page or a link that was already open.
/// </summary>
internal sealed class DelegatedPermissions(EverestDbContext db, CompanyClock clock, IHttpContextAccessor http) : IClaimsTransformation
{
    private const string Marker = "everest-access";

    public async Task<ClaimsPrincipal> TransformAsync(ClaimsPrincipal principal)
    {
        if (principal.Identities.Any(i => i.AuthenticationType == Marker)
            || !principal.IsStaff()
            || !Guid.TryParse(principal.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var userId))
        {
            return principal;
        }

        // Usually read already, when the sign-in cookie was checked.
        var access = http.HttpContext is { } context
            ? await AccessNow.ForRequestAsync(context, userId)
            : await AccessNow.ReadAsync(db, userId, clock.Now);
        if (access.Blocked)
        {
            // Not signed in any more, whatever the cookie says (the cookie check refuses it first).
            return new ClaimsPrincipal(new ClaimsIdentity());
        }

        if (!access.InHandover)
        {
            var lent = new ClaimsIdentity(access.Lent.Select(p => new Claim(EverestClaims.Delegated, p)), Marker);
            return new ClaimsPrincipal(principal.Identities.Append(lent));
        }

        // A handover is an employee's access at most: a leaving manager no longer acts as the management.
        var narrowed = principal.Identities.Select(i => new ClaimsIdentity(
            i.Claims.Select(c => c.Type == i.RoleClaimType && c.Value == Roles.Admin ? new Claim(c.Type, Roles.Staff) : c),
            i.AuthenticationType, i.NameClaimType, i.RoleClaimType));
        var handover = new ClaimsIdentity(
            access.Handover.Select(p => new Claim(EverestClaims.HandoverPermission, p)).Prepend(new Claim(EverestClaims.Handover, "true")),
            Marker);
        return new ClaimsPrincipal(narrowed.Append(handover));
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
