namespace Everest.Api.Auth;

/// <summary>
/// While a user still has the password an admin gave them, only the auth endpoints (me, change
/// password, logout) work. Everything else answers 403 with code "password_change_required".
/// </summary>
internal static class PasswordChangeGate
{
    public static IApplicationBuilder UsePasswordChangeGate(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            var path = context.Request.Path;
            if (context.User.HasClaim(EverestClaims.MustChangePassword, "true")
                && path.StartsWithSegments("/api")
                && !path.StartsWithSegments("/api/auth")
                && !path.StartsWithSegments("/api/health"))
            {
                await Results.Problem(
                        title: "Choose a new password first.",
                        statusCode: StatusCodes.Status403Forbidden,
                        extensions: new Dictionary<string, object?> { ["code"] = "password_change_required" })
                    .ExecuteAsync(context);
                return;
            }

            await next(context);
        });
}
