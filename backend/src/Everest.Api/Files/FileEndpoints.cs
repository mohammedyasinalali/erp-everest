using Everest.Api.Auth;
using Everest.Infrastructure.Files;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Files;

internal static class FileEndpoints
{
    public static void MapFileEndpoints(this IEndpointRouteBuilder api)
    {
        api.MapGet("/files/{id:guid}", DownloadAsync).WithTags("Files");
    }

    /// <summary>Staff can open any file; an agent only files on their own receipts and documents.</summary>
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
                await db.PaymentReceipts.AnyAsync(r =>
                    r.FileId == id && r.Installment.Enrollment.Student.AgentId == agentId)
                || await db.AgentDocuments.AnyAsync(d => d.FileId == id && d.AgentId == agentId));

            // 404 rather than 403, so agents can't probe which file ids exist.
            if (!allowed)
            {
                return TypedResults.NotFound();
            }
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
}
