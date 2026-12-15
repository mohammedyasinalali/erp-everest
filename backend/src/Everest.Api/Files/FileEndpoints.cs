using Everest.Api.Audit;
using Everest.Infrastructure.Audit;
using Everest.Api.Auth;
using Everest.Domain.Documents;
using Everest.Infrastructure.Files;
using Everest.Infrastructure.Identity;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Files;

internal static class FileEndpoints
{
    public static void MapFileEndpoints(this IEndpointRouteBuilder api)
    {
        api.MapGet("/files/{id:guid}", DownloadAsync).WithTags("Files").AuditView("File", AuditActions.Download);
    }

    /// <summary>
    /// Staff can open any file except employee contracts (Human Resources) and archived documents (admins);
    /// an agent only the receipts they sent and their own documents.
    /// </summary>
    private static async Task<Results<FileStreamHttpResult, NotFound>> DownloadAsync(
        Guid id, bool? download, HttpContext http, EverestDbContext db, IFileStorage storage)
    {
        var file = await db.StoredFiles.AsNoTracking().SingleOrDefaultAsync(f => f.Id == id);
        if (file is null)
        {
            return TypedResults.NotFound();
        }

        if (!http.User.IsStaff())
        {
            var agentId = http.User.AgentId();
            var allowed = agentId is not null && (
                // Receipts by who sent them, not the student's agent now: after a move each agent keeps their own.
                await db.PaymentReceipts.AnyAsync(r => r.FileId == id && r.AgentId == agentId)
                || await db.AgentDocuments.AnyAsync(d => d.FileId == id && d.AgentId == agentId)
                || await db.StudentFiles.AnyAsync(f => f.FileId == id && f.AgentId == agentId)
                || await db.ApplicationFiles.AnyAsync(f => f.FileId == id && (
                    f.AgentId == agentId
                    || (f.AgentId == null
                        && Applications.ApplicationViews.SharedWithAgent.Contains(f.Kind)
                        && db.Applications.Any(a => a.Id == f.ApplicationId && a.AgentId == agentId)))));

            // 404 rather than 403, so agents can't probe which file ids exist.
            if (!allowed)
            {
                return TypedResults.NotFound();
            }
        }
        else if (!await StaffMayOpenAsync(id, http, db))
        {
            return TypedResults.NotFound();
        }

        var stream = await storage.OpenReadAsync(file.StorageKey);
        if (stream is null)
        {
            return TypedResults.NotFound();
        }

        http.Response.Headers.XContentTypeOptions = "nosniff";
        return download == true
            ? TypedResults.File(stream, file.ContentType, file.FileName)
            : TypedResults.File(stream, file.ContentType, enableRangeProcessing: true);
    }

    private static async Task<bool> StaffMayOpenAsync(Guid fileId, HttpContext http, EverestDbContext db)
    {
        if (http.User.IsInRole(Roles.Admin))
        {
            return true;
        }

        // A third party's authorization behind a settlement: the treasury only.
        if (await db.Allocations.AsNoTracking().AnyAsync(a => a.AuthorizationFileId == fileId))
        {
            return http.User.Can(Permissions.ViewTreasury);
        }

        // Proof of a money movement: the treasury, or whoever holds one of its two locations.
        var movement = await db.CashMovements.AsNoTracking().Where(m => m.EvidenceFileId == fileId)
            .Select(m => new { m.FromId, m.ToId }).FirstOrDefaultAsync();
        if (movement is not null)
        {
            var me = http.User.UserId();
            return http.User.Can(Permissions.ViewTreasury)
                || await db.CashLocations.AnyAsync(l => (l.Id == movement.FromId || l.Id == movement.ToId) && l.HolderId == me);
        }

        var document = await db.DocumentVersions
            .Where(v => v.FileId == fileId)
            .Select(v => new { v.Document.Category, Archived = v.Document.ArchivedAt != null })
            .SingleOrDefaultAsync();
        return document is null
            || (!document.Archived
                && (document.Category != DocumentCategory.Employee || await HrHandler.IsHrAsync(db, http.User)));
    }
}
