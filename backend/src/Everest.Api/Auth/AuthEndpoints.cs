using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Everest.Api.Audit;
using Everest.Domain.Agents;
using Everest.Infrastructure.Audit;
using Everest.Infrastructure.Identity;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Auth;

public record LoginRequest([Required, EmailAddress] string Email, [Required] string Password, bool RememberMe = false);

/// <summary>The second sign-in step: a code from the authenticator app, or one of the recovery codes.</summary>
public record TwoFactorLoginRequest([Required, MaxLength(20)] string Code, bool IsRecoveryCode = false);

public record ChangePasswordRequest([Required] string CurrentPassword, [Required] string NewPassword);

public record CurrentUser(
    Guid Id, string FullName, string Email, string Role, Guid? AgentId, string PreferredLanguage, bool MustChangePassword,
    bool IsHr = false,
    string? Position = null,
    IReadOnlyList<string>? Permissions = null,
    bool TwoFactorEnabled = false,
    bool MustSetUpTwoFactor = false,
    bool HoldsCash = false,
    /// <summary>Set while a leaving employee's account is kept, narrowed, for the handover (R09-04).</summary>
    DateTimeOffset? HandoverUntil = null);

internal static class AuthEndpoints
{
    private const string RememberMeItem = "everest.remember";

    public static void MapAuthEndpoints(this IEndpointRouteBuilder api)
    {
        var auth = api.MapGroup("/auth").WithTags("Auth");

        auth.MapPost("/login", LoginAsync).AllowAnonymous().RequireRateLimiting(AuthSetup.LoginRateLimit);
        auth.MapPost("/login/two-factor", TwoFactorLoginAsync).AllowAnonymous().RequireRateLimiting(AuthSetup.LoginRateLimit);
        auth.MapPost("/logout", LogoutAsync).AllowAnonymous();
        auth.MapGet("/me", MeAsync);
        auth.MapPost("/change-password", ChangePasswordAsync);
        auth.MapTwoFactorEndpoints();
    }

    private static ProblemHttpResult Problem(string title, string code) =>
        TypedResults.Problem(
            title: title, statusCode: StatusCodes.Status401Unauthorized,
            extensions: new Dictionary<string, object?> { ["code"] = code });

    private static readonly ProblemHttpResult LockedOut = Problem("Too many failed attempts. Try again later.", "locked_out");

    private static async Task<Results<Ok<CurrentUser>, ProblemHttpResult>> LoginAsync(
        LoginRequest request,
        HttpContext http,
        SignInManager<ApplicationUser> signInManager,
        EverestDbContext db,
        TimeProvider clock,
        UnknownEmailLockout unknownEmails,
        TwoFactorRules twoFactor,
        AuditLog audit)
    {
        // Same answer for unknown email, wrong password and inactive account, so the response
        // doesn't reveal which emails have accounts.
        var invalid = Problem("Invalid email or password.", "invalid_credentials");

        var user = await signInManager.UserManager.FindByEmailAsync(request.Email.Trim());
        if (user is null)
        {
            // Unknown emails lock like real accounts, so "locked out" doesn't reveal that an account exists.
            return unknownEmails.Fail(request.Email, request.Password) ? LockedOut : invalid;
        }

        var check = await signInManager.CheckPasswordSignInAsync(user, request.Password, lockoutOnFailure: true);
        if (check.IsLockedOut)
        {
            return LockedOut;
        }

        if (!check.Succeeded || !user.IsActive || !await AgentIsActiveAsync(db, user))
        {
            await audit.WriteAsync(AuditActions.SignInFailed, "User", user.Id, actor: HttpAuditActorAccessor.For(user, http));
            return invalid;
        }

        if (user.TwoFactorEnabled)
        {
            // Password is right; the session starts only after the authenticator code.
            var pending = new ClaimsIdentity(IdentityConstants.TwoFactorUserIdScheme);
            pending.AddClaim(new Claim(ClaimTypes.Name, user.Id.ToString()));
            await http.SignInAsync(
                IdentityConstants.TwoFactorUserIdScheme,
                new ClaimsPrincipal(pending),
                new AuthenticationProperties { Items = { [RememberMeItem] = request.RememberMe ? "1" : "0" } });
            return Problem("Enter the code from your authenticator app.", "two_factor_required");
        }

        return TypedResults.Ok(await CompleteSignInAsync(http, signInManager, db, clock, twoFactor, audit, user, request.RememberMe));
    }

    private static async Task<Results<Ok<CurrentUser>, ProblemHttpResult>> TwoFactorLoginAsync(
        TwoFactorLoginRequest request,
        HttpContext http,
        SignInManager<ApplicationUser> signInManager,
        EverestDbContext db,
        TimeProvider clock,
        TwoFactorRules twoFactor,
        AuditLog audit)
    {
        var expired = Problem("Sign in again.", "two_factor_expired");
        var pending = await http.AuthenticateAsync(IdentityConstants.TwoFactorUserIdScheme);
        if (!pending.Succeeded || !Guid.TryParse(pending.Principal.FindFirstValue(ClaimTypes.Name), out var userId))
        {
            return expired;
        }

        var userManager = signInManager.UserManager;
        var user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null || !user.IsActive || !user.TwoFactorEnabled || !await AgentIsActiveAsync(db, user))
        {
            await http.SignOutAsync(IdentityConstants.TwoFactorUserIdScheme);
            return expired;
        }

        if (await userManager.IsLockedOutAsync(user))
        {
            return LockedOut;
        }

        var code = request.Code.Replace(" ", "").Replace("-", "");
        var valid = request.IsRecoveryCode
            ? (await userManager.RedeemTwoFactorRecoveryCodeAsync(user, request.Code.Trim())).Succeeded
            : await userManager.VerifyTwoFactorTokenAsync(user, TokenOptions.DefaultAuthenticatorProvider, code);
        if (!valid)
        {
            await userManager.AccessFailedAsync(user);
            await audit.WriteAsync(
                AuditActions.SignInFailed, "User", user.Id, new { step = "two_factor" }, HttpAuditActorAccessor.For(user, http));
            return await userManager.IsLockedOutAsync(user)
                ? LockedOut
                : Problem("That code is not right.", "invalid_code");
        }

        await userManager.ResetAccessFailedCountAsync(user);
        await http.SignOutAsync(IdentityConstants.TwoFactorUserIdScheme);
        var rememberMe = pending.Properties?.Items.TryGetValue(RememberMeItem, out var remember) == true && remember == "1";
        return TypedResults.Ok(await CompleteSignInAsync(http, signInManager, db, clock, twoFactor, audit, user, rememberMe));
    }

    private static async Task<CurrentUser> CompleteSignInAsync(
        HttpContext http,
        SignInManager<ApplicationUser> signInManager,
        EverestDbContext db,
        TimeProvider clock,
        TwoFactorRules twoFactor,
        AuditLog audit,
        ApplicationUser user,
        bool rememberMe)
    {
        user.LastSignInAt = clock.GetUtcNow();
        await signInManager.UserManager.UpdateAsync(user);
        if (rememberMe)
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

        await audit.WriteAsync(AuditActions.SignIn, "User", user.Id, actor: HttpAuditActorAccessor.For(user, http));
        return await DescribeAsync(signInManager.UserManager, db, twoFactor, user, clock.GetUtcNow());
    }

    private static async Task<NoContent> LogoutAsync(
        HttpContext http, SignInManager<ApplicationUser> signInManager, AuditLog audit)
    {
        if (http.User.Identity?.IsAuthenticated == true)
        {
            await audit.WriteAsync(AuditActions.SignOut, "User", http.User.UserId());
        }

        await signInManager.SignOutAsync();
        await http.SignOutAsync(IdentityConstants.TwoFactorUserIdScheme);
        return TypedResults.NoContent();
    }

    private static async Task<Results<Ok<CurrentUser>, UnauthorizedHttpResult>> MeAsync(
        HttpContext http, UserManager<ApplicationUser> userManager, EverestDbContext db, TwoFactorRules twoFactor, TimeProvider clock)
    {
        var user = await userManager.GetUserAsync(http.User);
        if (user is null)
        {
            return TypedResults.Unauthorized();
        }

        return TypedResults.Ok(await DescribeAsync(userManager, db, twoFactor, user, clock.GetUtcNow()));
    }

    internal static async Task<CurrentUser> DescribeAsync(
        UserManager<ApplicationUser> userManager, EverestDbContext db, TwoFactorRules twoFactor, ApplicationUser user, DateTimeOffset now)
    {
        var me = await ToCurrentUserAsync(userManager, user);
        // What managers gave them on top of their position's own (R11-03),
        // or the narrow scope of a leaving employee's handover (R09-04).
        var access = me.Role == Roles.Agent
            ? new ExtraPermissions.AccessNow(false, null, [], [])
            : await ExtraPermissions.AccessNow.ReadAsync(db, user.Id, now);
        // In a handover the account is nobody's management and not HR: the app shows it what a plain employee sees,
        // plus what was named for it.
        var role = access.InHandover && me.Role == Roles.Admin ? Roles.Staff : me.Role;
        return me with
        {
            Role = role,
            IsHr = !access.InHandover && await IsHrAsync(db, user, me.Role),
            Position = user.Position,
            Permissions = access.Effective(user.Position),
            HandoverUntil = access.HandoverUntil,
            TwoFactorEnabled = user.TwoFactorEnabled,
            MustSetUpTwoFactor = twoFactor.MustSetUp(user),
            // Whoever holds company money sees "my custody", to confirm what's sent to them and count it (R07-02).
            HoldsCash = await db.CashLocations.AnyAsync(l => l.HolderId == user.Id && l.ClosedOn == null),
        };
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
            return TypedResults.ValidationProblem(result.ToErrorDictionary("newPassword"));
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

    /// <summary>What Identity refused, by the request's fields. The email is the user name too.</summary>
    internal static Dictionary<string, string[]> ToErrorDictionary(this IdentityResult result, string passwordField = "password") =>
        result.Errors.GroupBy(e => FieldOf(e.Code, passwordField))
            .ToDictionary(g => g.Key, g => g.Select(e => e.Description).ToArray());

    private static string FieldOf(string code, string passwordField) => code switch
    {
        nameof(IdentityErrorDescriber.PasswordMismatch) => "currentPassword",
        _ when code.StartsWith("Password", StringComparison.Ordinal) => passwordField,
        _ when code.EndsWith("Email", StringComparison.Ordinal) || code.EndsWith("UserName", StringComparison.Ordinal) => "email",
        _ => code,
    };
}
