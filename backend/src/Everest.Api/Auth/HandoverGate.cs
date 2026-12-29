using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;

namespace Everest.Api.Auth;

/// <summary>
/// What a route that changes something lets an account do during its handover, when the route is open to the role and
/// its handler decides: the account's own things (no permissions named here), or the work of these permissions, once
/// the management named one of them.
/// </summary>
internal sealed record HandoverAccess(string[] Permissions);

/// <summary>
/// A leaving employee's account in its handover time changes only what the management named for it (R09-04). A
/// permission check already knows that. This closes the rest: whatever is open to the role or to every employee.
/// Such a route answers 403 "handover_scope" unless it is behind a permission (the authorization has then checked it
/// against what was named), or says with <see cref="InHandover"/> or <see cref="OwnInHandover"/> what it allows.
/// Reading stays as it is: the account sees its work to hand it over.
/// </summary>
internal static class HandoverGate
{
    /// <summary>
    /// The route is part of the work of these permissions, though it isn't behind them: in a handover it works when one
    /// of them was named. Its handler goes on deciding the rest.
    /// </summary>
    public static TBuilder InHandover<TBuilder>(this TBuilder builder, params string[] permissions)
        where TBuilder : IEndpointConventionBuilder =>
        builder.WithMetadata(new HandoverAccess(permissions));

    /// <summary>
    /// The account's own things, which go on until its last day (its attendance, its leave, the task it was given, the
    /// custody it holds): the handler lets nobody else do them, and asks a permission for anything more.
    /// </summary>
    public static TBuilder OwnInHandover<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder =>
        builder.WithMetadata(new HandoverAccess([]));

    public static IApplicationBuilder UseHandoverGate(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            if (context.User.InHandover()
                && Changes(context.Request.Method)
                // Signing out and one's own password and two-step sign-in.
                && !context.Request.Path.StartsWithSegments("/api/auth")
                && context.GetEndpoint() is { } endpoint
                && !Allows(endpoint, context.User))
            {
                await Results.Problem(
                        title: "During a handover the account changes only what the management named.",
                        statusCode: StatusCodes.Status403Forbidden,
                        extensions: new Dictionary<string, object?> { ["code"] = "handover_scope" })
                    .ExecuteAsync(context);
                return;
            }

            await next(context);
        });

    private static bool Changes(string method) =>
        !(HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method));

    private static bool Allows(Endpoint endpoint, ClaimsPrincipal user) =>
        endpoint.Metadata.GetMetadata<HandoverAccess>() is { } access
            ? access.Permissions.Length == 0 || access.Permissions.Any(user.Can)
            : endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>()
                .Any(a => a.Policy?.StartsWith(Policies.PermissionPrefix, StringComparison.Ordinal) == true);
}
