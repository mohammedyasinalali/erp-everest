using System.Security.Claims;
using Everest.Api.Agents;
using Everest.Api.Auth;
using Everest.Domain.Documents;
using Everest.Domain.Employees;
using Everest.Infrastructure.Identity;
using Everest.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Documents;

/// <summary>
/// What one user may do with documents, read once per request. An account kept for a handover reads what an employee of
/// its department reads and changes nothing (R09-04): it is not the management, not HR, not the CEO for the secret
/// archive, and no department's manager.
/// </summary>
/// <param name="ManagedDepartment">The department this user manages, whose documents they may archive (R10-02).</param>
internal sealed record DocumentAccess(
    Guid UserId, bool IsAdmin, bool IsHr, bool IsCeo, Department? OwnDepartment, Department? ManagedDepartment, DateTimeOffset Now)
{
    public static async Task<DocumentAccess> ForAsync(EverestDbContext db, ClaimsPrincipal user, DateTimeOffset now)
    {
        var position = Positions.Find(user.Position());
        return new DocumentAccess(
            user.UserId(),
            user.IsManagement(),
            await HrHandler.IsHrAsync(db, user),
            user.Position() == Positions.Ceo && !user.InHandover(),
            position?.Department,
            position is { IsManager: true } && !user.InHandover() ? position.Department : null,
            now);
    }

    /// <summary>A secret document opened for this user by name, for now.</summary>
    public Task<bool> IsGrantedAsync(EverestDbContext db, Guid documentId) =>
        db.DocumentGrants.AnyAsync(g => g.DocumentId == documentId && g.UserId == UserId && g.RevokedAt == null && g.EndsAt > Now);

    public bool MayArchive(Document document) =>
        document.IsSecret ? IsCeo : IsAdmin || (ManagedDepartment is { } mine && document.Department == mine);
}

internal static class DocumentQueries
{
    private const int MaxSearchWords = 8;

    /// <summary>
    /// Employee contracts are for Human Resources only. The secret archive is for the CEO alone, plus each document the
    /// CEO opened for this user by name, while that lasts (R10-02).
    /// </summary>
    public static IQueryable<DocumentIndexRow> VisibleTo(this IQueryable<DocumentIndexRow> rows, EverestDbContext db, DocumentAccess access)
    {
        if (!access.IsHr)
        {
            rows = rows.Where(r => r.Category != DocumentCategory.Employee);
        }

        if (access.IsCeo)
        {
            return rows;
        }

        var me = access.UserId;
        var now = access.Now;
        return rows.Where(r => r.Source != DocumentIndexRow.DocumentSource
            || !db.Documents.Any(d => d.Id == r.Id && d.IsSecret)
            || db.DocumentGrants.Any(g => g.DocumentId == r.Id && g.UserId == me && g.RevokedAt == null && g.EndsAt > now));
    }

    /// <summary>
    /// An employee sees the papers of the agents they see in full only, never the founder's or another market's (R03-02).
    /// The company's own documents aren't tied to a market.
    /// </summary>
    public static IQueryable<DocumentIndexRow> InMarketOf(this IQueryable<DocumentIndexRow> rows, EverestDbContext db, MarketScope scope)
    {
        if (!scope.IsLimited)
        {
            return rows;
        }

        var agents = scope.Agents(db.Agents).Select(a => a.Id);
        return rows.Where(r => r.Source != DocumentIndexRow.AgentSource
                               || db.AgentDocuments.Any(d => d.Id == r.Id && agents.Contains(d.AgentId)));
    }

    /// <summary>Every word must appear, in any order. Spelling variants match (see <see cref="EverestDbContext.Normalize"/>).</summary>
    public static IQueryable<DocumentIndexRow> Matching(this IQueryable<DocumentIndexRow> rows, string? search)
    {
        var words = (search ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Take(MaxSearchWords);
        foreach (var word in words)
        {
            rows = rows.Where(r => r.SearchText.Contains(EverestDbContext.Normalize(word)));
        }

        return rows;
    }

    public static IQueryable<DocumentIndexRow> InState(this IQueryable<DocumentIndexRow> rows, DocumentState? state, DateOnly today)
    {
        var limit = today.AddDays(DocumentStates.WarningDays);
        return state switch
        {
            DocumentState.Open => rows.Where(r => r.EndsOn == null),
            DocumentState.Ended => rows.Where(r => r.EndsOn < today),
            DocumentState.EndingSoon => rows.Where(r => r.EndsOn >= today && r.EndsOn <= limit),
            DocumentState.Active => rows.Where(r => r.EndsOn > limit),
            _ => rows,
        };
    }

    /// <summary>Ending soon, ended, active, then open; the nearest end date first.</summary>
    public static IQueryable<DocumentIndexRow> MostUrgentFirst(this IQueryable<DocumentIndexRow> rows, DateOnly today)
    {
        var limit = today.AddDays(DocumentStates.WarningDays);
        return rows
            .OrderBy(r => r.EndsOn == null ? 3 : r.EndsOn < today ? 1 : r.EndsOn <= limit ? 0 : 2)
            .ThenBy(r => r.EndsOn)
            .ThenBy(r => r.Title)
            .ThenBy(r => r.Id);
    }

    public static DocumentItem ToItem(this DocumentIndexRow row, DateOnly today) => new(
        row.Source, row.Id, row.Category, row.Title, row.Party, row.StartsOn, row.EndsOn,
        DocumentStates.Of(row.EndsOn, today), row.EndsOn?.DayNumber - today.DayNumber);
}
