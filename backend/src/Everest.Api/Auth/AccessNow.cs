using Everest.Api.Delegations;
using Everest.Domain.Employees;
using Everest.Infrastructure.Identity;
using Everest.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Auth;

/// <summary>What changes a company account's access at this very moment, beyond its position.</summary>
/// <param name="Blocked">The employee is leaving and the account was stopped, or its handover time ran out (R09-04).</param>
/// <param name="HandoverUntil">Set while a leaving employee's account is kept for the handover.</param>
/// <param name="Handover">All the account may do during the handover.</param>
/// <param name="Lent">Permissions lent by delegations in force (R11-03); none during a handover.</param>
internal sealed record AccessNow(
    bool Blocked, DateTimeOffset? HandoverUntil, IReadOnlyList<string> Handover, IReadOnlyList<string> Lent)
{
    public static readonly AccessNow Unchanged = new(false, null, [], []);

    public bool InHandover => HandoverUntil is not null;

    /// <summary>Everything the account may do right now.</summary>
    public IReadOnlyList<string> Permissions(string? position) =>
        Blocked ? [] : InHandover ? Handover : Everest.Infrastructure.Identity.Permissions.For(position).Concat(Lent).Distinct().ToList();

    /// <summary>Read once per request: the sign-in check and the permissions both need it.</summary>
    public static async Task<AccessNow> ForRequestAsync(HttpContext http, Guid userId)
    {
        if (http.Items[typeof(AccessNow)] is (Guid known, AccessNow access) && known == userId)
        {
            return access;
        }

        var db = http.RequestServices.GetRequiredService<EverestDbContext>();
        access = await ReadAsync(db, userId, http.RequestServices.GetRequiredService<TimeProvider>().GetUtcNow());
        http.Items[typeof(AccessNow)] = (userId, access);
        return access;
    }

    public static async Task<AccessNow> ReadAsync(EverestDbContext db, Guid userId, DateTimeOffset now)
    {
        var departure = await (
            from d in db.Departures.AsNoTracking()
            join e in db.Employees.AsNoTracking() on d.EmployeeId equals e.Id
            where e.UserId == userId && d.Status == DepartureStatus.Open && d.Decision != DepartureDecision.Pending
            select d).SingleOrDefaultAsync();
        if (departure is null)
        {
            return new AccessNow(false, null, [], await DelegatedPermissions.ActiveAsync(db, userId, now));
        }

        if (departure.BlocksAccess(now))
        {
            return new AccessNow(true, null, [], []);
        }

        // Narrow: only what the management named, and only what the position still holds.
        var position = await db.Users.Where(u => u.Id == userId).Select(u => u.Position).SingleOrDefaultAsync();
        var scope = departure.HandoverPermissions.Where(p => Everest.Infrastructure.Identity.Permissions.Has(position, p)).ToList();
        return new AccessNow(false, departure.HandoverUntil, scope, []);
    }
}
