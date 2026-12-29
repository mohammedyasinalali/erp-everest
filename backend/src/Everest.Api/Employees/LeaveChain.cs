using System.Security.Claims;
using Everest.Api.Auth;
using Everest.Api.Notifications;
using Everest.Domain.Employees;
using Everest.Domain.Notifications;
using Everest.Infrastructure.Identity;
using Everest.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Employees;

/// <summary>
/// The leave approval chain (R09-01): the employee's manager, then the deputy, then the CEO. Only the CEO's
/// approval approves; until then the leave has no effect on pay or balances.
/// </summary>
internal static class LeaveChain
{
    /// <summary>
    /// Where a new request starts. The deputy's and CEO's own leave goes to the CEO; anyone else's goes to their
    /// manager, or to the deputy when no active manager is set.
    /// </summary>
    public static async Task<LeaveStep> FirstStepAsync(EverestDbContext db, Employee employee)
    {
        var position = employee.UserId is { } userId
            ? await db.Users.Where(u => u.Id == userId).Select(u => u.Position).SingleOrDefaultAsync()
            : null;
        if (position is Positions.Ceo or Positions.Deputy)
        {
            return LeaveStep.Ceo;
        }

        return employee.ManagerId is { } managerId && await db.Users.AnyAsync(u => u.Id == managerId && u.IsActive)
            ? LeaveStep.Manager
            : LeaveStep.Deputy;
    }

    /// <summary>
    /// The part the signed-in user plays for this employee's leave, if any. Nobody but the CEO decides on their
    /// own request.
    /// </summary>
    public static LeaveReviewer? ReviewerFor(ClaimsPrincipal user, Employee employee)
    {
        var me = user.UserId();
        var position = user.Position();
        // An account kept for a handover has no step in the chain (R09-04).
        if (user.InHandover())
        {
            return null;
        }

        if (position == Positions.Ceo)
        {
            return LeaveReviewer.Ceo;
        }

        if (employee.UserId == me)
        {
            return null;
        }

        if (position == Positions.Deputy)
        {
            return LeaveReviewer.Deputy;
        }

        return employee.ManagerId == me ? LeaveReviewer.Manager : null;
    }

    /// <summary>Tells whoever the request now waits for.</summary>
    public static Task NotifyStepAsync(
        Notifier notifier, LeaveRequest request, Employee employee, Dictionary<string, string> data, Guid? except)
    {
        data["step"] = request.Step?.ToString() ?? "";
        return request.Step switch
        {
            LeaveStep.Manager when employee.ManagerId is { } managerId =>
                notifier.ToUsersAsync([managerId], NotificationType.LeaveRequested, data, "/my-leave"),
            LeaveStep.Deputy =>
                notifier.ToPositionsAsync([Positions.Deputy], NotificationType.LeaveRequested, data, $"/employees/{employee.Id}", except),
            LeaveStep.Ceo =>
                notifier.ToPositionsAsync([Positions.Ceo], NotificationType.LeaveRequested, data, $"/employees/{employee.Id}", except),
            _ => Task.CompletedTask,
        };
    }

    /// <summary>What a reviewer needs to know about a request, for its notification.</summary>
    public static Dictionary<string, string> Data(Employee employee, LeaveRequest request, WorkCalendar calendar)
    {
        var data = new Dictionary<string, string>
        {
            ["employee"] = employee.FullName,
            ["type"] = request.Type.ToString(),
            ["days"] = request.WorkingDayCount.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["from"] = request.StartsOn.ToString("yyyy-MM-dd"),
            ["to"] = request.EndsOn.ToString("yyyy-MM-dd"),
        };
        // Allowed, but those who decide are told it goes past the annual allowance.
        if (employee.AnnualLeaveOverBy(request, calendar) is > 0 and var overBy)
        {
            data["overBy"] = overBy.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        return data;
    }
}
