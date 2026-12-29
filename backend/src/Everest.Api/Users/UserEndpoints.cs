using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Everest.Api.Audit;
using Everest.Api.Auth;
using Everest.Infrastructure.Audit;
using Everest.Api.Common;
using Everest.Domain.Agents;
using Everest.Infrastructure.Identity;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Users;

/// <summary>
/// A company account gives its <see cref="Positions">position</see> (its role follows from it); an
/// agent account gives Role "Agent" and the agent. Role alone (Admin or Staff) is still accepted and
/// means CEO or Employee.
/// </summary>
public record CreateUserRequest(
    [Required, MaxLength(200)] string FullName,
    [Required, EmailAddress, MaxLength(254)] string Email,
    [Required] string Password,
    string? Role = null,
    Guid? AgentId = null,
    [RegularExpression("^(ar|en|tr)$")] string PreferredLanguage = "ar",
    [MaxLength(40)] string? Position = null,
    /// <summary>The markets an employee works with; a market manager needs one at least. The CEO and the deputy see all of them.</summary>
    List<Guid>? MarketIds = null);

public record UpdateUserRequest(
    [Required, MaxLength(200)] string FullName,
    [Required, EmailAddress, MaxLength(254)] string Email,
    string? Role = null,
    [RegularExpression("^(ar|en|tr)$")] string PreferredLanguage = "ar",
    [MaxLength(40)] string? Position = null,
    /// <summary>Null leaves the markets as they are.</summary>
    List<Guid>? MarketIds = null);

public record ResetPasswordRequest([Required] string NewPassword);

public record UserSummary(
    Guid Id,
    string FullName,
    string Email,
    string Role,
    Guid? AgentId,
    string? AgentName,
    bool IsActive,
    DateTimeOffset? LockedUntil,
    bool MustChangePassword,
    string PreferredLanguage,
    DateTimeOffset CreatedAt,
    DateTimeOffset? LastSignInAt,
    string? Position = null,
    bool TwoFactorEnabled = false,
    List<Everest.Api.Agents.MarketRef>? Markets = null);

/// <param name="Logins">How many accounts the agent has already: one for each of its staff who uses the portal.</param>
public record AvailableAgent(Guid Id, string FullName, string City, AgentStatus Status, int Logins);

/// <summary>
/// Account management: the CEO and the deputy (R11-01). Accounts of managers and management, and
/// anyone's move to or from such a position, are the CEO's alone.
/// </summary>
internal static class UserEndpoints
{
    public static void MapUserEndpoints(this IEndpointRouteBuilder api)
    {
        var users = api.MapGroup("/users").WithTags("Users").RequireAuthorization(Policies.For(Permissions.ManageUsers));

        users.MapGet("/", ListAsync);
        users.MapGet("/available-agents", AvailableAgentsAsync);
        users.MapPost("/", CreateAsync);
        users.MapPut("/{id:guid}", UpdateAsync);
        users.MapPost("/{id:guid}/reset-password", ResetPasswordAsync);
        users.MapPost("/{id:guid}/unlock", UnlockAsync);
        users.MapPost("/{id:guid}/reset-two-factor", ResetTwoFactorAsync);
        users.MapPost("/{id:guid}/deactivate", (Guid id, HttpContext http, UserManager<ApplicationUser> um, EverestDbContext db) =>
            SetActiveAsync(id, false, http, um, db));
        users.MapPost("/{id:guid}/activate", (Guid id, HttpContext http, UserManager<ApplicationUser> um, EverestDbContext db) =>
            SetActiveAsync(id, true, http, um, db));
    }

    /// <summary>Users (optionally one) with role, linked agent name and lockout, newest data from the database.</summary>
    private static async Task<List<UserSummary>> SummariesAsync(EverestDbContext db, DateTimeOffset now, Guid? onlyId = null)
    {
        var users = await db.Users.AsNoTracking()
            .Where(u => onlyId == null || u.Id == onlyId)
            .Select(u => new
            {
                u.Id,
                u.FullName,
                u.Email,
                u.AgentId,
                AgentName = u.Agent == null ? null : u.Agent.FullName,
                u.IsActive,
                u.LockoutEnd,
                u.MustChangePassword,
                u.PreferredLanguage,
                u.CreatedAt,
                u.LastSignInAt,
                u.Position,
                u.TwoFactorEnabled,
            })
            .OrderBy(u => u.FullName)
            .ToListAsync();

        var ids = users.Select(u => u.Id).ToList();
        var roles = await (
                from ur in db.UserRoles
                join r in db.Roles on ur.RoleId equals r.Id
                where ids.Contains(ur.UserId)
                select new { ur.UserId, r.Name })
            .ToDictionaryAsync(x => x.UserId, x => x.Name ?? "");

        var markets = (await (
                from um in db.UserMarkets
                join m in db.Markets on um.MarketId equals m.Id
                where ids.Contains(um.UserId)
                orderby m.CreatedAt, m.Id
                select new { um.UserId, Market = m }).AsNoTracking().ToListAsync())
            .ToLookup(x => x.UserId, x => Everest.Api.Agents.MarketRef.Of(x.Market));

        return users.Select(u => new UserSummary(
            u.Id,
            u.FullName,
            u.Email!,
            roles.GetValueOrDefault(u.Id) ?? "",
            u.AgentId,
            u.AgentName,
            u.IsActive,
            u.LockoutEnd > now ? u.LockoutEnd : null,
            u.MustChangePassword,
            u.PreferredLanguage,
            u.CreatedAt,
            u.LastSignInAt,
            u.Position,
            u.TwoFactorEnabled,
            // The management isn't limited by market, and an agent only has their own students.
            roles.GetValueOrDefault(u.Id) == Roles.Staff ? markets[u.Id].ToList() : null)).ToList();
    }

    private static async Task<Ok<List<UserSummary>>> ListAsync(EverestDbContext db, CompanyClock clock) =>
        TypedResults.Ok(await SummariesAsync(db, clock.Now));

    /// <summary>The agents, for the "new agent account" picker.</summary>
    private static async Task<Ok<List<AvailableAgent>>> AvailableAgentsAsync(EverestDbContext db) =>
        TypedResults.Ok(await db.Agents
            .OrderBy(a => a.FullName)
            .Select(a => new AvailableAgent(a.Id, a.FullName, a.City, a.Status, db.Users.Count(u => u.AgentId == a.Id)))
            .ToListAsync());

    private static async Task<Results<Created<UserSummary>, ValidationProblem, ProblemHttpResult>> CreateAsync(
        CreateUserRequest request, HttpContext http, UserManager<ApplicationUser> userManager, EverestDbContext db,
        CompanyClock clock)
    {
        var errors = new Dictionary<string, string[]>();
        var (role, position) = ResolveRole(request.Role, request.Position, errors);
        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        if (!MayManage(http, position))
        {
            return CeoOnly;
        }

        if (role == Roles.Agent)
        {
            if (request.AgentId is not { } agentId || !await db.Agents.AnyAsync(a => a.Id == agentId))
            {
                errors["agentId"] = ["An agent account must be linked to an existing agent."];
            }
        }
        else if (request.AgentId is not null)
        {
            errors["agentId"] = ["Only agent accounts can be linked to an agent."];
        }

        var markets = await MarketsAsync(db, role, position, request.MarketIds ?? [], [], errors);

        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        var user = new ApplicationUser
        {
            FullName = request.FullName.Trim(),
            Email = request.Email.Trim(),
            UserName = request.Email.Trim(),
            AgentId = request.AgentId,
            Position = position,
            PreferredLanguage = request.PreferredLanguage,
            // The admin knows this password; the user replaces it on first sign-in.
            MustChangePassword = true,
        };

        await using var tx = await db.Database.BeginTransactionAsync();
        var result = await userManager.CreateAsync(user, request.Password);
        if (result.Succeeded)
        {
            result = await userManager.AddToRoleAsync(user, role!);
        }

        if (!result.Succeeded)
        {
            return TypedResults.ValidationProblem(result.ToErrorDictionary());
        }

        db.UserMarkets.AddRange(markets.Select(m => new UserMarket { UserId = user.Id, MarketId = m }));
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        var summary = (await SummariesAsync(db, clock.Now, user.Id)).Single();
        return TypedResults.Created($"/api/users/{user.Id}", summary);
    }

    private static async Task<Results<Ok<UserSummary>, NotFound, ValidationProblem, ProblemHttpResult>> UpdateAsync(
        Guid id, UpdateUserRequest request, HttpContext http, UserManager<ApplicationUser> userManager,
        EverestDbContext db, CompanyClock clock)
    {
        var user = await userManager.FindByIdAsync(id.ToString());
        if (user is null)
        {
            return TypedResults.NotFound();
        }

        var currentRole = (await userManager.GetRolesAsync(user)).SingleOrDefault();
        string? newRole;
        string? newPosition;
        if (currentRole == Roles.Agent)
        {
            // Agent accounts belong to an agent; they have no position and stay agent accounts.
            if ((request.Role ?? Roles.Agent) != Roles.Agent || request.Position is not null)
            {
                return Problems.Validation("role", "Agent accounts stay agent accounts.");
            }

            (newRole, newPosition) = (Roles.Agent, null);
        }
        else
        {
            var errors = new Dictionary<string, string[]>();
            // Role alone, as before positions: keep the position when the role it gives doesn't change.
            var keepPosition = request.Position is null && request.Role is not null
                && Positions.Find(user.Position)?.Role == request.Role;
            (newRole, newPosition) = keepPosition
                ? (request.Role, user.Position)
                : ResolveRole(request.Role, request.Position, errors);
            if (errors.Count > 0)
            {
                return TypedResults.ValidationProblem(errors);
            }

            if (newRole == Roles.Agent)
            {
                return Problems.Validation("role", "Company accounts can't become agent accounts.");
            }
        }

        if (!MayManage(http, user.Position) || !MayManage(http, newPosition))
        {
            return CeoOnly;
        }

        var current = await db.UserMarkets.Where(m => m.UserId == id).ToListAsync();
        var had = current.Select(m => m.MarketId).ToList();
        var marketErrors = new Dictionary<string, string[]>();
        var markets = await MarketsAsync(db, newRole, newPosition, request.MarketIds ?? had, had, marketErrors);
        if (marketErrors.Count > 0)
        {
            return TypedResults.ValidationProblem(marketErrors);
        }

        // Someone given account management widens nobody's view on their own account.
        if (IsSelf(http, user) && !markets.ToHashSet().SetEquals(had))
        {
            return Problems.Validation("marketIds", "You cannot change your own markets.");
        }

        var roleChanges = newRole != currentRole;
        var positionChanges = newPosition != user.Position;
        await using var tx = await db.Database.BeginTransactionAsync();
        if ((roleChanges || positionChanges) && IsSelf(http, user))
        {
            return Problems.Validation("position", "You cannot change your own position.");
        }

        if (roleChanges)
        {

            if (currentRole == Roles.Admin)
            {
                await LockAdminsAsync(db);
                if (await IsLastActiveAdminAsync(userManager, user))
                {
                    return Problems.Validation("position", "There must always be at least one active admin.");
                }
            }
        }

        user.FullName = request.FullName.Trim();
        user.PreferredLanguage = request.PreferredLanguage;
        user.Position = newPosition;
        var email = request.Email.Trim();
        if (!string.Equals(user.Email, email, StringComparison.OrdinalIgnoreCase))
        {
            user.Email = email;
            user.UserName = email;
        }

        var result = await userManager.UpdateAsync(user);
        if (result.Succeeded && roleChanges)
        {
            result = await userManager.RemoveFromRoleAsync(user, currentRole!);
            if (result.Succeeded)
            {
                result = await userManager.AddToRoleAsync(user, newRole!);
            }
        }

        // Their cookie still carries the old role and position; make them sign in again.
        if (result.Succeeded && (roleChanges || positionChanges))
        {
            result = await userManager.UpdateSecurityStampAsync(user);
        }

        if (!result.Succeeded)
        {
            return TypedResults.ValidationProblem(result.ToErrorDictionary());
        }

        // Read on every request, so a change of markets needs no new sign-in.
        db.UserMarkets.RemoveRange(current.Where(m => !markets.Contains(m.MarketId)));
        db.UserMarkets.AddRange(markets.Except(had).Select(m => new UserMarket { UserId = id, MarketId = m }));
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return TypedResults.Ok((await SummariesAsync(db, clock.Now, id)).Single());
    }

    /// <summary>
    /// Sets a new temporary password chosen by the admin (no email provider yet). Ends the user's
    /// sessions, clears any lockout, and makes them choose their own password on next sign-in.
    /// </summary>
    private static async Task<Results<NoContent, NotFound, ValidationProblem, ProblemHttpResult>> ResetPasswordAsync(
        Guid id, ResetPasswordRequest request, HttpContext http, UserManager<ApplicationUser> userManager, EverestDbContext db,
        AuditLog audit)
    {
        var user = await userManager.FindByIdAsync(id.ToString());
        if (user is null)
        {
            return TypedResults.NotFound();
        }

        if (!MayManage(http, user.Position))
        {
            return CeoOnly;
        }

        if (IsSelf(http, user))
        {
            return Problems.Validation("id", "Use change password for your own account.");
        }

        var errors = new List<IdentityError>();
        foreach (var validator in userManager.PasswordValidators)
        {
            var check = await validator.ValidateAsync(userManager, user, request.NewPassword);
            errors.AddRange(check.Errors);
        }

        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(IdentityResult.Failed([.. errors]).ToErrorDictionary("newPassword"));
        }

        await using var tx = await db.Database.BeginTransactionAsync();
        user.PasswordHash = userManager.PasswordHasher.HashPassword(user, request.NewPassword);
        user.MustChangePassword = true;
        user.LockoutEnd = null;
        user.AccessFailedCount = 0;
        await userManager.UpdateAsync(user);
        await userManager.UpdateSecurityStampAsync(user);
        // R10-03: whoever sets a password could sign in as that person until they change it. The log keeps who did it,
        // when and to which account, with nothing of the password; the change itself is one of the fields the log
        // never copies.
        await audit.WriteAsync(AuditActions.PasswordReset, "User", user.Id, About(user));
        await tx.CommitAsync();
        return TypedResults.NoContent();
    }

    private static async Task<Results<NoContent, NotFound, ProblemHttpResult>> UnlockAsync(
        Guid id, HttpContext http, UserManager<ApplicationUser> userManager, EverestDbContext db, AuditLog audit)
    {
        var user = await userManager.FindByIdAsync(id.ToString());
        if (user is null)
        {
            return TypedResults.NotFound();
        }

        if (!MayManage(http, user.Position))
        {
            return CeoOnly;
        }

        await using var tx = await db.Database.BeginTransactionAsync();
        await userManager.SetLockoutEndDateAsync(user, null);
        await userManager.ResetAccessFailedCountAsync(user);
        await audit.WriteAsync(AuditActions.AccountUnlocked, "User", user.Id, About(user));
        await tx.CommitAsync();
        return TypedResults.NoContent();
    }

    private static async Task<Results<NoContent, NotFound, ValidationProblem, ProblemHttpResult>> SetActiveAsync(
        Guid id, bool active, HttpContext http, UserManager<ApplicationUser> userManager, EverestDbContext db)
    {
        var user = await userManager.FindByIdAsync(id.ToString());
        if (user is null)
        {
            return TypedResults.NotFound();
        }

        if (!MayManage(http, user.Position))
        {
            return CeoOnly;
        }

        await using var tx = await db.Database.BeginTransactionAsync();
        if (!active)
        {
            if (IsSelf(http, user))
            {
                return Problems.Validation("id", "You cannot deactivate your own account.");
            }

            if (await userManager.IsInRoleAsync(user, Roles.Admin))
            {
                await LockAdminsAsync(db);
                if (await IsLastActiveAdminAsync(userManager, user))
                {
                    return Problems.Validation("id", "There must always be at least one active admin.");
                }
            }
        }

        user.IsActive = active;
        await userManager.UpdateAsync(user);
        // Invalidates the user's existing sessions.
        await userManager.UpdateSecurityStampAsync(user);
        await tx.CommitAsync();
        return TypedResults.NoContent();
    }

    /// <summary>
    /// For someone who lost their phone: turns two-step sign-in off and drops the old key and recovery
    /// codes. If their position requires it, they must set it up again at their next sign-in.
    /// </summary>
    private static async Task<Results<NoContent, NotFound, ValidationProblem, ProblemHttpResult>> ResetTwoFactorAsync(
        Guid id, HttpContext http, UserManager<ApplicationUser> userManager, AuditLog audit)
    {
        var user = await userManager.FindByIdAsync(id.ToString());
        if (user is null)
        {
            return TypedResults.NotFound();
        }

        if (IsSelf(http, user))
        {
            return Problems.Validation("id", "Another admin must reset your two-step sign-in.");
        }

        if (!MayManage(http, user.Position))
        {
            return CeoOnly;
        }

        await userManager.SetTwoFactorEnabledAsync(user, false);
        await userManager.ResetAuthenticatorKeyAsync(user);
        await userManager.GenerateNewTwoFactorRecoveryCodesAsync(user, 0);
        // Ends their sessions everywhere.
        await userManager.UpdateSecurityStampAsync(user);
        await audit.WriteAsync(AuditActions.TwoFactorReset, "User", user.Id, About(user));
        return TypedResults.NoContent();
    }

    /// <summary>Whose account a log line is about, for whoever reads the log: the actor is someone else here.</summary>
    private static object About(ApplicationUser user) => new { account = user.Email };

    internal static readonly ProblemHttpResult CeoOnly = TypedResults.Problem(
        title: "Only the CEO can change accounts of managers and management.",
        statusCode: StatusCodes.Status403Forbidden,
        extensions: new Dictionary<string, object?> { ["code"] = "ceo_only" });

    /// <summary>R11-01: the deputy manages staff accounts; manager and management accounts need the CEO.</summary>
    private static bool MayManage(HttpContext http, string? position) => MayManage(http.User, position);

    internal static bool MayManage(ClaimsPrincipal user, string? position) =>
        !Positions.IsManager(position) || user.Can(Permissions.ManageManagerAccounts);

    /// <summary>
    /// The role and position a request asks for. A position decides the role; an agent account has
    /// none. Role alone (as before positions existed) means CEO for Admin, Employee for Staff.
    /// </summary>
    private static (string? Role, string? Position) ResolveRole(
        string? role, string? position, Dictionary<string, string[]> errors)
    {
        if (role == Roles.Agent)
        {
            if (position is not null)
            {
                errors["position"] = ["Agent accounts have no position."];
            }

            return (Roles.Agent, null);
        }

        if (position is not null)
        {
            if (Positions.Find(position) is not { } info)
            {
                errors["position"] = [$"Position must be one of: {string.Join(", ", Positions.All.Select(p => p.Name))}."];
                return (null, null);
            }

            if (role is not null && role != info.Role)
            {
                errors["role"] = [$"The position {position} has the role {info.Role}."];
            }

            return (info.Role, position);
        }

        return role switch
        {
            Roles.Admin => (Roles.Admin, Positions.Ceo),
            Roles.Staff => (Roles.Staff, Positions.Employee),
            _ => Fail(),
        };

        (string?, string?) Fail()
        {
            errors["position"] = ["Choose a position (or the Agent role for an agent account)."];
            return (null, null);
        }
    }

    /// <summary>
    /// The markets an account gets: open ones, or those it <paramref name="had"/> already. A market manager needs one
    /// and never gets the founder's portfolio (R03-02). Management sees every market and agents have none.
    /// </summary>
    private static async Task<List<Guid>> MarketsAsync(
        EverestDbContext db, string? role, string? position, List<Guid> asked, List<Guid> had, Dictionary<string, string[]> errors)
    {
        if (role != Roles.Staff)
        {
            return [];
        }

        var wanted = asked.Distinct().ToList();
        var markets = await db.Markets.AsNoTracking().Where(m => wanted.Contains(m.Id)).ToListAsync();
        if (markets.Count != wanted.Count || markets.Any(m => !m.IsActive && !had.Contains(m.Id)))
        {
            errors["marketIds"] = ["Choose markets that are open."];
        }
        else if (position == Positions.MarketManager && markets.Any(m => m.IsFounder))
        {
            errors["marketIds"] = ["A market manager doesn't get the founder's portfolio."];
        }
        else if (position == Positions.MarketManager && markets.Count == 0)
        {
            errors["marketIds"] = ["Choose at least one market for a market manager."];
        }

        return wanted;
    }

    private static bool IsSelf(HttpContext http, ApplicationUser user) => http.User.UserId() == user.Id;

    /// <summary>
    /// Safeguard: the system must never end up with no active admin. Through the API the acting
    /// admin is always another active admin, so this mostly guards against sessions that outlive
    /// a deactivation (up to the security-stamp check interval).
    /// </summary>
    private static Task LockAdminsAsync(EverestDbContext db) =>
        // Held until the transaction ends: two admins deactivating (or demoting) each other at the same moment
        // take turns, so the second one sees the first change and the last active admin always stays.
        db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(hashtext('everest.admins'))");

    private static async Task<bool> IsLastActiveAdminAsync(UserManager<ApplicationUser> userManager, ApplicationUser user) =>
        !(await userManager.GetUsersInRoleAsync(Roles.Admin)).Any(a => a.Id != user.Id && a.IsActive);
}
