using Everest.Infrastructure.Identity;

namespace Everest.Api.Auth;

public static class Policies
{
    /// <summary>Company users: Admin or Staff.</summary>
    public const string Staff = "staff";

    public const string Admin = "admin";

    public const string Agent = "agent";

    /// <summary>Company staff or an agent (e.g. the fees catalog).</summary>
    public const string StaffOrAgent = "staff-or-agent";

    /// <summary>Admins and Human Resources staff (see <see cref="HrRequirement"/>).</summary>
    public const string Hr = "hr";
}

public static class EverestClaims
{
    public const string AgentId = "everest:agent_id";
    public const string FullName = "everest:full_name";
    public const string MustChangePassword = "everest:must_change_password";
}

internal static class ClaimsPrincipalExtensions
{
    public static Guid? AgentId(this System.Security.Claims.ClaimsPrincipal user) =>
        Guid.TryParse(user.FindFirst(EverestClaims.AgentId)?.Value, out var id) ? id : null;

    public static Guid UserId(this System.Security.Claims.ClaimsPrincipal user) =>
        Guid.Parse(user.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)!.Value);

    public static bool IsStaff(this System.Security.Claims.ClaimsPrincipal user) =>
        user.IsInRole(Roles.Admin) || user.IsInRole(Roles.Staff);
}
