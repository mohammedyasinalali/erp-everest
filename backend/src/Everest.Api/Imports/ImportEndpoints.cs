using System.Security.Cryptography;
using Everest.Api.Audit;
using Everest.Api.Auth;
using Everest.Api.Common;
using Everest.Domain.Imports;
using Everest.Infrastructure.Identity;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Everest.Api.Imports;

/// <summary>One row of the file as the preview shows it.</summary>
public record ImportRowView(
    int Row,
    string? LegacyCode,
    string? Name,
    string? Passport,
    string? Nationality,
    DateOnly? BirthDate,
    ImportOutcome Outcome,
    string? Reason,
    /// <summary>The STU code of the student it matched, when it matched one.</summary>
    string? StudentCode);

public record ImportBatchRow(
    Guid Id,
    ImportKind Kind,
    string FileName,
    string Sheet,
    string? ImportedBy,
    DateTimeOffset ImportedAt,
    int Created,
    int Matched,
    int AlreadyImported,
    int Review);

public record ImportPreview(
    string FileName,
    string Sheet,
    int New,
    int Matched,
    int AlreadyImported,
    int Review,
    /// <summary>Set when this very file was imported before: importing it again is refused.</summary>
    ImportBatchRow? ImportedBefore,
    List<ImportRowView> Rows);

public record ReviewRowView(int Row, string? LegacyCode, string Reason, Dictionary<string, string> Values);

public record ImportBatchDetail(ImportBatchRow Batch, List<ReviewRowView> ReviewRows);

/// <summary>
/// Bringing the old Excel files in (phase 1). For now the STUDENTS sheet of YEARLY_STUDENT_DATA; the other files
/// follow the modules they feed. Preview first, then import: the same file never goes in twice.
/// </summary>
internal static class ImportEndpoints
{
    public static void MapImportEndpoints(this IEndpointRouteBuilder api)
    {
        var imports = api.MapGroup("/imports").WithTags("Imports").RequireAuthorization(Policies.For(Permissions.ImportData));
        imports.MapGet("/", ListAsync);
        imports.MapGet("/{id:guid}", GetAsync).AuditView("ImportBatch");
        imports.MapPost("/students/preview", PreviewAsync).DisableAntiforgery();
        imports.MapPost("/students", ImportAsync).DisableAntiforgery();
    }

    private static async Task<Results<Ok<ImportPreview>, ProblemHttpResult>> PreviewAsync(IFormFile? file, EverestDbContext db)
    {
        var (bytes, problem) = await ReadAsync(file);
        if (problem is not null)
        {
            return problem;
        }

        try
        {
            using var stream = new MemoryStream(bytes!);
            var (sheet, plan) = await StudentImport.PlanAsync(stream, db);
            var before = await BatchesAsync(db, db.ImportBatches.Where(b => b.Kind == ImportKind.Students && b.FileHash == Hash(bytes!)));
            return TypedResults.Ok(new ImportPreview(
                file!.FileName,
                sheet,
                plan.Count(r => r.Outcome == ImportOutcome.New),
                plan.Count(r => r.Outcome == ImportOutcome.Matched),
                plan.Count(r => r.Outcome == ImportOutcome.AlreadyImported),
                plan.Count(r => r.Outcome == ImportOutcome.Review),
                before.SingleOrDefault(),
                plan.Select(r => new ImportRowView(
                    r.Row, r.LegacyCode, r.Name, r.Passport, r.Nationality, r.BirthDate, r.Outcome, r.Reason, r.Existing?.Code)).ToList()));
        }
        catch (XlsxException ex)
        {
            return Bad(ex.Code, ex.Message);
        }
    }

    private static async Task<Results<Created<ImportBatchDetail>, ProblemHttpResult>> ImportAsync(
        IFormFile? file, HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        var (bytes, problem) = await ReadAsync(file);
        if (problem is not null)
        {
            return problem;
        }

        var hash = Hash(bytes!);
        if (await db.ImportBatches.AnyAsync(b => b.Kind == ImportKind.Students && b.FileHash == hash))
        {
            return Problems.Conflict("already_imported", "This file was already imported.");
        }

        ImportBatch batch;
        try
        {
            using var stream = new MemoryStream(bytes!);
            var (sheet, plan) = await StudentImport.PlanAsync(stream, db);
            batch = new ImportBatch(ImportKind.Students, file!.FileName, hash, sheet, http.User.UserId(), clock.Now);
            var (created, matched) = StudentImport.Apply(db, plan);
            batch.Count(created, matched, plan.Count(r => r.Outcome == ImportOutcome.AlreadyImported));
            foreach (var row in plan.Where(r => r.Outcome == ImportOutcome.Review))
            {
                batch.SetAside(row.Row, row.LegacyCode, row.Reason!, row.Values);
            }
        }
        catch (XlsxException ex)
        {
            return Bad(ex.Code, ex.Message);
        }

        db.ImportBatches.Add(batch);
        try
        {
            // One save: the students and the record of the import go in together, or not at all.
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Someone imported this file, or the same students, at the same moment.
            return Problems.Conflict("already_imported", "This file, or some of its students, was imported at the same time.");
        }

        return TypedResults.Created($"/api/imports/{batch.Id}", await DetailAsync(db, batch.Id));
    }

    private static async Task<Ok<List<ImportBatchRow>>> ListAsync(EverestDbContext db) =>
        TypedResults.Ok(await BatchesAsync(db, db.ImportBatches));

    private static async Task<Results<Ok<ImportBatchDetail>, NotFound>> GetAsync(Guid id, EverestDbContext db) =>
        await db.ImportBatches.AnyAsync(b => b.Id == id) ? TypedResults.Ok(await DetailAsync(db, id)) : TypedResults.NotFound();

    private static async Task<ImportBatchDetail> DetailAsync(EverestDbContext db, Guid id)
    {
        var batch = (await BatchesAsync(db, db.ImportBatches.Where(b => b.Id == id))).Single();
        var rows = await db.ImportReviewRows.AsNoTracking()
            .Where(r => r.BatchId == id)
            .OrderBy(r => r.RowNumber)
            .Select(r => new ReviewRowView(r.RowNumber, r.LegacyCode, r.Reason, r.Values))
            .ToListAsync();
        return new ImportBatchDetail(batch, rows);
    }

    private static Task<List<ImportBatchRow>> BatchesAsync(EverestDbContext db, IQueryable<ImportBatch> query) =>
        query.AsNoTracking()
            .OrderByDescending(b => b.ImportedAt)
            .Select(b => new ImportBatchRow(
                b.Id, b.Kind, b.FileName, b.Sheet,
                db.Users.Where(u => u.Id == b.ImportedById).Select(u => u.FullName).FirstOrDefault(),
                b.ImportedAt, b.Created, b.Matched, b.AlreadyImported, b.ReviewRows.Count))
            .ToListAsync();

    private static async Task<(byte[]? Bytes, ProblemHttpResult? Problem)> ReadAsync(IFormFile? file)
    {
        if (file is null || file.Length == 0)
        {
            return (null, Bad("bad_file", "Choose the Excel file."));
        }

        if (file.Length > XlsxReader.MaxFileBytes)
        {
            return (null, Bad("too_large", "The file must be 20 MB or smaller."));
        }

        using var buffer = new MemoryStream();
        await file.CopyToAsync(buffer);
        return (buffer.ToArray(), null);
    }

    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    private static ProblemHttpResult Bad(string code, string title) =>
        TypedResults.Problem(title: title, statusCode: StatusCodes.Status400BadRequest,
            extensions: new Dictionary<string, object?> { ["code"] = code });
}
