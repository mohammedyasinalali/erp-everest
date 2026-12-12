using System.ComponentModel.DataAnnotations;
using Everest.Domain.Agents;
using Everest.Infrastructure.Identity;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Auth;

public record LoginRequest([Required, EmailAddress] string Email, [Required] string Password, bool RememberMe = false);

public record ChangePasswordRequest([Required] string CurrentPassword, [Required] string NewPassword);

public record CurrentUser(
    Guid Id, string FullName, string Email, string Role, Guid? AgentId, string PreferredLanguage, bool MustChangePassword,
    bool IsHr = false);

internal static class AuthEndpoints
{
    public static void MapAuthEndpoints(this IEndpointRouteBuilder api)
    {
        var auth = api.MapGroup("/auth").WithTags("Auth");

        auth.MapPost("/login", LoginAsync).AllowAnonymous().RequireRateLimiting(AuthSetup.LoginRateLimit);
        auth.MapPost("/logout", LogoutAsync).AllowAnonymous();
        auth.MapGet("/me", MeAsync);
        auth.MapPost("/change-password", ChangePasswordAsync);
    }

    private static async Task<Results<Ok<CurrentUser>, ProblemHttpResult>> LoginAsync(
        LoginRequest request,
        SignInManager<ApplicationUser> signInManager,
        EverestDbContext db,
        TimeProvider clock,
        UnknownEmailLockout unknownEmails)
    {
        // Same answer for unknown email, wrong password and inactive account, so the response
        // doesn't reveal which emails have accounts.
        var invalid = TypedResults.Problem(
            title: "Invalid email or password.", statusCode: StatusCodes.Status401Unauthorized,
            extensions: new Dictionary<string, object?> { ["code"] = "invalid_credentials" });
        var lockedOut = TypedResults.Problem(
            title: "Too many failed attempts. Try again later.", statusCode: StatusCodes.Status401Unauthorized,
            extensions: new Dictionary<string, object?> { ["code"] = "locked_out" });

        var user = await signInManager.UserManager.FindByEmailAsync(request.Email.Trim());
        if (user is null)
        {
            // Unknown emails lock like real accounts, so "locked out" doesn't reveal that an account exists.
            return unknownEmails.Fail(request.Email, request.Password) ? lockedOut : invalid;
        }

        var check = await signInManager.CheckPasswordSignInAsync(user, request.Password, lockoutOnFailure: true);
        if (check.IsLockedOut)
        {
            return lockedOut;
        }

        if (!check.Succeeded || !user.IsActive || !await AgentIsActiveAsync(db, user))
        {
            return invalid;
        }

        user.LastSignInAt = clock.GetUtcNow();
        await signInManager.UserManager.UpdateAsync(user);
        if (request.RememberMe)
        {
            await signInManager.SignInAsync(user, new AuthenticationProperties
            {
                IsPersistent = true,
                ExpiresUtc = clock.GetUtcNow() + AuthSetup.RememberMeFor,
            });
        }
        else
        {
            await signInManager.SignInAsync(user, isPersistent: false);
        }

        var me = await ToCurrentUserAsync(signInManager.UserManager, user);
        return TypedResults.Ok(me with { IsHr = await IsHrAsync(db, user, me.Role) });
    }

    private static async Task<NoContent> LogoutAsync(SignInManager<ApplicationUser> signInManager)
    {
        await signInManager.SignOutAsync();
        return TypedResults.NoContent();
    }

    private static async Task<Results<Ok<CurrentUser>, UnauthorizedHttpResult>> MeAsync(
        HttpContext http, UserManager<ApplicationUser> userManager, EverestDbContext db)
    {
        var user = await userManager.GetUserAsync(http.User);
        if (user is null)
        {
            return TypedResults.Unauthorized();
        }

        var me = await ToCurrentUserAsync(userManager, user);
        return TypedResults.Ok(me with { IsHr = await IsHrAsync(db, user, me.Role) });
    }

    /// <summary>Same rule as the HR policy, for showing or hiding HR screens.</summary>
    private static async Task<bool> IsHrAsync(EverestDbContext db, ApplicationUser user, string role) =>
        role == Roles.Admin
        || (role == Roles.Staff && await db.Employees.AnyAsync(e =>
            e.UserId == user.Id
            && e.Department == Everest.Domain.Employees.Department.HumanResources
            && e.Status == Everest.Domain.Employees.EmployeeStatus.Active));

    private static async Task<Results<NoContent, ValidationProblem, UnauthorizedHttpResult>> ChangePasswordAsync(
        ChangePasswordRequest request, HttpContext http, SignInManager<ApplicationUser> signInManager)
    {
        var user = await signInManager.UserManager.GetUserAsync(http.User);
        if (user is null)
        {
            return TypedResults.Unauthorized();
        }

        if (request.NewPassword == request.CurrentPassword)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                ["newPassword"] = ["The new password must be different from the current one."],
            });
        }

        var result = await signInManager.UserManager.ChangePasswordAsync(user, request.CurrentPassword, request.NewPassword);
        if (!result.Succeeded)
        {
            return TypedResults.ValidationProblem(result.ToErrorDictionary());
        }

        if (user.MustChangePassword)
        {
            user.MustChangePassword = false;
            await signInManager.UserManager.UpdateAsync(user);
        }

        // Re-issue the cookie with the new security stamp so this session stays signed in.
        await signInManager.RefreshSignInAsync(user);
        return TypedResults.NoContent();
    }

    private static async Task<bool> AgentIsActiveAsync(EverestDbContext db, ApplicationUser user) =>
        user.AgentId is not { } agentId
        || await db.Agents.AnyAsync(a => a.Id == agentId && a.Status == AgentStatus.Active);

    internal static async Task<CurrentUser> ToCurrentUserAsync(UserManager<ApplicationUser> userManager, ApplicationUser user)
    {
        var role = (await userManager.GetRolesAsync(user)).SingleOrDefault() ?? "";
        return new CurrentUser(user.Id, user.FullName, user.Email!, role, user.AgentId, user.PreferredLanguage, user.MustChangePassword);
    }

    internal static Dictionary<string, string[]> ToErrorDictionary(this IdentityResult result) =>
        result.Errors.GroupBy(e => e.Code).ToDictionary(g => g.Key, g => g.Select(e => e.Description).ToArray());
}
