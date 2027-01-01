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
/// What a download's line says (R10-03): the record the file belongs to, so the line is found with that record's and
/// opens it; the file's name; what kind of paper it is on that record; the record's name as it was then; and the
/// stored file itself, since two files on a record can carry one name.
/// </summary>
internal sealed record Download(string EntityType, Guid EntityId, string? File, string? Paper, string? Label, Guid? FileId = null)
{
    /// <summary>The line's details, without what isn't known.</summary>
    public Dictionary<string, string> Details() =>
        new[] { (Key: "file", Value: File), (Key: "paper", Value: Paper), (Key: "label", Value: Label), (Key: "fileId", Value: FileId?.ToString()) }
            .Where(d => d.Value is not null).ToDictionary(d => d.Key, d => d.Value!);
}

/// <summary>
/// Events that aren't a saved record change: viewing, downloading, exporting, signing in. Written
/// with its own INSERT, so it never saves anything else the request has pending.
/// </summary>
internal sealed class AuditLog(EverestDbContext db, IAuditActorAccessor actors, TimeProvider clock)
{
    /// <summary>
    /// What this request hands out, said by the endpoint that knows it. <see cref="AuditFilters.AuditView"/> writes the
    /// line from it once the answer is a success.
    /// </summary>
    public Download? Taken { get; set; }

    /// <summary>
    /// A record opened again within this long is the same look at it: an open page reloads its data by itself, and each
    /// time would bury the rest of the log.
    /// </summary>
    private static readonly TimeSpan SameView = TimeSpan.FromMinutes(5);

    public async Task WriteViewAsync(string entityType, object? entityId)
    {
        var me = actors.Current.UserId;
        var id = entityId?.ToString();
        var since = clock.GetUtcNow() - SameView;
        if (!await db.AuditEntries.AnyAsync(a =>
                a.UserId == me && a.EntityType == entityType && a.EntityId == id && a.Action == AuditActions.View && a.At > since))
        {
            await WriteAsync(AuditActions.View, entityType, id);
        }
    }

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
    /// successfully. The record's id comes from the route's <paramref name="key"/>; a screen of many records has none.
    /// </summary>
    public static TBuilder AuditView<TBuilder>(this TBuilder builder, string entityType, string action = AuditActions.View, string key = "id")
        where TBuilder : IEndpointConventionBuilder =>
        builder.AddEndpointFilter(async (context, next) =>
        {
            var result = await next(context);
            var answer = result is INestedHttpResult nested ? nested.Result : result;
            var status = answer is IStatusCodeHttpResult { StatusCode: { } code } ? code : StatusCodes.Status200OK;
            if (status < 400)
            {
                var http = context.HttpContext;
                var log = http.RequestServices.GetRequiredService<AuditLog>();
                await (action == AuditActions.View ? log.WriteViewAsync(entityType, http.GetRouteValue(key))
                    : log.Taken is { } taken ? log.WriteAsync(action, taken.EntityType, taken.EntityId, taken.Details())
                    : log.WriteAsync(action, entityType, http.GetRouteValue(key)));
            }

            return result;
        });
}
