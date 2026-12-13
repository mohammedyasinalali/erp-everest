using System.Text.Json;
using Everest.Api.Auth;
using Everest.Infrastructure.Identity;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Audit;

public record AuditEntryDto(
    Guid Id,
    DateTimeOffset At,
    Guid? UserId,
    string? UserName,
    string? UserPosition,
    string Action,
    string? EntityType,
    string? EntityId,
    JsonElement? Details,
    string? IpAddress);

public record AuditPage(List<AuditEntryDto> Items, bool HasMore);

/// <summary>The activity log, read-only (R10-03). Nobody can change or delete it, through the API or the database.</summary>
internal static class AuditEndpoints
{
    public const int PageSize = 50;

    public static void MapAuditEndpoints(this IEndpointRouteBuilder api) =>
        api.MapGet("/audit", ListAsync).WithTags("Audit").RequireAuthorization(Policies.For(Permissions.ViewAudit));

    /// <summary>Newest first, <see cref="PageSize"/> lines a page (page 1 is the newest).</summary>
    private static async Task<Ok<AuditPage>> ListAsync(
        HttpContext http,
        EverestDbContext db,
        Guid? userId,
        string? entityType,
        string? entityId,
        string? action,
        DateOnly? from,
        DateOnly? to,
        int page = 1)
    {
        var query = db.AuditEntries.AsNoTracking();

        // R10-03: the deputy doesn't see the CEO's own activity.
        if (http.User.FindFirst(EverestClaims.Position)?.Value != Positions.Ceo)
        {
            query = query.Where(a => a.UserPosition == null || a.UserPosition != Positions.Ceo);
        }

        if (userId is not null)
        {
            query = query.Where(a => a.UserId == userId);
        }

        if (!string.IsNullOrWhiteSpace(entityType))
        {
            query = query.Where(a => a.EntityType == entityType);
        }

        if (!string.IsNullOrWhiteSpace(entityId))
        {
            query = query.Where(a => a.EntityId == entityId);
        }

        if (!string.IsNullOrWhiteSpace(action))
        {
            query = query.Where(a => a.Action == action);
        }

        if (from is { } fromDay)
        {
            var start = new DateTimeOffset(fromDay.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
            query = query.Where(a => a.At >= start);
        }

        if (to is { } toDay)
        {
            var end = new DateTimeOffset(toDay.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
            query = query.Where(a => a.At < end);
        }

        page = Math.Clamp(page, 1, 10_000);
        var rows = await query
            .OrderByDescending(a => a.At).ThenByDescending(a => a.Id)
            .Skip((page - 1) * PageSize)
            .Take(PageSize + 1)
            .ToListAsync();

        var items = rows.Take(PageSize).Select(a => new AuditEntryDto(
                a.Id, a.At, a.UserId, a.UserName, a.UserPosition, a.Action, a.EntityType, a.EntityId,
                a.Details is null ? null : JsonDocument.Parse(a.Details).RootElement.Clone(), a.IpAddress))
            .ToList();
        return TypedResults.Ok(new AuditPage(items, rows.Count > PageSize));
    }
}
