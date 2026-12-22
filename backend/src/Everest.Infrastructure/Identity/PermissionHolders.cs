using Everest.Infrastructure.Persistence;

namespace Everest.Infrastructure.Identity;

/// <summary>Who holds a permission: for telling the right people about something.</summary>
public static class PermissionHolders
{
    /// <summary>Active accounts whose position holds it, and those it was given to on top of their position.</summary>
    public static IQueryable<ApplicationUser> HoldersOf(this EverestDbContext db, string permission)
    {
        var positions = Permissions.PositionsWith(permission);
        return db.Users.Where(u => u.IsActive && u.Position != null
            && (positions.Contains(u.Position)
                || db.ExtraPermissions.Any(p => p.UserId == u.Id && p.Permission == permission && p.RevokedAt == null)));
    }
}
