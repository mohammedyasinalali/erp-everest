using Everest.Api.Agents;
using Everest.Api.Auth;
using Everest.Api.Common;
using Everest.Api.Files;
using Everest.Domain.Agents;
using Everest.Domain.Documents;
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

    private static ProblemHttpResult ArchivedConflict => Problems.Conflict("document_archived", "The document is archived.");

    private static ProblemHttpResult ChangedConflict =>
        Problems.Conflict("document_changed", "The document was just changed by someone else.");

    public static void MapDocumentWrites(this RouteGroupBuilder documents)
    {
        documents.MapPost("/", CreateAsync).DisableAntiforgery();
        documents.MapPost("/{id:guid}/versions", AddVersionAsync).DisableAntiforgery();
        documents.MapPut("/{id:guid}", EditAsync);
        documents.MapPost("/{id:guid}/archive", ArchiveAsync).RequireAuthorization(Policies.Admin);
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
        IFormFile? file,
        HttpContext http,
        EverestDbContext db,
        IFileStorage storage,
        CompanyClock clock)
    {
        if (category == DocumentCategory.Employee && !await HrHandler.IsHrAsync(db, http.User))
        {
            return TypedResults.NotFound();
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

        var stored = await FileUploads.SaveAsync(file, "documents", storage);
        if (stored.File is null)
        {
            return Problems.Validation("file", stored.Error!);
        }

        document.AddVersion(startsOn!.Value, endsOn, stored.File, http.User.UserId());
        db.Documents.Add(document);
        await SaveOrDeleteFileAsync(db, storage, stored.File.StorageKey);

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
        if (agent is null)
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
        var created = await DocumentEndpoints.FindAgentPaperAsync(row.Id, db, clock);
        await tx.CommitAsync();
        return TypedResults.Created($"/api/documents/agent/{row.Id}", created);
    }

    private static async Task<IResult> AddVersionAsync(
        Guid id,
        [FromForm] DateOnly? startsOn,
        [FromForm] DateOnly? endsOn,
        IFormFile? file,
        HttpContext http,
        EverestDbContext db,
        IFileStorage storage,
        CompanyClock clock)
    {
        var document = await LoadAsync(id, http, db);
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

        var stored = await FileUploads.SaveAsync(file, "documents", storage);
        if (stored.File is null)
        {
            return Problems.Validation("file", stored.Error!);
        }

        document.AddVersion(startsOn!.Value, endsOn, stored.File, http.User.UserId());
        try
        {
            await SaveOrDeleteFileAsync(db, storage, stored.File.StorageKey);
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
        var document = await LoadAsync(id, http, db);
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
        Guid id, ArchiveDocumentRequest request, HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        var document = await LoadAsync(id, http, db);
        if (document is null)
        {
            return TypedResults.NotFound();
        }

        if (document.IsArchived)
        {
            return ArchivedConflict;
        }

        if (TextProblem("reason", request.Reason, MaxReason) is { } problem)
        {
            return problem;
        }

        document.Archive(http.User.UserId(), request.Reason!, clock.Now);
        return await TrySaveAsync(db)
            ? TypedResults.NoContent()
            : ChangedConflict;
    }

    private static async Task<IResult> RestoreAsync(Guid id, HttpContext http, EverestDbContext db)
    {
        var document = await LoadAsync(id, http, db);
        if (document is null)
        {
            return TypedResults.NotFound();
        }

        document.Restore();
        return await TrySaveAsync(db)
            ? TypedResults.NoContent()
            : ChangedConflict;
    }

    /// <summary>The document with its versions, or null when this user may not know it exists.</summary>
    private static async Task<Document?> LoadAsync(Guid id, HttpContext http, EverestDbContext db)
    {
        var document = await db.Documents.Include(d => d.Versions).SingleOrDefaultAsync(d => d.Id == id);
        if (document is null
            || (document.IsArchived && !http.User.IsInRole(Roles.Admin))
            || (document.Category == DocumentCategory.Employee && !await HrHandler.IsHrAsync(db, http.User)))
        {
            return null;
        }

        return document;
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

    private static async Task SaveOrDeleteFileAsync(EverestDbContext db, IFileStorage storage, string storageKey)
    {
        try
        {
            await db.SaveChangesAsync();
        }
        catch
        {
            await storage.DeleteAsync(storageKey);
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
