using Everest.Domain.Employees;
using Everest.Infrastructure.Identity;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Auth;

/// <summary>
/// HR: admins, plus staff whose login is linked to an active employee in the Human Resources department.
/// There is no separate HR role: moving someone to or from HR in their employee record changes it.
/// </summary>
public sealed class HrRequirement : IAuthorizationRequirement;

internal sealed class HrHandler(EverestDbContext db) : AuthorizationHandler<HrRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, HrRequirement requirement)
    {
        if (await IsHrAsync(db, context.User))
        {
            context.Succeed(requirement);
        }
    }

    public static async Task<bool> IsHrAsync(EverestDbContext db, System.Security.Claims.ClaimsPrincipal user)
    {
        if (user.IsInRole(Roles.Admin))
        {
            return true;
        }

        // A leaving employee's handover never includes the HR screens (R09-04).
        if (user.InHandover() || !user.IsInRole(Roles.Staff) || user.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier) is null)
        {
            return false;
        }

        var userId = user.UserId();
        return await db.Employees.AnyAsync(e =>
            e.UserId == userId && e.Department == Department.HumanResources && e.Status == EmployeeStatus.Active);
    }
}
