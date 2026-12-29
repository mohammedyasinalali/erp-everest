using Everest.Api.Agents;
using Everest.Api.Auth;
using Everest.Api.Common;
using Everest.Api.Files;
using Everest.Api.Notifications;
using Everest.Api.Students;
using Everest.Api.Tasks;
using Everest.Domain.Agents;
using Everest.Domain.Common;
using Everest.Domain.Documents;
using Everest.Domain.Notifications;
using Everest.Infrastructure.Files;
using Everest.Infrastructure.Identity;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Everest.Api.Documents;

/// <summary>Uploading, renewing, correcting and archiving documents.</summary>
internal static class DocumentWrites
{
    private const int MaxText = 200;
    private const int MaxReason = 500;
    private const int MaxLinks = 500;

    private static ProblemHttpResult ArchivedConflict => Problems.Conflict("document_archived", "The document is archived.");

    private static ProblemHttpResult ChangedConflict =>
        Problems.Conflict("document_changed", "The document was just changed by someone else.");

    public static void MapDocumentWrites(this RouteGroupBuilder documents)
    {
        documents.MapPost("/", CreateAsync).DisableAntiforgery();
        documents.MapPost("/{id:guid}/versions", AddVersionAsync).DisableAntiforgery();
        documents.MapPut("/{id:guid}", EditAsync);
        documents.MapPost("/{id:guid}/archive", ArchiveAsync);
        documents.MapPost("/{id:guid}/links", LinkStudentsAsync);
        documents.MapDelete("/{id:guid}/links/{linkId:guid}", UnlinkAsync);
        documents.MapPost("/{id:guid}/secret", SetSecretAsync);
        documents.MapGet("/{id:guid}/grants", GrantsAsync);
        documents.MapPost("/{id:guid}/grants", GrantAsync);
        documents.MapPost("/grants/{grantId:guid}/revoke", RevokeGrantAsync);
        documents.MapPost("/{id:guid}/restore", RestoreAsync).RequireAuthorization(Policies.Admin);
    }

    private static async Task<IResult> CreateAsync(
        [FromForm] DocumentCategory category,
        [FromForm] string? title,
        [FromForm] Guid? partyId,
        [FromForm] string? partyName,
        [FromForm] AgentDocumentType? agentDocumentType,
        [FromForm] DateOnly? startsOn,
        [FromForm] DateOnly? endsOn,
        [FromForm] string? url,
        [FromForm] bool? secret,
        IFormFile? file,
        HttpContext http,
        EverestDbContext db,
        IFileStorage storage,
        CompanyClock clock)
    {
        var access = await DocumentAccess.ForAsync(db, http.User, clock.Now);
        if (category == DocumentCategory.Employee && !access.IsHr)
        {
            return TypedResults.NotFound();
        }

        if (secret == true && (!access.IsCeo || category == DocumentCategory.Agent))
        {
            return Problems.Forbidden("ceo_only", "Only the CEO keeps documents in the secret archive.");
        }

        // An agent's papers are part of their record, and a contract sets their dates: for those who change the agent
        // (R03-01), as on the agent's own page.
        if (category == DocumentCategory.Agent && !http.User.Can(Permissions.ManageAgents))
        {
            return Problems.Forbidden("agents_manage_only", "An agent's papers are filed by those who manage agents.");
        }

        if (TextProblem("title", title) is { } titleProblem)
        {
            return titleProblem;
        }

        if (category == DocumentCategory.Agent)
        {
            return await CreateAgentPaperAsync(title!, partyId, agentDocumentType, startsOn, endsOn, file, http, db, storage, clock);
        }

        if (DatesProblem(startsOn, endsOn) is { } datesProblem)
        {
            return datesProblem;
        }

        Document? document;
        switch (category)
        {
            case DocumentCategory.Employee:
                var employee = await db.Employees.SingleOrDefaultAsync(e => e.Id == partyId);
                document = employee is null ? null : Document.ForEmployee(title!, employee);
                break;
            case DocumentCategory.University:
                var university = await db.Universities.SingleOrDefaultAsync(u => u.Id == partyId);
                document = university is null ? null : Document.ForUniversity(title!, university);
                break;
            case DocumentCategory.CompanyInfo:
                document = Document.ForCompany(title!);
                break;
            case DocumentCategory.Receipt:
                document = Document.Receipt(title!);
                break;
            default:
                if (TextProblem("partyName", partyName) is { } partyProblem)
                {
                    return partyProblem;
                }

                document = Document.ForParty(category, title!, partyName!);
                break;
        }

        if (document is null)
        {
            return Problems.Validation("partyId", "Choose who the document is with.");
        }

        document.OwnedBy(access.OwnDepartment);
        document.SetSecret(secret == true);
        var (storageKey, problem) = await AttachVersionAsync(document, startsOn!.Value, endsOn, file, url, http, storage);
        if (problem is not null)
        {
            return problem;
        }

        db.Documents.Add(document);
        await SaveOrDeleteFileAsync(db, storage, storageKey);

        return TypedResults.Created(
            $"/api/documents/{document.Id}", await DocumentEndpoints.FindAsync(document.Id, http, db, clock));
    }

    private static async Task<IResult> CreateAgentPaperAsync(
        string title, Guid? agentId, AgentDocumentType? type, DateOnly? startsOn, DateOnly? endsOn, IFormFile? file,
        HttpContext http, EverestDbContext db, IFileStorage storage, CompanyClock clock)
    {
        if (type is not { } paperType)
        {
            return Problems.Validation("agentDocumentType", "Choose the type of paper.");
        }

        // The agent's row stays locked until the paper is saved: two contracts sent at once take turns, so the
        // agent's dates always belong to the newest contract rather than one request's dates and the other's file.
        await using var tx = await db.Database.BeginTransactionAsync();
        var agent = await db.Agents
            .FromSqlInterpolated($"SELECT * FROM agents WHERE id = {agentId} FOR UPDATE")
            .SingleOrDefaultAsync();
        // Another market's agent is one they can't pick, as in the list they choose from (R03-02).
        if (agent is null || !MarketScope.For(http.User).SeesFully(agent.MarketId, agent.OwnerId))
        {
            return Problems.Validation("partyId", "Choose an agent.");
        }

        if (paperType == AgentDocumentType.AgencyContract)
        {
            if (DatesProblem(startsOn, endsOn) is { } datesProblem)
            {
                return datesProblem;
            }

            // Saved together with the paper below: the agent's record is the only place these dates live.
            agent.SetContract(startsOn, endsOn);
        }

        var (row, error) = await AgentViews.UploadDocumentAsync(
            db, storage, agent, paperType, title, file, http.User.UserId());
        if (row is null)
        {
            return Problems.Validation("file", error!);
        }

        // Read back before letting go of the lock: a contract sent right after would otherwise become the
        // newest between the reads, and this one would no longer be in the index.
        var created = await DocumentEndpoints.FindAgentPaperAsync(row.Id, http.User, db, clock);
        await tx.CommitAsync();
        return TypedResults.Created($"/api/documents/agent/{row.Id}", created);
    }

    private static async Task<IResult> AddVersionAsync(
        Guid id,
        [FromForm] DateOnly? startsOn,
        [FromForm] DateOnly? endsOn,
        [FromForm] string? url,
        IFormFile? file,
        HttpContext http,
        EverestDbContext db,
        IFileStorage storage,
        CompanyClock clock)
    {
        var document = await LoadAsync(id, http, db, clock);
        if (document is null)
        {
            return TypedResults.NotFound();
        }

        if (document.IsArchived)
        {
            return ArchivedConflict;
        }

        if (DatesProblem(startsOn, endsOn) is { } datesProblem)
        {
            return datesProblem;
        }

        var (storageKey, problem) = await AttachVersionAsync(document, startsOn!.Value, endsOn, file, url, http, storage);
        if (problem is not null)
        {
            return problem;
        }

        try
        {
            await SaveOrDeleteFileAsync(db, storage, storageKey);
        }
        catch (DbUpdateException ex) when (
            ex is DbUpdateConcurrencyException
            || ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return await db.Documents.AsNoTracking().AnyAsync(d => d.Id == id && d.ArchivedAt != null)
                ? ArchivedConflict
                : Problems.Conflict("version_exists", "Someone else just changed this document.");
        }

        return TypedResults.Created($"/api/documents/{id}", await DocumentEndpoints.FindAsync(id, http, db, clock));
    }

    private static async Task<IResult> EditAsync(
        Guid id, EditDocumentRequest request, HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        var document = await LoadAsync(id, http, db, clock);
        if (document is null)
        {
            return TypedResults.NotFound();
        }

        if (document.IsArchived)
        {
            return ArchivedConflict;
        }

        if ((TextProblem("title", request.Title) ?? DatesProblem(request.StartsOn, request.EndsOn)) is { } problem)
        {
            return problem;
        }

        if (request.FileId != document.Current.FileId)
        {
            return ChangedConflict;
        }

        document.Edit(request.Title!, request.StartsOn!.Value, request.EndsOn);
        if (!await TrySaveAsync(db))
        {
            return ChangedConflict;
        }

        return TypedResults.Ok(await DocumentEndpoints.FindAsync(id, http, db, clock));
    }

    private static async Task<IResult> ArchiveAsync(
        Guid id, ArchiveDocumentRequest request, HttpContext http, EverestDbContext db, CompanyClock clock, Notifier notifier)
    {
        var document = await LoadAsync(id, http, db, clock);
        if (document is null)
        {
            return TypedResults.NotFound();
        }

        if (document.IsArchived)
        {
            return ArchivedConflict;
        }

        // Inside the department only (R10-02): its manager, or the management.
        var access = await DocumentAccess.ForAsync(db, http.User, clock.Now);
        if (!access.MayArchive(document))
        {
            return Problems.Forbidden("not_your_department", "A document is archived by its department's manager or the management.");
        }

        if (TextProblem("reason", request.Reason, MaxReason) is { } problem)
        {
            return problem;
        }

        document.Archive(http.User.UserId(), request.Reason!, clock.Now);
        if (!await TrySaveAsync(db))
        {
            return ChangedConflict;
        }

        // The deputy hears of every removal, with its reason; a secret document's goes to nobody else.
        if (!document.IsSecret)
        {
            var by = await db.Users.Where(u => u.Id == access.UserId).Select(u => u.FullName).SingleAsync();
            await notifier.ToPositionsAsync([Positions.Deputy], NotificationType.DocumentArchived,
                new Dictionary<string, string> { ["title"] = document.Title, ["by"] = by, ["reason"] = document.ArchiveReason! },
                $"/documents/{id}", access.UserId);
        }

        return TypedResults.NoContent();
    }

    private static async Task<IResult> RestoreAsync(Guid id, HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        var document = await LoadAsync(id, http, db, clock);
        if (document is null)
        {
            return TypedResults.NotFound();
        }

        document.Restore();
        return await TrySaveAsync(db)
            ? TypedResults.NoContent()
            : ChangedConflict;
    }

    /// <summary>One uploaded file, or one cloud link: the storage key to delete if saving fails, or what was wrong.</summary>
    private static async Task<(string? StorageKey, IResult? Problem)> AttachVersionAsync(
        Document document, DateOnly startsOn, DateOnly? endsOn, IFormFile? file, string? url, HttpContext http, IFileStorage storage)
    {
        if (!string.IsNullOrWhiteSpace(url))
        {
            if (file is not null)
            {
                return (null, Problems.Validation("url", "Send a file or a link, not both."));
            }

            try
            {
                document.AddLinkedVersion(startsOn, endsOn, url, http.User.UserId());
                return (null, null);
            }
            catch (DomainException ex)
            {
                return (null, Problems.Validation("url", ex));
            }
        }

        var stored = await FileUploads.SaveAsync(file, "documents", storage);
        if (stored.File is null)
        {
            return (null, Problems.Validation("file", stored.Error!));
        }

        document.AddVersion(startsOn, endsOn, stored.File, http.User.UserId());
        return (stored.File.StorageKey, null);
    }

    /// <summary>Links the document to students by their codes: one receipt, many students (R10-01).</summary>
    private static async Task<IResult> LinkStudentsAsync(
        Guid id, LinkStudentsRequest request, HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        var document = await LoadAsync(id, http, db, clock, withLinks: true);
        if (document is null)
        {
            return TypedResults.NotFound();
        }

        if (document.IsArchived)
        {
            return ArchivedConflict;
        }

        var codes = (request.Codes ?? []).Select(c => c?.Trim().ToUpperInvariant() ?? "").Where(c => c.Length > 0).Distinct().ToList();
        if (codes.Count is 0 or > MaxLinks)
        {
            return Problems.Validation("codes", $"Give between 1 and {MaxLinks} student codes.");
        }

        var found = await Agents.MarketScope.For(http.User).Students(db.Students).Where(s => codes.Contains(s.Code.ToUpper())).Select(s => new { s.Id, s.Code }).ToListAsync();
        var unknown = codes.Except(found.Select(f => f.Code.ToUpperInvariant())).ToList();
        if (unknown.Count > 0)
        {
            // Nothing is linked: a receipt that silently misses a student is worse than one sent back.
            return Problems.Conflict("unknown_codes", "Some codes match no student.",
                new Dictionary<string, object?> { ["codes"] = unknown });
        }

        foreach (var student in found)
        {
            document.LinkTo(DocumentLinkKind.Student, student.Id, http.User.UserId());
        }

        return await TrySaveAsync(db)
            ? TypedResults.Ok(await DocumentEndpoints.FindAsync(id, http, db, clock))
            : ChangedConflict;
    }

    private static async Task<IResult> UnlinkAsync(Guid id, Guid linkId, HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        var document = await LoadAsync(id, http, db, clock, withLinks: true);
        if (document is null)
        {
            return TypedResults.NotFound();
        }

        if (document.IsArchived)
        {
            return ArchivedConflict;
        }

        if (!document.Unlink(linkId))
        {
            return TypedResults.NotFound();
        }

        return await TrySaveAsync(db)
            ? TypedResults.Ok(await DocumentEndpoints.FindAsync(id, http, db, clock))
            : ChangedConflict;
    }

    /// <summary>Into or out of the secret archive: the CEO alone (R10-02).</summary>
    private static async Task<IResult> SetSecretAsync(
        Guid id, SecretRequest request, HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        if (http.User.Position() != Positions.Ceo)
        {
            return Problems.Forbidden("ceo_only", "Only the CEO keeps documents in the secret archive.");
        }

        var document = await LoadAsync(id, http, db, clock);
        if (document is null)
        {
            return TypedResults.NotFound();
        }

        document.SetSecret(request.Secret);
        if (!request.Secret)
        {
            // Out in the open, nobody needs a grant: end them so they don't come back if it turns secret again.
            var open = await db.DocumentGrants.Where(g => g.DocumentId == id && g.RevokedAt == null && g.EndsAt > clock.Now).ToListAsync();
            open.ForEach(g => g.Revoke(http.User.UserId(), clock.Now));
        }

        return await TrySaveAsync(db)
            ? TypedResults.Ok(await DocumentEndpoints.FindAsync(id, http, db, clock))
            : ChangedConflict;
    }

    private static async Task<IResult> GrantsAsync(Guid id, HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        if (http.User.Position() != Positions.Ceo)
        {
            return Problems.Forbidden("ceo_only", "Only the CEO opens a secret document for someone.");
        }

        var now = clock.Now;
        var grants = await db.DocumentGrants.AsNoTracking().Where(g => g.DocumentId == id)
            .OrderByDescending(g => g.CreatedAt).ToListAsync();
        var userIds = grants.Select(g => g.UserId).Distinct().ToList();
        var names = (await db.Users.Where(u => userIds.Contains(u.Id)).Select(u => new { u.Id, u.FullName }).ToListAsync())
            .ToDictionary(u => u.Id, u => u.FullName);
        return TypedResults.Ok(grants.Select(g => new DocumentGrantRow(
            g.Id, new NamedRef(g.UserId, names[g.UserId]), g.CreatedAt, g.EndsAt, g.Reason, g.InForce(now), g.RevokedAt)).ToList());
    }

    /// <summary>Opens this one secret document for one person until a time (R10-02).</summary>
    private static async Task<IResult> GrantAsync(
        Guid id, GrantRequest request, HttpContext http, EverestDbContext db, CompanyClock clock, Notifier notifier)
    {
        if (http.User.Position() != Positions.Ceo)
        {
            return Problems.Forbidden("ceo_only", "Only the CEO opens a secret document for someone.");
        }

        var document = await db.Documents.SingleOrDefaultAsync(d => d.Id == id);
        if (document is null)
        {
            return TypedResults.NotFound();
        }

        if (!document.IsSecret)
        {
            return Problems.Conflict("not_secret", "Only a secret document needs a grant.");
        }

        if (request.UserId is not { } userId || !await TaskEndpoints.CompanyUsers(db).AnyAsync(u => u.Id == userId))
        {
            return Problems.Validation("userId", "Choose an active company account.");
        }

        if (request.Reason?.Trim().Length > DocumentGrant.MaxReasonLength)
        {
            return Problems.Validation("reason", $"At most {DocumentGrant.MaxReasonLength} characters.");
        }

        var now = clock.Now;
        DocumentGrant grant;
        try
        {
            grant = new DocumentGrant(document, userId, http.User.UserId(), now, request.EndsAt ?? default, request.Reason);
        }
        catch (DomainException ex)
        {
            return Problems.Validation("endsAt", ex);
        }

        // One grant per person and document: a new one replaces what was still running.
        var running = await db.DocumentGrants
            .Where(g => g.DocumentId == id && g.UserId == userId && g.RevokedAt == null && g.EndsAt > now).ToListAsync();
        running.ForEach(g => g.Revoke(http.User.UserId(), now));
        db.DocumentGrants.Add(grant);
        await db.SaveChangesAsync();

        await notifier.ToUsersAsync([userId], NotificationType.DocumentShared,
            new Dictionary<string, string> { ["title"] = document.Title, ["until"] = clock.DayOf(grant.EndsAt).ToString("yyyy-MM-dd") },
            $"/documents/{id}");
        return await GrantsAsync(id, http, db, clock);
    }

    private static async Task<IResult> RevokeGrantAsync(Guid grantId, HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        if (http.User.Position() != Positions.Ceo)
        {
            return Problems.Forbidden("ceo_only", "Only the CEO opens a secret document for someone.");
        }

        var grant = await db.DocumentGrants.SingleOrDefaultAsync(g => g.Id == grantId);
        if (grant is null)
        {
            return TypedResults.NotFound();
        }

        try
        {
            grant.Revoke(http.User.UserId(), clock.Now);
        }
        catch (DomainException ex)
        {
            return Problems.Conflict("grant_over", ex.Message);
        }

        await db.SaveChangesAsync();
        return await GrantsAsync(grant.DocumentId, http, db, clock);
    }

    /// <summary>
    /// The document with its versions, to change it; or null when this user may not know it exists. A secret document is
    /// changed by the CEO alone: a grant only reads.
    /// </summary>
    private static async Task<Document?> LoadAsync(
        Guid id, HttpContext http, EverestDbContext db, CompanyClock _, bool withLinks = false)
    {
        var query = db.Documents.Include(d => d.Versions).AsQueryable();
        if (withLinks)
        {
            query = query.Include(d => d.Links).AsSplitQuery();
        }

        var document = await query.SingleOrDefaultAsync(d => d.Id == id);
        if (document is null
            || (document.IsArchived && !http.User.IsManagement())
            || (document.Category == DocumentCategory.Employee && !await HrHandler.IsHrAsync(db, http.User)))
        {
            return null;
        }

        return document.IsSecret && (http.User.Position() != Positions.Ceo || http.User.InHandover()) ? null : document;
    }

    private static ValidationProblem? TextProblem(string field, string? value, int max = MaxText)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return Problems.Validation(field, "This field is required.");
        }

        return value.Trim().Length > max ? Problems.Validation(field, $"At most {max} characters.") : null;
    }

    private static ValidationProblem? DatesProblem(DateOnly? startsOn, DateOnly? endsOn)
    {
        if (startsOn is null)
        {
            return Problems.Validation("startsOn", "The start date is required.");
        }

        return endsOn < startsOn
            ? Problems.Validation("endsOn", "The end date must be on or after the start date.")
            : null;
    }

    /// <param name="storageKey">Null when the version is a cloud link: nothing was stored.</param>
    private static async Task SaveOrDeleteFileAsync(EverestDbContext db, IFileStorage storage, string? storageKey)
    {
        try
        {
            await db.SaveChangesAsync();
        }
        catch
        {
            if (storageKey is not null)
            {
                await storage.DeleteAsync(storageKey);
            }

            throw;
        }
    }

    private static async Task<bool> TrySaveAsync(EverestDbContext db)
    {
        try
        {
            await db.SaveChangesAsync();
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            return false;
        }
    }
}
