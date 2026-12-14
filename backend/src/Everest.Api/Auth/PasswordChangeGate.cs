namespace Everest.Api.Auth;

/// <summary>
/// While a user still has the password an admin gave them, or their position needs two-step sign-in
/// and they haven't turned it on, only the auth endpoints (me, change password, two-step setup,
/// logout) work. Everything else answers 403 with code "password_change_required" or
/// "two_factor_setup_required", in that order.
/// </summary>
internal static class PasswordChangeGate
{
    public static IApplicationBuilder UsePasswordChangeGate(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            var path = context.Request.Path;
            if (path.StartsWithSegments("/api")
                && !path.StartsWithSegments("/api/auth")
                && !path.StartsWithSegments("/api/health"))
            {
                var (code, title) =
                    context.User.HasClaim(EverestClaims.MustChangePassword, "true")
                        ? ("password_change_required", "Choose a new password first.")
                        : context.User.HasClaim(EverestClaims.MustSetUpTwoFactor, "true")
                            ? ("two_factor_setup_required", "Turn on two-step sign-in first.")
                            : (null, null);
                if (code is not null)
                {
                    await Results.Problem(
                            title: title,
                            statusCode: StatusCodes.Status403Forbidden,
                            extensions: new Dictionary<string, object?> { ["code"] = code })
                        .ExecuteAsync(context);
                    return;
                }
            }

            await next(context);
        });
}
