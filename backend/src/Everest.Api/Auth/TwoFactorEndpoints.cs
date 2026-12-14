using System.ComponentModel.DataAnnotations;
using System.Text;
using Everest.Api.Audit;
using Everest.Api.Common;
using Everest.Infrastructure.Audit;
using Everest.Infrastructure.Identity;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;

namespace Everest.Api.Auth;

public record TwoFactorStatus(bool Enabled, bool Required, int RecoveryCodesLeft);

/// <summary>
/// What the authenticator app needs: the key to type in, or the otpauth link that opens the app on
/// the phone directly.
/// </summary>
public record TwoFactorSetup(string SharedKey, string AuthenticatorUri);

public record TwoFactorCodeRequest([Required, MaxLength(20)] string Code);

public record RecoveryCodes(IReadOnlyList<string> Codes);

/// <summary>
/// Two-step sign-in with an authenticator app (TOTP), for the signed-in user's own account. Required
/// for management and accounting positions (R11); anyone else may turn it on.
/// </summary>
internal static class TwoFactorEndpoints
{
    private const string Issuer = "Everest";
    private const int RecoveryCodeCount = 10;

    public static void MapTwoFactorEndpoints(this RouteGroupBuilder auth)
    {
        var twoFactor = auth.MapGroup("/two-factor");
        twoFactor.MapGet("/", StatusAsync);
        twoFactor.MapPost("/setup", SetupAsync);
        twoFactor.MapPost("/enable", EnableAsync);
        twoFactor.MapPost("/recovery-codes", NewRecoveryCodesAsync);
        twoFactor.MapPost("/disable", DisableAsync);
    }

    private static async Task<Results<Ok<TwoFactorStatus>, UnauthorizedHttpResult>> StatusAsync(
        HttpContext http, UserManager<ApplicationUser> userManager, TwoFactorRules rules)
    {
        if (await userManager.GetUserAsync(http.User) is not { } user)
        {
            return TypedResults.Unauthorized();
        }

        return TypedResults.Ok(new TwoFactorStatus(
            user.TwoFactorEnabled, rules.IsRequired(user), await userManager.CountRecoveryCodesAsync(user)));
    }

    /// <summary>A new key for the authenticator app. Turning it on still needs a code made from that key.</summary>
    private static async Task<Results<Ok<TwoFactorSetup>, UnauthorizedHttpResult, ProblemHttpResult>> SetupAsync(
        HttpContext http, UserManager<ApplicationUser> userManager, SignInManager<ApplicationUser> signInManager)
    {
        if (await userManager.GetUserAsync(http.User) is not { } user)
        {
            return TypedResults.Unauthorized();
        }

        if (user.TwoFactorEnabled)
        {
            // A new key would silently stop the phone's codes from working.
            return Problems.Conflict("two_factor_already_enabled", "Two-step sign-in is already on.");
        }

        await userManager.ResetAuthenticatorKeyAsync(user);
        // A new key rotates the security stamp, which would end this very session.
        await signInManager.RefreshSignInAsync(user);
        var key = (await userManager.GetAuthenticatorKeyAsync(user))!;
        var label = Uri.EscapeDataString($"{Issuer}:{user.Email}");
        var uri = $"otpauth://totp/{label}?secret={key}&issuer={Uri.EscapeDataString(Issuer)}&digits=6";
        return TypedResults.Ok(new TwoFactorSetup(FormatKey(key), uri));
    }

    private static async Task<Results<Ok<RecoveryCodes>, UnauthorizedHttpResult, ProblemHttpResult, ValidationProblem>> EnableAsync(
        TwoFactorCodeRequest request,
        HttpContext http,
        UserManager<ApplicationUser> userManager,
        SignInManager<ApplicationUser> signInManager,
        AuditLog audit)
    {
        if (await userManager.GetUserAsync(http.User) is not { } user)
        {
            return TypedResults.Unauthorized();
        }

        if (user.TwoFactorEnabled)
        {
            return Problems.Conflict("two_factor_already_enabled", "Two-step sign-in is already on.");
        }

        if (await userManager.GetAuthenticatorKeyAsync(user) is null || !await VerifyAsync(userManager, user, request.Code))
        {
            return Problems.Validation("code", "That code is not right.");
        }

        await userManager.SetTwoFactorEnabledAsync(user, true);
        var codes = await userManager.GenerateNewTwoFactorRecoveryCodesAsync(user, RecoveryCodeCount);
        // Turning it on rotates the security stamp (signs out other devices); keep this one signed in,
        // with claims that no longer ask for the setup.
        await signInManager.RefreshSignInAsync(user);
        await audit.WriteAsync(AuditActions.TwoFactorEnabled, "User", user.Id);
        return TypedResults.Ok(new RecoveryCodes([.. codes!]));
    }

    /// <summary>Replaces the recovery codes (the old ones stop working). Needs a current code.</summary>
    private static async Task<Results<Ok<RecoveryCodes>, UnauthorizedHttpResult, ProblemHttpResult, ValidationProblem>> NewRecoveryCodesAsync(
        TwoFactorCodeRequest request, HttpContext http, UserManager<ApplicationUser> userManager, AuditLog audit)
    {
        if (await userManager.GetUserAsync(http.User) is not { } user)
        {
            return TypedResults.Unauthorized();
        }

        if (!user.TwoFactorEnabled)
        {
            return Problems.Conflict("two_factor_not_enabled", "Two-step sign-in is off.");
        }

        if (!await VerifyAsync(userManager, user, request.Code))
        {
            return Problems.Validation("code", "That code is not right.");
        }

        var codes = await userManager.GenerateNewTwoFactorRecoveryCodesAsync(user, RecoveryCodeCount);
        await audit.WriteAsync(AuditActions.RecoveryCodesRenewed, "User", user.Id);
        return TypedResults.Ok(new RecoveryCodes([.. codes!]));
    }

    private static async Task<Results<NoContent, UnauthorizedHttpResult, ProblemHttpResult, ValidationProblem>> DisableAsync(
        TwoFactorCodeRequest request,
        HttpContext http,
        UserManager<ApplicationUser> userManager,
        SignInManager<ApplicationUser> signInManager,
        TwoFactorRules rules,
        AuditLog audit)
    {
        if (await userManager.GetUserAsync(http.User) is not { } user)
        {
            return TypedResults.Unauthorized();
        }

        if (!user.TwoFactorEnabled)
        {
            return Problems.Conflict("two_factor_not_enabled", "Two-step sign-in is off.");
        }

        if (rules.IsRequired(user))
        {
            return Problems.Conflict("two_factor_required_for_position", "Your position requires two-step sign-in.");
        }

        if (!await VerifyAsync(userManager, user, request.Code))
        {
            return Problems.Validation("code", "That code is not right.");
        }

        await userManager.SetTwoFactorEnabledAsync(user, false);
        await userManager.ResetAuthenticatorKeyAsync(user);
        await signInManager.RefreshSignInAsync(user);
        await audit.WriteAsync(AuditActions.TwoFactorDisabled, "User", user.Id);
        return TypedResults.NoContent();
    }

    private static Task<bool> VerifyAsync(UserManager<ApplicationUser> userManager, ApplicationUser user, string code) =>
        userManager.VerifyTwoFactorTokenAsync(
            user, TokenOptions.DefaultAuthenticatorProvider, code.Replace(" ", "").Replace("-", ""));

    /// <summary>Groups of four, lower case, the way authenticator apps show keys to type in.</summary>
    private static string FormatKey(string key)
    {
        var result = new StringBuilder();
        for (var i = 0; i < key.Length; i += 4)
        {
            if (i > 0)
            {
                result.Append(' ');
            }

            result.Append(key.AsSpan(i, Math.Min(4, key.Length - i)));
        }

        return result.ToString().ToLowerInvariant();
    }
}
