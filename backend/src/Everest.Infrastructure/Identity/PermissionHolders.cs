using Everest.Domain.Employees;
using Everest.Infrastructure.Persistence;

namespace Everest.Infrastructure.Identity;

/// <summary>Who holds a permission or a position right now: for telling the right people about something.</summary>
public static class PermissionHolders
{
    /// <summary>
    /// Active accounts whose position holds it, and those it was given to on top of their position. An account whose
    /// leaving was decided holds, until the departure is closed, only what its position holds and the management named
    /// for the handover (R09-04).
    /// </summary>
    public static IQueryable<ApplicationUser> HoldersOf(this EverestDbContext db, string permission)
    {
        var positions = Permissions.PositionsWith(permission);
        var decided = Decided(db);
        return db.Users.Where(u => u.IsActive && u.Position != null
            && (decided.Any(d => db.Employees.Any(e => e.Id == d.EmployeeId && e.UserId == u.Id))
                ? positions.Contains(u.Position)
                  && decided.Any(d => d.Decision == DepartureDecision.Handover && d.HandoverPermissions.Contains(permission)
                      && db.Employees.Any(e => e.Id == d.EmployeeId && e.UserId == u.Id))
                : positions.Contains(u.Position)
                  || db.ExtraPermissions.Any(p => p.UserId == u.Id && p.Permission == permission && p.RevokedAt == null)));
    }

    /// <summary>
    /// Active accounts in one of these positions, to be told what the position decides or follows. An account whose
    /// leaving was decided isn't told: it is no longer the management or anyone's manager (R09-04).
    /// </summary>
    public static IQueryable<ApplicationUser> InPositions(this EverestDbContext db, params string[] positions)
    {
        var decided = Decided(db);
        return db.Users.Where(u => u.IsActive && u.Position != null && positions.Contains(u.Position)
            && !decided.Any(d => db.Employees.Any(e => e.Id == d.EmployeeId && e.UserId == u.Id)));
    }

    /// <summary>
    /// Active company accounts whose leaving wasn't decided: who can still be told what they answer for by name, such
    /// as a student or an advance. Once the leaving is decided the account answers for nothing any more (R09-04).
    /// </summary>
    public static IQueryable<ApplicationUser> NotLeaving(this EverestDbContext db)
    {
        var decided = Decided(db);
        return db.Users.Where(u => u.IsActive && u.Position != null
            && !decided.Any(d => db.Employees.Any(e => e.Id == d.EmployeeId && e.UserId == u.Id)));
    }

    /// <summary>The departures that were decided and aren't closed: the account is stopped, or in its handover.</summary>
    private static IQueryable<Departure> Decided(EverestDbContext db) =>
        db.Departures.Where(d => d.Status == DepartureStatus.Open && d.Decision != DepartureDecision.Pending);
}
