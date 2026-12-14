using System.Security.Claims;
using System.Text.Json;
using Everest.Api.Auth;
using Everest.Infrastructure.Audit;
using Everest.Infrastructure.Identity;
using Everest.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Audit;

/// <summary>The signed-in user of the current request, as the audit log records them.</summary>
internal sealed class HttpAuditActorAccessor(IHttpContextAccessor http) : IAuditActorAccessor
{
    public AuditActor Current => http.HttpContext is { } context ? For(context.User, context) : AuditActor.System;

    public static AuditActor For(ClaimsPrincipal user, HttpContext context) =>
        user.Identity?.IsAuthenticated == true && user.FindFirst(ClaimTypes.NameIdentifier) is not null
            ? new AuditActor(user.UserId(), user.FindFirst(EverestClaims.FullName)?.Value,
                user.FindFirst(EverestClaims.Position)?.Value, Ip(context))
            : new AuditActor(null, null, null, Ip(context));

    public static AuditActor For(ApplicationUser user, HttpContext context) =>
        new(user.Id, user.FullName, user.Position, Ip(context));

    private static string? Ip(HttpContext context) => context.Connection.RemoteIpAddress?.ToString();
}

/// <summary>
/// Events that aren't a saved record change: viewing, downloading, exporting, signing in. Written
/// with its own INSERT, so it never saves anything else the request has pending.
/// </summary>
internal sealed class AuditLog(EverestDbContext db, IAuditActorAccessor actors, TimeProvider clock)
{
    public Task WriteAsync(
        string action, string? entityType = null, object? entityId = null, object? details = null, AuditActor? actor = null)
    {
        var entry = new AuditEntry(
            clock.GetUtcNow(), actor ?? actors.Current, action, entityType, entityId?.ToString(),
            details is null ? null : JsonSerializer.Serialize(details, AuditInterceptorJson.Options));
        return db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO audit_entries (id, at, user_id, user_name, user_position, action, entity_type, entity_id, details, ip_address)
            VALUES ({entry.Id}, {entry.At}, {entry.UserId}, {entry.UserName}, {entry.UserPosition}, {entry.Action},
                    {entry.EntityType}, {entry.EntityId}, CAST({entry.Details} AS jsonb), {entry.IpAddress})
            """);
    }
}

internal static class AuditInterceptorJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };
}

internal static class AuditFilters
{
    /// <summary>
    /// Logs that the signed-in user opened this record (R10-03 "view"), when the endpoint answered
    /// successfully. The record's id comes from the route's {id}.
    /// </summary>
    public static TBuilder AuditView<TBuilder>(this TBuilder builder, string entityType, string action = AuditActions.View)
        where TBuilder : IEndpointConventionBuilder =>
        builder.AddEndpointFilter(async (context, next) =>
        {
            var result = await next(context);
            var status = result is IStatusCodeHttpResult { StatusCode: { } code } ? code : StatusCodes.Status200OK;
            if (status < 400)
            {
                var http = context.HttpContext;
                await http.RequestServices.GetRequiredService<AuditLog>()
                    .WriteAsync(action, entityType, http.GetRouteValue("id"));
            }

            return result;
        });
}
