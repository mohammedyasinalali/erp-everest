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

    /// <summary>The policy for one of <see cref="Permissions"/>: allowed when the user's position has it.</summary>
    public static string For(string permission) => "permission:" + permission;

    public static readonly string[] AllPermissions =
    [
        Permissions.ManageUsers, Permissions.ManageManagerAccounts, Permissions.CreateAgents, Permissions.Export,
        Permissions.ViewAudit, Permissions.ProcessAdmissions, Permissions.EditRegistered, Permissions.ChangePassport,
        Permissions.SeeStudentOwner, Permissions.TransferAgents, Permissions.ApproveAgentTransfers, Permissions.ImportData,
        Permissions.ManageAgreements, Permissions.ChooseRoute, Permissions.ManageCommissions, Permissions.ReviewCommissions,
        Permissions.ApprovePayouts, Permissions.ManageLeads, Permissions.SeeAllLeads, Permissions.ApproveOffers,
        Permissions.ViewReports, Permissions.ManageReports,
        Permissions.ViewTreasury, Permissions.RecordCash, Permissions.SuperviseTreasury, Permissions.GovernTreasury,
        Permissions.ManagePayroll, Permissions.ApprovePayroll,
        Permissions.ViewGrants, Permissions.ManageGrants, Permissions.SellGrants, Permissions.ApproveGrantLoss, Permissions.ValueGrants,
        Permissions.ManageServices, Permissions.ManageFunding, Permissions.ApproveDelegations,
    ];
}

public static class EverestClaims
{
    public const string AgentId = "everest:agent_id";
    public const string FullName = "everest:full_name";
    public const string MustChangePassword = "everest:must_change_password";
    public const string Position = "everest:position";

    /// <summary>A permission lent to the user by a delegation in force right now (R11-03); added on each request.</summary>
    public const string Delegated = "everest:delegated";

    /// <summary>The account belongs to a leaving employee in their handover time (R09-04); added on each request.</summary>
    public const string Handover = "everest:handover";

    /// <summary>One of the few permissions a handover leaves the account.</summary>
    public const string HandoverPermission = "everest:handover_permission";

    /// <summary>The position requires two-step sign-in and the user hasn't turned it on yet.</summary>
    public const string MustSetUpTwoFactor = "everest:must_set_up_2fa";
}

internal static class ClaimsPrincipalExtensions
{
    public static Guid? AgentId(this System.Security.Claims.ClaimsPrincipal user) =>
        Guid.TryParse(user.FindFirst(EverestClaims.AgentId)?.Value, out var id) ? id : null;

    public static Guid UserId(this System.Security.Claims.ClaimsPrincipal user) =>
        Guid.Parse(user.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)!.Value);

    public static bool IsStaff(this System.Security.Claims.ClaimsPrincipal user) =>
        user.IsInRole(Roles.Admin) || user.IsInRole(Roles.Staff);

    public static string? Position(this System.Security.Claims.ClaimsPrincipal user) =>
        user.FindFirst(EverestClaims.Position)?.Value;

    /// <summary>The account of a leaving employee, kept narrow until the handover ends (R09-04).</summary>
    public static bool InHandover(this System.Security.Claims.ClaimsPrincipal user) =>
        user.HasClaim(c => c.Type == EverestClaims.Handover);

    public static bool Can(this System.Security.Claims.ClaimsPrincipal user, string permission) =>
        user.InHandover()
            ? user.HasClaim(EverestClaims.HandoverPermission, permission)
            : Permissions.Has(user.Position(), permission) || user.HasClaim(EverestClaims.Delegated, permission);

    /// <summary>What the user may do right now: their position's permissions and those lent to them.</summary>
    public static IReadOnlyList<string> AllPermissions(this System.Security.Claims.ClaimsPrincipal user) =>
        user.InHandover()
            ? user.FindAll(EverestClaims.HandoverPermission).Select(c => c.Value).ToList()
            : Permissions.For(user.Position()).Concat(user.FindAll(EverestClaims.Delegated).Select(c => c.Value)).Distinct().ToList();
}
