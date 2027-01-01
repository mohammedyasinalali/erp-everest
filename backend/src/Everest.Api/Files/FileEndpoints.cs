using Everest.Api.Audit;
using Everest.Infrastructure.Audit;
using Everest.Api.Auth;
using Everest.Api.Common;
using Everest.Api.Documents;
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
    /// an agent only the receipts they sent and their own documents. The log line names the file and whose it is.
    /// </summary>
    private static async Task<Results<FileStreamHttpResult, NotFound>> DownloadAsync(
        Guid id, bool? download, HttpContext http, EverestDbContext db, IFileStorage storage, CompanyClock clock, AuditLog audit)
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
        else if (!await StaffMayOpenAsync(id, http, db, clock))
        {
            return TypedResults.NotFound();
        }

        var stream = await storage.OpenReadAsync(file.StorageKey);
        if (stream is null)
        {
            return TypedResults.NotFound();
        }

        audit.Taken = await FileOwners.OfAsync(db, file);
        http.Response.Headers.XContentTypeOptions = "nosniff";
        return download == true
            ? TypedResults.File(stream, file.ContentType, await DocumentFileNameAsync(id, file.FileName, db) ?? file.FileName)
            : TypedResults.File(stream, file.ContentType, enableRangeProcessing: true);
    }

    private static async Task<bool> StaffMayOpenAsync(Guid fileId, HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        var document = await db.DocumentVersions
            .Where(v => v.FileId == fileId)
            .Select(v => new { v.DocumentId, v.Document.Category, Archived = v.Document.ArchivedAt != null, v.Document.IsSecret })
            .SingleOrDefaultAsync();

        // The secret archive comes before everything, the deputy included: the CEO, or a grant naming this document
        // that is still running (R10-02). An old link stops working the moment the grant ends.
        if (document is { IsSecret: true })
        {
            var access = await DocumentAccess.ForAsync(db, http.User, clock.Now);
            return access.IsCeo || (!document.Archived && await access.IsGrantedAsync(db, document.DocumentId));
        }

        if (http.User.IsManagement())
        {
            return true;
        }

        // An employee opens the files of the students, applications, agents and receipts they see only.
        if (!await Agents.MarketScope.For(http.User).MayOpenFileAsync(db, fileId))
        {
            return false;
        }

        // What proves a commission's conditions, and a claim's papers: whoever works on commissions. A paper that is also
        // on the application goes with it, as above.
        if (await db.CommissionClaimFiles.AnyAsync(f => f.FileId == fileId)
            || (await db.CommissionEvidence.AnyAsync(e => e.FileId == fileId) && !await db.ApplicationFiles.AnyAsync(f => f.FileId == fileId)))
        {
            return http.User.Can(Permissions.ManageCommissions);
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

        return document is null
            || (!document.Archived
                && (document.Category != DocumentCategory.Employee || await HrHandler.IsHrAsync(db, http.User)));
    }

    /// <summary>
    /// A document's file is handed out under one name whoever uploaded it and whatever it was called (R10-01):
    /// its code, version, type and date, e.g. DOC-000123_v2_Receipt_2026-12-19.pdf.
    /// </summary>
    private static async Task<string?> DocumentFileNameAsync(Guid fileId, string original, EverestDbContext db)
    {
        var version = await db.DocumentVersions.AsNoTracking().Where(v => v.FileId == fileId)
            .Select(v => new { v.Document.Number, v.Document.Category, Version = v.Number, v.StartsOn })
            .SingleOrDefaultAsync();
        return version is null ? null : DocumentFileName(version.Number, version.Version, version.Category, version.StartsOn, original);
    }

    internal static string DocumentFileName(long number, int version, DocumentCategory category, DateOnly startsOn, string original) =>
        $"DOC-{number:D6}_v{version}_{category}_{startsOn:yyyy-MM-dd}{Path.GetExtension(original)}";
}
