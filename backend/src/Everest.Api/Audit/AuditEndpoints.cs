using System.Text.Json;
using Everest.Api.Auth;
using Everest.Api.Common;
using Everest.Infrastructure.Audit;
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

/// <summary>An account the log can be narrowed to. <c>Agent</c>: an agent's portal account, not an employee's.</summary>
public record AuditAccount(Guid Id, string Name, string? Position, bool Agent, bool Active);

/// <param name="Path">The app's page, such as /payroll/payslips/{id}.</param>
public record PrintedRequest(string? Path);

/// <summary>The activity log, read-only (R10-03). Nobody can change or delete it, through the API or the database.</summary>
internal static class AuditEndpoints
{
    public const int PageSize = 50;

    /// <summary>The records behind the app's pages, by the page's address.</summary>
    private static readonly Dictionary<string, string> Pages = new()
    {
        ["students"] = "Student",
        ["applications"] = "Application",
        ["agents"] = "Agent",
        ["partners"] = "Partner",
        ["commissions"] = "PartnerCommission",
        ["grants"] = "Grant",
        ["sales"] = "Lead",
        ["employees"] = "Employee",
        ["documents"] = "Document",
        ["documents/agent"] = "AgentDocument",
        ["treasury/locations"] = "CashLocation",
        ["treasury/obligations"] = "Obligation",
        ["payroll/payslips"] = "Payslip",
    };

    /// <summary>
    /// A record's line is written under its own name when it is saved, and under its page's name when it is opened or
    /// taken. For these the two differ, and the lines already written can't be renamed: either name asks for both, so a
    /// record's lines are all of them (R10-03).
    /// </summary>
    private static readonly string[][] SameRecord = [["Application", "StudentApplication"], ["File", "StoredFile"]];

    public static void MapAuditEndpoints(this IEndpointRouteBuilder api)
    {
        api.MapGet("/audit", ListAsync).WithTags("Audit").RequireAuthorization(Policies.For(Permissions.ViewAudit));
        api.MapGet("/audit/accounts", AccountsAsync).WithTags("Audit").RequireAuthorization(Policies.For(Permissions.ViewAudit));
        // What someone printed is logged whatever their account may still change.
        api.MapPost("/audit/print", PrintedAsync).WithTags("Audit").RequireAuthorization().OwnInHandover();
    }

    /// <summary>
    /// The browser printed a page (R10-03): printing never reaches the server by itself, so the app reports it. The
    /// address only, never what was searched for on it.
    /// </summary>
    private static async Task<Results<NoContent, ValidationProblem>> PrintedAsync(PrintedRequest request, AuditLog audit)
    {
        if (request.Path is not { Length: > 0 and <= 200 } path || path[0] != '/' || path.AsSpan().ContainsAny("?#\r\n"))
        {
            return Problems.Validation("path", "Say which page was printed.");
        }

        var at = path.LastIndexOf('/');
        var page = path[..at].TrimStart('/');
        page = page.StartsWith("portal/", StringComparison.Ordinal) ? page["portal/".Length..] : page;
        var isRecord = Guid.TryParse(path[(at + 1)..], out var id) && Pages.ContainsKey(page);
        await audit.WriteAsync(AuditActions.Print, isRecord ? Pages[page] : null, isRecord ? id : null, new { page = path });
        return TypedResults.NoContent();
    }

    /// <summary>
    /// The accounts the log is narrowed by: employees first, then agents' accounts, stopped ones included, since their
    /// lines stay. Whoever isn't shown the CEO's activity isn't offered the CEO's account either.
    /// </summary>
    private static async Task<Ok<List<AuditAccount>>> AccountsAsync(HttpContext http, EverestDbContext db)
    {
        var seesCeo = http.User.FindFirst(EverestClaims.Position)?.Value == Positions.Ceo;
        return TypedResults.Ok(await db.Users.AsNoTracking()
            .Where(u => seesCeo || u.Position != Positions.Ceo)
            .OrderBy(u => u.AgentId != null).ThenBy(u => u.FullName).ThenBy(u => u.Id)
            .Select(u => new AuditAccount(u.Id, u.FullName, u.Position, u.AgentId != null, u.IsActive))
            .ToListAsync());
    }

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
            var names = SameRecord.FirstOrDefault(n => n.Contains(entityType)) ?? [entityType];
            query = query.Where(a => names.Contains(a.EntityType));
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
