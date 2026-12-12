using System.ComponentModel.DataAnnotations;
using Everest.Api.Auth;
using Everest.Api.Common;
using Everest.Domain.Agents;
using Everest.Infrastructure.Identity;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Users;

public record CreateUserRequest(
    [Required, MaxLength(200)] string FullName,
    [Required, EmailAddress, MaxLength(254)] string Email,
    [Required] string Password,
    [Required] string Role,
    Guid? AgentId = null,
    [RegularExpression("^(ar|en|tr)$")] string PreferredLanguage = "ar");

public record UpdateUserRequest(
    [Required, MaxLength(200)] string FullName,
    [Required, EmailAddress, MaxLength(254)] string Email,
    [Required] string Role,
    [RegularExpression("^(ar|en|tr)$")] string PreferredLanguage = "ar");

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
    DateTimeOffset? LastSignInAt);

public record AvailableAgent(Guid Id, string FullName, string City, AgentStatus Status);

/// <summary>Account management. Admin only.</summary>
internal static class UserEndpoints
{
    public static void MapUserEndpoints(this IEndpointRouteBuilder api)
    {
        var users = api.MapGroup("/users").WithTags("Users").RequireAuthorization(Policies.Admin);

        users.MapGet("/", ListAsync);
        users.MapGet("/available-agents", AvailableAgentsAsync);
        users.MapPost("/", CreateAsync);
        users.MapPut("/{id:guid}", UpdateAsync);
        users.MapPost("/{id:guid}/reset-password", ResetPasswordAsync);
        users.MapPost("/{id:guid}/unlock", UnlockAsync);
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
            u.LastSignInAt)).ToList();
    }

    private static async Task<Ok<List<UserSummary>>> ListAsync(EverestDbContext db, CompanyClock clock) =>
        TypedResults.Ok(await SummariesAsync(db, clock.Now));

    /// <summary>Agents that don't have a login yet, for the "new agent account" picker.</summary>
    private static async Task<Ok<List<AvailableAgent>>> AvailableAgentsAsync(EverestDbContext db) =>
        TypedResults.Ok(await db.Agents
            .Where(a => !db.Users.Any(u => u.AgentId == a.Id))
            .OrderBy(a => a.FullName)
            .Select(a => new AvailableAgent(a.Id, a.FullName, a.City, a.Status))
            .ToListAsync());

    private static async Task<Results<Created<UserSummary>, ValidationProblem>> CreateAsync(
        CreateUserRequest request, UserManager<ApplicationUser> userManager, EverestDbContext db, CompanyClock clock)
    {
        var errors = new Dictionary<string, string[]>();
        if (!Roles.All.Contains(request.Role))
        {
            errors["role"] = [$"Role must be one of: {string.Join(", ", Roles.All)}."];
        }
        else if (request.Role == Roles.Agent)
        {
            if (request.AgentId is not { } agentId || !await db.Agents.AnyAsync(a => a.Id == agentId))
            {
                errors["agentId"] = ["An agent account must be linked to an existing agent."];
            }
            else if (await db.Users.AnyAsync(u => u.AgentId == agentId))
            {
                errors["agentId"] = ["This agent already has an account."];
            }
        }
        else if (request.AgentId is not null)
        {
            errors["agentId"] = ["Only agent accounts can be linked to an agent."];
        }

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
            PreferredLanguage = request.PreferredLanguage,
            // The admin knows this password; the user replaces it on first sign-in.
            MustChangePassword = true,
        };

        await using var tx = await db.Database.BeginTransactionAsync();
        var result = await userManager.CreateAsync(user, request.Password);
        if (result.Succeeded)
        {
            result = await userManager.AddToRoleAsync(user, request.Role);
        }

        if (!result.Succeeded)
        {
            return TypedResults.ValidationProblem(result.ToErrorDictionary());
        }

        await tx.CommitAsync();
        var summary = (await SummariesAsync(db, clock.Now, user.Id)).Single();
        return TypedResults.Created($"/api/users/{user.Id}", summary);
    }

    private static async Task<Results<Ok<UserSummary>, NotFound, ValidationProblem>> UpdateAsync(
        Guid id, UpdateUserRequest request, HttpContext http, UserManager<ApplicationUser> userManager,
        EverestDbContext db, CompanyClock clock)
    {
        var user = await userManager.FindByIdAsync(id.ToString());
        if (user is null)
        {
            return TypedResults.NotFound();
        }

        var currentRole = (await userManager.GetRolesAsync(user)).SingleOrDefault();
        var roleChanges = request.Role != currentRole;
        await using var tx = await db.Database.BeginTransactionAsync();
        if (roleChanges)
        {
            // Agent accounts belong to an agent; company accounts can't become agents.
            if (currentRole == Roles.Agent || request.Role == Roles.Agent || !Roles.All.Contains(request.Role))
            {
                return Problems.Validation("role", "Only Admin and Staff can be switched with each other.");
            }

            if (IsSelf(http, user))
            {
                return Problems.Validation("role", "You cannot change your own role.");
            }

            if (currentRole == Roles.Admin)
            {
                await LockAdminsAsync(db);
                if (await IsLastActiveAdminAsync(userManager, user))
                {
                    return Problems.Validation("role", "There must always be at least one active admin.");
                }
            }
        }

        user.FullName = request.FullName.Trim();
        user.PreferredLanguage = request.PreferredLanguage;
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
                result = await userManager.AddToRoleAsync(user, request.Role);
            }

            // Their cookie still carries the old role; make them sign in again.
            if (result.Succeeded)
            {
                result = await userManager.UpdateSecurityStampAsync(user);
            }
        }

        if (!result.Succeeded)
        {
            return TypedResults.ValidationProblem(result.ToErrorDictionary());
        }

        await tx.CommitAsync();
        return TypedResults.Ok((await SummariesAsync(db, clock.Now, id)).Single());
    }

    /// <summary>
    /// Sets a new temporary password chosen by the admin (no email provider yet). Ends the user's
    /// sessions, clears any lockout, and makes them choose their own password on next sign-in.
    /// </summary>
    private static async Task<Results<NoContent, NotFound, ValidationProblem>> ResetPasswordAsync(
        Guid id, ResetPasswordRequest request, HttpContext http, UserManager<ApplicationUser> userManager)
    {
        var user = await userManager.FindByIdAsync(id.ToString());
        if (user is null)
        {
            return TypedResults.NotFound();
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
            return TypedResults.ValidationProblem(IdentityResult.Failed([.. errors]).ToErrorDictionary());
        }

        user.PasswordHash = userManager.PasswordHasher.HashPassword(user, request.NewPassword);
        user.MustChangePassword = true;
        user.LockoutEnd = null;
        user.AccessFailedCount = 0;
        await userManager.UpdateAsync(user);
        await userManager.UpdateSecurityStampAsync(user);
        return TypedResults.NoContent();
    }

    private static async Task<Results<NoContent, NotFound>> UnlockAsync(Guid id, UserManager<ApplicationUser> userManager)
    {
        var user = await userManager.FindByIdAsync(id.ToString());
        if (user is null)
        {
            return TypedResults.NotFound();
        }

        await userManager.SetLockoutEndDateAsync(user, null);
        await userManager.ResetAccessFailedCountAsync(user);
        return TypedResults.NoContent();
    }

    private static async Task<Results<NoContent, NotFound, ValidationProblem>> SetActiveAsync(
        Guid id, bool active, HttpContext http, UserManager<ApplicationUser> userManager, EverestDbContext db)
    {
        var user = await userManager.FindByIdAsync(id.ToString());
        if (user is null)
        {
            return TypedResults.NotFound();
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
