using Everest.Domain.Notifications;
using Everest.Infrastructure.Identity;
using Everest.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Notifications;

/// <summary>
/// Creates notifications for the right people. Called after the change itself was saved: a
/// notification failing to save never undoes the business change.
/// </summary>
public sealed class Notifier(EverestDbContext db, ILogger<Notifier> logger)
{
    /// <summary>Amounts in notification data: invariant, no trailing zeros ("2100", "1600.5").</summary>
    public static string Amount(decimal value) => value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Everyone at the company (Admin and Staff), or only admins.</summary>
    public async Task ToCompanyAsync(
        NotificationType type, Dictionary<string, string> data, string? link, bool adminsOnly = false, Guid? except = null)
    {
        var roles = adminsOnly ? new[] { Roles.Admin } : new[] { Roles.Admin, Roles.Staff };
        var userIds = await (
                from u in db.Users
                join ur in db.UserRoles on u.Id equals ur.UserId
                join r in db.Roles on ur.RoleId equals r.Id
                where u.IsActive && roles.Contains(r.Name!) && u.Id != except
                select u.Id)
            .Distinct()
            .ToListAsync();
        await SendAsync(userIds, type, data, link);
    }

    /// <summary>The login of an agent, if they have one.</summary>
    public async Task ToAgentAsync(Guid agentId, NotificationType type, Dictionary<string, string> data, string? link)
    {
        var userIds = await db.Users.Where(u => u.AgentId == agentId && u.IsActive).Select(u => u.Id).ToListAsync();
        await SendAsync(userIds, type, data, link);
    }

    /// <summary>Active company accounts holding one of these positions.</summary>
    public async Task ToPositionsAsync(
        string[] positions, NotificationType type, Dictionary<string, string> data, string? link, Guid? except = null)
    {
        var userIds = await db.Users
            .Where(u => u.IsActive && u.Position != null && positions.Contains(u.Position) && u.Id != except)
            .Select(u => u.Id)
            .ToListAsync();
        await SendAsync(userIds, type, data, link);
    }

    /// <summary>Specific users (e.g. a task's assignee).</summary>
    public Task ToUsersAsync(List<Guid> userIds, NotificationType type, Dictionary<string, string> data, string? link) =>
        SendAsync(userIds, type, data, link);

    /// <summary>The login linked to an employee record, if any.</summary>
    public async Task ToEmployeeAsync(Guid employeeId, NotificationType type, Dictionary<string, string> data, string? link)
    {
        var userIds = await db.Employees.Where(e => e.Id == employeeId && e.UserId != null)
            .Select(e => e.UserId!.Value).ToListAsync();
        await SendAsync(userIds, type, data, link);
    }

    private async Task SendAsync(List<Guid> userIds, NotificationType type, Dictionary<string, string> data, string? link)
    {
        if (userIds.Count == 0)
        {
            return;
        }

        db.Notifications.AddRange(userIds.Select(id => new Notification(id, type, new Dictionary<string, string>(data), link)));
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException ex)
        {
            // The change that triggered this is already saved; don't fail the request over a notification.
            logger.LogError(ex, "Could not save {Type} notifications", type);
            db.ChangeTracker.Entries<Notification>().Where(e => e.State == EntityState.Added).ToList()
                .ForEach(e => e.State = EntityState.Detached);
        }
    }
}
