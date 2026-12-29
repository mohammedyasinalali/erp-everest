using Everest.Infrastructure.Identity;

namespace Everest.Api.Auth;

public static class Policies
{
    /// <summary>Company users: Admin or Staff.</summary>
    public const string Staff = "staff";

    /// <summary>The management, the CEO and the deputy: not one of them whose account is only kept for a handover.</summary>
    public const string Admin = "admin";

    public const string Agent = "agent";

    /// <summary>Company staff or an agent (e.g. the fees catalog).</summary>
    public const string StaffOrAgent = "staff-or-agent";

    /// <summary>Admins and Human Resources staff (see <see cref="HrRequirement"/>).</summary>
    public const string Hr = "hr";

    public const string PermissionPrefix = "permission:";

    /// <summary>The policy for one of <see cref="Permissions"/>: allowed when the user's position has it.</summary>
    public static string For(string permission) => PermissionPrefix + permission;

    public static readonly string[] AllPermissions =
    [
        Permissions.ManageUsers, Permissions.ManageManagerAccounts, Permissions.CreateAgents, Permissions.ManageAgents,
        Permissions.ManageEnrollments, Permissions.Export,
        Permissions.ViewAudit, Permissions.ProcessAdmissions, Permissions.EditRegistered, Permissions.ChangePassport,
        Permissions.SeeStudentOwner, Permissions.TransferAgents, Permissions.ApproveAgentTransfers, Permissions.ImportData,
        Permissions.ManageAgreements, Permissions.ChooseRoute, Permissions.ManageCommissions, Permissions.ReviewCommissions,
        Permissions.ApprovePayouts, Permissions.ManageLeads, Permissions.SeeAllLeads, Permissions.ApproveOffers,
        Permissions.ViewReports, Permissions.ManageReports,
        Permissions.ViewTreasury, Permissions.RecordCash, Permissions.SuperviseTreasury, Permissions.GovernTreasury,
        Permissions.FounderAccount,
        Permissions.ManagePayroll, Permissions.ApprovePayroll,
        Permissions.ViewGrants, Permissions.ManageGrants, Permissions.SellGrants, Permissions.ApproveGrantLoss, Permissions.ValueGrants,
        Permissions.ManageServices, Permissions.ManageFunding, Permissions.AssignTasks,
        Permissions.SeeDirectStudents, Permissions.AssignStudents, Permissions.EditStudents, Permissions.ManagePrograms,
        Permissions.OpenDepartures,
    ];
}

public static class EverestClaims
{
    public const string AgentId = "everest:agent_id";
    public const string FullName = "everest:full_name";
    public const string MustChangePassword = "everest:must_change_password";
    public const string Position = "everest:position";

    /// <summary>A permission a manager gave the user on top of their position's; added on each request.</summary>
    public const string ExtraPermission = "everest:extra_permission";

    /// <summary>The id of a market the employee works with; added on each request.</summary>
    public const string Market = "everest:market";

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

    /// <summary>
    /// The account belongs to a leaving employee in their handover time (R09-04): it does what the management named
    /// and nothing that only its role, its department or its place in a chain would allow.
    /// </summary>
    public static bool InHandover(this System.Security.Claims.ClaimsPrincipal user) =>
        user.HasClaim(c => c.Type == EverestClaims.Handover);

    /// <summary>The CEO or the deputy, still in the job. Ask this, not the role, wherever the management gets more.</summary>
    public static bool IsManagement(this System.Security.Claims.ClaimsPrincipal user) =>
        user.IsInRole(Roles.Admin) && !user.InHandover();

    public static bool Can(this System.Security.Claims.ClaimsPrincipal user, string permission) =>
        user.InHandover()
            ? user.HasClaim(EverestClaims.HandoverPermission, permission)
            : Permissions.Has(user.Position(), permission) || user.HasClaim(EverestClaims.ExtraPermission, permission);

    /// <summary>
    /// Whether the user approves without a second person. Someone who only holds an approval because it was given to
    /// them never decides on what they entered themselves, or on their own pay.
    /// </summary>
    public static bool ApprovesOwn(this System.Security.Claims.ClaimsPrincipal user, string permission) =>
        user.Can(permission) && Permissions.Has(user.Position(), permission);

    /// <summary>Whether the user may decide on something these people entered or gain from.</summary>
    public static bool MayDecide(this System.Security.Claims.ClaimsPrincipal user, string permission, params Guid?[] parties) =>
        user.Can(permission) && (user.ApprovesOwn(permission) || !parties.Contains(user.UserId()));
}
