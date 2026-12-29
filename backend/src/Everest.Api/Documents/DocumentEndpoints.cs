using Everest.Api.Audit;
using Everest.Api.Agents;
using Everest.Api.Auth;
using Everest.Api.Common;
using Everest.Domain.Agents;
using Everest.Domain.Documents;
using Everest.Infrastructure.Identity;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Documents;

/// <summary>All company documents: its own, and the agents' papers.</summary>
internal static class DocumentEndpoints
{
    private const int PageSize = 24;
    private const int MaxPage = 100_000;

    public static void MapDocumentEndpoints(this IEndpointRouteBuilder api)
    {
        var documents = api.MapGroup("/documents").WithTags("Documents").RequireAuthorization(Policies.Staff);
        documents.MapGet("/", ListAsync);
        documents.MapGet("/parties", PartiesAsync);
        documents.MapGet("/linked", LinkedAsync);
        documents.MapGet("/{id:guid}", GetAsync).AuditView("Document");
        documents.MapGet("/agent/{id:guid}", GetAgentPaperAsync).AuditView("AgentDocument");
        documents.MapDocumentWrites();
    }

    private static async Task<Ok<DocumentPage>> ListAsync(
        HttpContext http, EverestDbContext db, CompanyClock clock, DocumentCategory? category = null,
        DocumentState? state = null, string? search = null, bool archived = false, int page = 1)
    {
        var today = clock.Today;
        page = Math.Clamp(page, 1, MaxPage);
        var showArchived = archived && http.User.IsManagement();

        var rows = db.DocumentIndex
            .VisibleTo(db, await DocumentAccess.ForAsync(db, http.User, clock.Now))
            .Where(r => showArchived ? r.ArchivedAt != null : r.ArchivedAt == null)
            .Matching(search)
            .InState(state, today)
            .InMarketOf(db, MarketScope.For(http.User));
        if (category is { } wanted)
        {
            rows = rows.Where(r => r.Category == wanted);
        }

        // Asking for archived documents without being an admin finds nothing, rather than the normal list.
        if (archived && !showArchived)
        {
            return TypedResults.Ok(new DocumentPage([], 0, page, PageSize));
        }

        var total = await rows.CountAsync();
        var items = await rows.MostUrgentFirst(today).Skip((page - 1) * PageSize).Take(PageSize).ToListAsync();
        return TypedResults.Ok(new DocumentPage(items.Select(r => r.ToItem(today)).ToList(), total, page, PageSize));
    }

    private static async Task<Results<Ok<List<PartyOption>>, NotFound>> PartiesAsync(
        DocumentCategory category, HttpContext http, EverestDbContext db)
    {
        switch (category)
        {
            case DocumentCategory.Agent:
                return TypedResults.Ok(await MarketScope.For(http.User).Agents(db.Agents).OrderBy(a => a.FullName)
                    .Select(a => new PartyOption(a.Id, a.FullName)).ToListAsync());
            case DocumentCategory.University:
                return TypedResults.Ok(await db.Universities.OrderBy(u => u.Name)
                    .Select(u => new PartyOption(u.Id, u.Name)).ToListAsync());
            case DocumentCategory.Employee:
                return await HrHandler.IsHrAsync(db, http.User)
                    ? TypedResults.Ok(await db.Employees.OrderBy(e => e.FullName)
                        .Select(e => new PartyOption(e.Id, e.FullName)).ToListAsync())
                    : TypedResults.NotFound();
            default:
                return TypedResults.Ok(new List<PartyOption>());
        }
    }

    private static async Task<Results<Ok<DocumentDetails>, NotFound>> GetAsync(
        Guid id, HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        var details = await FindAsync(id, http, db, clock);
        return details is null ? TypedResults.NotFound() : TypedResults.Ok(details);
    }

    /// <summary>The documents linked to one student, as that user may see them (R10-01).</summary>
    private static async Task<Results<Ok<List<DocumentItem>>, NotFound>> LinkedAsync(
        Guid studentId, HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        if (!await MarketScope.OfStudent(db, MarketScope.For(http.User), studentId))
        {
            return TypedResults.NotFound();
        }

        var today = clock.Today;
        var rows = await db.DocumentIndex
            .VisibleTo(db, await DocumentAccess.ForAsync(db, http.User, clock.Now))
            .Where(r => r.Source == DocumentIndexRow.DocumentSource && r.ArchivedAt == null
                && db.DocumentLinks.Any(l => l.DocumentId == r.Id && l.Kind == DocumentLinkKind.Student && l.TargetId == studentId))
            .OrderByDescending(r => r.UploadedAt)
            .ToListAsync();
        return TypedResults.Ok(rows.Select(r => r.ToItem(today)).ToList());
    }

    public static async Task<DocumentDetails?> FindAsync(Guid id, HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        var access = await DocumentAccess.ForAsync(db, http.User, clock.Now);
        var row = await db.DocumentIndex
            .VisibleTo(db, access)
            .SingleOrDefaultAsync(r => r.Source == DocumentIndexRow.DocumentSource && r.Id == id);
        if (row is null || (row.ArchivedAt is not null && !http.User.IsManagement()))
        {
            return null;
        }

        var document = await db.Documents.AsNoTracking()
            .Include(d => d.Versions).ThenInclude(v => v.File)
            .Include(d => d.Links)
            .AsSplitQuery()
            .SingleAsync(d => d.Id == id);
        var current = document.Current;
        var studentIds = document.Links.Where(l => l.Kind == DocumentLinkKind.Student).Select(l => l.TargetId).ToList();
        // A company document can be about many students: each reader sees the ones they work with.
        var students = (await MarketScope.For(http.User).Students(db.Students.AsNoTracking()).Where(s => studentIds.Contains(s.Id))
            .Select(s => new { s.Id, s.Code, s.FullName }).ToListAsync()).ToDictionary(s => s.Id);
        // Whoever reads a secret document through a grant only reads it, and so does an account kept for a handover.
        var owns = (!document.IsSecret || access.IsCeo) && !http.User.InHandover();
        return new DocumentDetails(
            row.ToItem(clock.Today),
            document.EmployeeId ?? document.UniversityId,
            null,
            current.File is null ? null : AgentViews.ToDto(current.File),
            await NameAsync(db, current.UploadedById),
            current.CreatedAt,
            document.Versions.Where(v => v != current).OrderByDescending(v => v.Number)
                .Select(v => new DocumentVersionRow(
                    v.File is null ? null : AgentViews.ToDto(v.File), v.ExternalUrl, v.StartsOn, v.EndsOn, v.CreatedAt)).ToList(),
            document.IsArchived,
            document.ArchiveReason)
        {
            Code = document.Code,
            Url = current.ExternalUrl,
            Links = document.Links.Where(l => students.ContainsKey(l.TargetId))
                .Select(l => new DocumentLinkRow(l.Id, l.Kind, l.TargetId, students[l.TargetId].Code, students[l.TargetId].FullName))
                .OrderBy(l => l.Code).ToList(),
            Secret = document.IsSecret,
            CanEdit = owns,
            CanArchive = access.MayArchive(document),
            CanManageSecret = access.IsCeo,
        };
    }

    private static async Task<Results<Ok<DocumentDetails>, NotFound>> GetAgentPaperAsync(
        Guid id, HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        // Another market's agent, or the founder's, has no papers as far as the user can tell (R03-02).
        var agents = MarketScope.For(http.User).Agents(db.Agents).Select(a => a.Id);
        if (!await db.AgentDocuments.AnyAsync(d => d.Id == id && agents.Contains(d.AgentId)))
        {
            return TypedResults.NotFound();
        }

        var details = await FindAgentPaperAsync(id, http.User, db, clock);
        return details is null ? TypedResults.NotFound() : TypedResults.Ok(details);
    }

    public static async Task<DocumentDetails?> FindAgentPaperAsync(
        Guid id, System.Security.Claims.ClaimsPrincipal user, EverestDbContext db, CompanyClock clock)
    {
        var asked = await db.AgentDocuments.AsNoTracking().SingleOrDefaultAsync(d => d.Id == id);
        if (asked is null)
        {
            return null;
        }

        // Same order as the index: the newest paper of a type is the current one. An old paper's link
        // shows the current paper with the old one listed under it.
        var standsAlone = asked.Type is AgentDocumentType.PayoutReceipt or AgentDocumentType.Other;
        var papers = await db.AgentDocuments.AsNoTracking().Include(d => d.File)
            .Where(d => standsAlone ? d.Id == id : d.AgentId == asked.AgentId && d.Type == asked.Type)
            .OrderByDescending(d => d.CreatedAt).ThenByDescending(d => d.Id)
            .ToListAsync();
        var paper = papers[0];
        var old = papers.Skip(1);
        var row = await db.DocumentIndex.SingleAsync(r => r.Source == DocumentIndexRow.AgentSource && r.Id == paper.Id);
        return new DocumentDetails(
            row.ToItem(clock.Today),
            paper.AgentId,
            paper.Type,
            AgentViews.ToDto(paper.File),
            await NameAsync(db, paper.UploadedById),
            paper.CreatedAt,
            old.Select(d => new DocumentVersionRow(AgentViews.ToDto(d.File), null, null, null, d.CreatedAt)).ToList(),
            false,
            null)
        {
            // Renewing a paper files a new one on the agent: for those who manage agents (R03-01).
            CanEdit = user.Can(Permissions.ManageAgents) && !user.InHandover(),
        };
    }

    private static async Task<string?> NameAsync(EverestDbContext db, Guid? userId) =>
        userId is null ? null : await db.Users.Where(u => u.Id == userId).Select(u => u.FullName).SingleOrDefaultAsync();
}
