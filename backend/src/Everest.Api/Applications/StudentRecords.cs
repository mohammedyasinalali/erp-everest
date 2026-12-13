using System.Security.Claims;
using Everest.Api.Auth;
using Everest.Api.Common;
using Everest.Api.Files;
using Everest.Domain.Applications;
using Everest.Domain.Common;
using Everest.Domain.Students;
using Everest.Infrastructure.Files;
using Everest.Infrastructure.Identity;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Everest.Api.Applications;

/// <summary>What staff screens and the agent portal share about student files and applications.</summary>
internal static class StudentRecords
{
    public const string DuplicatePassport = "duplicate_passport";

    /// <summary>
    /// 409 when another student already has this passport from this country. Staff learn which file it is;
    /// only those allowed (R01-01) learn who is responsible for it. Agents learn nothing about the other file.
    /// </summary>
    public static async Task<ProblemHttpResult?> FindDuplicateAsync(
        EverestDbContext db, ClaimsPrincipal user, string? number, string? country, Guid? exceptId)
    {
        if (string.IsNullOrWhiteSpace(number) || string.IsNullOrWhiteSpace(country))
        {
            return null;
        }

        var key = Passports.Key(number);
        var issuer = country.Trim().ToUpperInvariant();
        var match = await db.Students.AsNoTracking()
            .Where(s => s.PassportKey == key && s.PassportCountry == issuer && s.Id != exceptId)
            .Select(s => new { s.Id, s.Code, s.FullName, Agent = s.Agent == null ? null : s.Agent.FullName })
            .FirstOrDefaultAsync();
        if (match is null)
        {
            return null;
        }

        var details = new Dictionary<string, object?>();
        if (user.IsStaff())
        {
            details["studentId"] = match.Id;
            details["studentCode"] = match.Code;
            details["studentName"] = match.FullName;
            if (user.Can(Permissions.SeeStudentOwner))
            {
                details["owner"] = match.Agent;
                details["direct"] = match.Agent is null;
            }
        }

        return Problems.Conflict(DuplicatePassport, "A student with this passport is already registered.", details);
    }

    public static bool IsPassportClash(DbUpdateException ex) =>
        ex.InnerException is PostgresException { ConstraintName: "ux_students_passport" };

    public static bool IsOpenApplicationClash(DbUpdateException ex) =>
        ex.InnerException is PostgresException { ConstraintName: "ux_applications_one_open_per_university" };

    public static ProblemHttpResult OpenApplicationExists() =>
        Problems.Conflict(
            "open_application_exists",
            "The student already has an open application at this university. Wait until it is accepted or rejected.");

    public static ProblemHttpResult PassportChangeNeedsReview() =>
        Problems.Forbidden("passport_change_needs_review", "Changing a passport on file is done by admissions after checking it.");

    public static async Task<List<StudentFileRow>> FilesAsync(EverestDbContext db, Guid studentId, Guid? agentId = null) =>
        (await db.StudentFiles.AsNoTracking().Include(f => f.File)
            .Where(f => f.StudentId == studentId && (agentId == null || f.AgentId == agentId))
            .OrderBy(f => f.CreatedAt)
            .ToListAsync())
        .Select(f => new StudentFileRow(f.Id, f.Kind, ApplicationViews.ToDto(f.File), f.CreatedAt, f.AgentId != null))
        .ToList();

    public static async Task<List<ApplicationRow>> ApplicationsAsync(EverestDbContext db, Guid studentId, Guid? agentId = null)
    {
        var applications = await db.Applications.AsNoTracking().WithParts()
            .Where(a => a.StudentId == studentId && (agentId == null || a.AgentId == agentId))
            .OrderByDescending(a => a.CreatedAt)
            .ToListAsync();
        return await ApplicationViews.RowsAsync(db, applications);
    }

    public static async Task<(StudentFileRow? Row, string? Error)> AddFileAsync(
        EverestDbContext db, IFileStorage storage, Student student, StudentFileKind kind, IFormFile? file, Guid userId, Guid? agentId)
    {
        var stored = await FileUploads.SaveAsync(file, $"students/{student.Id}", storage);
        if (stored.Error is { } error)
        {
            return (null, error);
        }

        var added = new StudentFile(student, kind, stored.File!, userId, agentId);
        db.StudentFiles.Add(added);
        try
        {
            await db.SaveChangesAsync();
        }
        catch
        {
            await storage.DeleteAsync(stored.File!.StorageKey);
            throw;
        }

        return (new StudentFileRow(added.Id, added.Kind, ApplicationViews.ToDto(added.File), added.CreatedAt, agentId != null), null);
    }

    public record NewApplication(StudentApplication? Application, ValidationProblem? Invalid, ProblemHttpResult? Conflict);

    /// <summary>
    /// A new application: the program carries the university, degree, faculty and language, the request the
    /// semester, and the fee defaults to the program's (R01-02). One open application per university.
    /// </summary>
    public static async Task<NewApplication> CreateApplicationAsync(
        EverestDbContext db, Student student, CreateApplicationRequest request, Guid userId, DateTimeOffset now)
    {
        var program = await db.Programs.Include(p => p.University).SingleOrDefaultAsync(p => p.Id == request.ProgramId);
        if (program is null)
        {
            return new(null, Problems.Validation("programId", "Program not found."), null);
        }

        if (await db.Applications.AnyAsync(a =>
                a.StudentId == student.Id && a.UniversityId == program.UniversityId && StudentApplication.OpenStages.Contains(a.Stage)))
        {
            return new(null, null, OpenApplicationExists());
        }

        StudentApplication application;
        try
        {
            var fee = new Money(request.Fee ?? program.EffectiveFee, program.Currency);
            application = new StudentApplication(student, program, request.IntakeYear, request.IntakeTerm, fee, userId, now);
        }
        catch (DomainException ex)
        {
            return new(null, Problems.Validation("application", ex.Message), null);
        }

        db.Applications.Add(application);
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (IsOpenApplicationClash(ex))
        {
            db.Entry(application).State = EntityState.Detached;
            return new(null, null, OpenApplicationExists());
        }

        return new(application, null, null);
    }

    /// <summary>Stores an upload and attaches it to the application (saved with the next SaveChanges).</summary>
    public static async Task<(Everest.Domain.Files.StoredFile? File, string? Error)> AttachAsync(
        StudentApplication application, ApplicationFileKind kind, IFormFile? file, IFileStorage storage, Guid userId, Guid? agentId)
    {
        var stored = await FileUploads.SaveAsync(file, $"applications/{application.Id}", storage);
        if (stored.Error is { } error)
        {
            return (null, error);
        }

        application.AddFile(kind, stored.File!, userId, agentId);
        return (stored.File, null);
    }
}
