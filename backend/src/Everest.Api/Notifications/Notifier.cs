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

    /// <summary>Everyone at the company who sees this student.</summary>
    public async Task ToStudentTeamAsync(Guid studentId, NotificationType type, Dictionary<string, string> data, string? link)
    {
        var team = await Agents.MarketScope.WhoSeeAsync(db, db.Users.Where(u => u.IsActive && u.Position != null), studentId);
        await SendAsync(await team.Select(u => u.Id).ToListAsync(), type, data, link);
    }

    /// <summary>The login of an agent, if they have one.</summary>
    public async Task ToAgentAsync(Guid agentId, NotificationType type, Dictionary<string, string> data, string? link)
    {
        var userIds = await db.Users.Where(u => u.AgentId == agentId && u.IsActive).Select(u => u.Id).ToListAsync();
        await SendAsync(userIds, type, data, link);
    }

    /// <summary>
    /// Active company accounts that hold this permission, by position or given to them; about a student, those who see
    /// them. In a handover, an account holds only what was named for it.
    /// </summary>
    public Task ToHoldersAsync(
        string permission, NotificationType type, Dictionary<string, string> data, string? link, Guid? except = null, Guid? studentId = null) =>
        ToAsync(db.HoldersOf(permission), type, data, link, except, studentId);

    /// <summary>
    /// Active company accounts holding one of these positions; about a student (<paramref name="studentId"/>), only
    /// those who see them. An account whose leaving was decided isn't told what goes to its position.
    /// </summary>
    public Task ToPositionsAsync(
        string[] positions, NotificationType type, Dictionary<string, string> data, string? link, Guid? except = null, Guid? studentId = null) =>
        ToAsync(db.InPositions(positions), type, data, link, except, studentId);

    private async Task ToAsync(
        IQueryable<ApplicationUser> users, NotificationType type, Dictionary<string, string> data, string? link, Guid? except, Guid? studentId)
    {
        users = users.Where(u => u.Id != except);
        if (studentId is { } student)
        {
            users = await Agents.MarketScope.WhoSeeAsync(db, users, student);
        }

        await SendAsync(await users.Select(u => u.Id).ToListAsync(), type, data, link);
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
