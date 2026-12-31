using System.Security.Claims;
using Everest.Api.Auth;
using Everest.Api.Common;
using Everest.Api.Files;
using Everest.Domain.Applications;
using Everest.Domain.Common;
using Everest.Domain.Students;
using Everest.Domain.Universities;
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
    /// A file is opened with the passport and the country that issued it (R01-01): without them nothing tells that the
    /// student is already on file, so leaving the number out would get around <see cref="FindDuplicateAsync"/>. 400
    /// naming what is missing, or null. Only records brought in from the old files come without one.
    /// </summary>
    public static ValidationProblem? PassportMissing(string? number, string? country) =>
        string.IsNullOrWhiteSpace(number) ? Problems.Validation("passportNumber", "The passport number is required.")
        : string.IsNullOrWhiteSpace(country) ? Problems.Validation("passportCountry", "The passport's issuing country is required.")
        : null;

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
            // Someone else's student: the code alone, to ask about them; not who they are.
            details["studentCode"] = match.Code;
            if (await Agents.MarketScope.OfStudent(db, Agents.MarketScope.For(user), match.Id))
            {
                details["studentId"] = match.Id;
                details["studentName"] = match.FullName;
            }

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

    public static ProblemHttpResult OpenApplicationExists(Guid? programId = null) =>
        Problems.Conflict(
            "open_application_exists",
            "The student already has an open application at this university. Wait until it is accepted or rejected.",
            new() { ["programId"] = programId });

    public static ProblemHttpResult PassportChangeNeedsReview() =>
        Problems.Forbidden("passport_change_needs_review", "Changing a passport on file is done by admissions after checking it.");

    /// <summary>
    /// Seeing a student isn't changing their file (R11-02): those with <see cref="Permissions.EditStudents"/> do, and
    /// the employee responsible for the student.
    /// </summary>
    public static bool StaffMayEdit(ClaimsPrincipal user, Student student) =>
        user.Can(Permissions.EditStudents) || (student.ResponsibleId == user.UserId() && !user.InHandover());

    /// <summary>
    /// The work on students' files. Papers and applications are open to every employee who sees the student; an account
    /// kept for a handover goes on with them only when one of these was named for it (R09-04).
    /// </summary>
    public static readonly string[] FileWork = [Permissions.EditStudents, Permissions.ManageLeads, Permissions.ProcessAdmissions];

    /// <summary>Adding papers to a student's file and applying for them.</summary>
    public static bool StaffMayWorkOnFile(ClaimsPrincipal user) => !user.InHandover() || FileWork.Any(user.Can);

    /// <summary>
    /// Opening a file for a new student (R01-02): whoever changes students' files, and sales, whose inquiries become
    /// students anyway.
    /// </summary>
    public static bool StaffMayOpenFile(ClaimsPrincipal user) =>
        user.Can(Permissions.EditStudents) || user.Can(Permissions.ManageLeads);

    /// <summary>
    /// Whether the user may give the student to another agent, or to none. Whose student this is was settled by the
    /// first papers sent (R03-03), so once the student <paramref name="hasApplied"/> it is decided like a source
    /// dispute: by the deputy or the CEO. Before that it is a correction of the file.
    /// </summary>
    public static bool StaffMayMoveAgent(ClaimsPrincipal user, Student student, bool hasApplied) =>
        StaffMayEdit(user, student) && (!hasApplied || user.Can(Permissions.ApproveAgentTransfers));

    /// <summary>The student has an application or a registration, whatever became of it.</summary>
    public static async Task<bool> HasAppliedAsync(EverestDbContext db, Guid studentId) =>
        await db.Applications.AnyAsync(a => a.StudentId == studentId) || await db.Enrollments.AnyAsync(e => e.StudentId == studentId);

    /// <summary>
    /// The papers on file; an agent's view (<paramref name="agentId"/>) only their own uploads. <paramref name="mayRemove"/>:
    /// who may take a paper off, by the endpoint's rule (none: anyone who sees it).
    /// </summary>
    public static async Task<List<StudentFileRow>> FilesAsync(
        EverestDbContext db, Guid studentId, Guid? agentId = null, Func<StudentFile, bool>? mayRemove = null)
    {
        var applied = await db.Applications.AnyAsync(a => a.StudentId == studentId);
        return (await db.StudentFiles.AsNoTracking().Include(f => f.File)
                .Where(f => f.StudentId == studentId && (agentId == null || f.AgentId == agentId))
                .OrderBy(f => f.CreatedAt)
                .ToListAsync())
            .Select(f => new StudentFileRow(
                f.Id, f.Kind, ApplicationViews.ToDto(f.File), f.CreatedAt, f.AgentId != null, !applied && (mayRemove?.Invoke(f) ?? true)))
            .ToList();
    }

    /// <summary>Staff take a paper off when they uploaded it, or when they are admissions.</summary>
    public static bool StaffMayRemove(StudentFile file, ClaimsPrincipal user) =>
        user.Can(Permissions.ProcessAdmissions) || (file.UploadedById == user.UserId() && StaffMayWorkOnFile(user));

    public static async Task<List<ApplicationRow>> ApplicationsAsync(EverestDbContext db, Guid studentId, Guid? agentId = null)
    {
        var applications = await db.Applications.AsNoTracking().WithParts()
            .Include(a => a.Files.Where(f => ApplicationViews.AcceptanceLetters.Contains(f.Kind) && (agentId == null || f.AgentId == null)))
            .ThenInclude(f => f.File)
            .AsSplitQuery()
            .Where(a => a.StudentId == studentId && (agentId == null || a.AgentId == agentId))
            .OrderByDescending(a => a.CreatedAt)
            .ToListAsync();
        var letters = applications.ToDictionary(a => a.Id, a => a.Files.OrderBy(f => f.CreatedAt).Select(ApplicationViews.ToFileRow).ToList());
        return (await ApplicationViews.RowsAsync(db, applications)).Select(r => r with { Letters = letters[r.Id] }).ToList();
    }

    public static async Task<(StudentFileRow? Row, string? Error)> AddFileAsync(
        EverestDbContext db, IFileStorage storage, Student student, StudentFileKind kind, IFormFile? file, Guid userId, Guid? agentId)
    {
        // The photo is shown on the student's file, so it has to be a picture every browser opens.
        if (kind == StudentFileKind.Photo && file is not null && file.ContentType is not ("image/jpeg" or "image/png" or "image/webp"))
        {
            return (null, "The photo must be a JPG, PNG or WebP image.");
        }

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

        // Whoever uploaded it may take it off again, until the student applies.
        var applied = await db.Applications.AnyAsync(a => a.StudentId == student.Id);
        return (new StudentFileRow(added.Id, added.Kind, ApplicationViews.ToDto(added.File), added.CreatedAt, agentId != null, !applied), null);
    }

    public static async Task<List<StudentFileKind>> PapersOnFileAsync(EverestDbContext db, Guid studentId) =>
        await db.StudentFiles.Where(f => f.StudentId == studentId).Select(f => f.Kind).Distinct().ToListAsync();

    /// <summary>409 naming the papers this degree still needs, or null when the file is complete.</summary>
    public static async Task<ProblemHttpResult?> MissingPapersAsync(EverestDbContext db, Guid studentId, IEnumerable<Degree> degrees)
    {
        var onFile = await PapersOnFileAsync(db, studentId);
        var missing = degrees.SelectMany(d => StudentPapers.Missing(d, onFile)).Distinct().Select(k => k.ToString()).ToList();
        return missing.Count == 0
            ? null
            : Problems.Conflict(
                "papers_missing", "Upload the student's required papers before applying.", new() { ["missing"] = missing });
    }

    /// <summary>
    /// Removes a paper uploaded by mistake, while nothing was sent to a university yet. After the first
    /// application the papers stay: a better copy is added next to them.
    /// </summary>
    public static async Task<ProblemHttpResult?> RemoveFileAsync(EverestDbContext db, IFileStorage storage, StudentFile file)
    {
        if (await db.Applications.AnyAsync(a => a.StudentId == file.StudentId))
        {
            return Problems.Conflict("has_applications", "Papers stay on file once the student has applied. Upload a new copy instead.");
        }

        var key = file.File.StorageKey;
        db.StudentFiles.Remove(file);
        db.StoredFiles.Remove(file.File);
        await db.SaveChangesAsync();
        await storage.DeleteAsync(key);
        return null;
    }

    public const int MaxPrograms = 10;

    public record NewApplications(List<StudentApplication>? Applications, ValidationProblem? Invalid, ProblemHttpResult? Conflict);

    /// <summary>
    /// New applications, all or none: each program carries its university, degree, faculty and language, the
    /// request the semester, and the fee defaults to the program's (R01-02). One open application per university,
    /// and none before the papers its degree needs are on file.
    /// </summary>
    public static async Task<NewApplications> CreateApplicationsAsync(
        EverestDbContext db, Student student, ApplyRequest request, Guid userId, DateTimeOffset now)
    {
        if (request.Programs is not { Count: > 0 and <= MaxPrograms })
        {
            return new(null, Problems.Validation("programs", $"Choose between 1 and {MaxPrograms} programs."), null);
        }

        var ids = request.Programs.Select(p => p.ProgramId).ToHashSet();
        var programs = await db.Programs.Include(p => p.University).Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id);
        if (programs.Count != ids.Count)
        {
            return new(null, Problems.Validation("programId", "Program not found."), null);
        }

        if (programs.Values.FirstOrDefault(p => p.Status == ProgramStatus.QuotaFull) is { } full)
        {
            return new(null, null, Problems.Conflict(
                "quota_full", "The program has no seats left.", new() { ["programId"] = full.Id }));
        }

        var universities = programs.Values.Select(p => p.UniversityId).ToHashSet();
        if (universities.Count != request.Programs.Count)
        {
            return new(null, null, Problems.Conflict("same_university", "Choose one program per university."));
        }

        if (await db.Applications.Where(a =>
                a.StudentId == student.Id && universities.Contains(a.UniversityId) && StudentApplication.OpenStages.Contains(a.Stage))
            .Select(a => (Guid?)a.UniversityId).FirstOrDefaultAsync() is { } taken)
        {
            return new(null, null, OpenApplicationExists(programs.Values.First(p => p.UniversityId == taken).Id));
        }

        if (await MissingPapersAsync(db, student.Id, programs.Values.Select(p => p.Degree)) is { } missing)
        {
            return new(null, null, missing);
        }

        var applications = new List<StudentApplication>();
        try
        {
            foreach (var choice in request.Programs)
            {
                var program = programs[choice.ProgramId];
                var fee = new Money(choice.Fee ?? program.EffectiveFee, program.Currency);
                applications.Add(new StudentApplication(student, program, request.IntakeYear, request.IntakeTerm, fee, userId, now));
            }
        }
        catch (DomainException ex)
        {
            return new(null, Problems.Validation("application", ex), null);
        }

        db.Applications.AddRange(applications);
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (IsOpenApplicationClash(ex))
        {
            applications.ForEach(a => db.Entry(a).State = EntityState.Detached);
            return new(null, null, OpenApplicationExists());
        }

        return new(applications, null, null);
    }

    public record NewApplication(StudentApplication? Application, ValidationProblem? Invalid, ProblemHttpResult? Conflict);

    /// <summary>One application, by the same rules.</summary>
    public static async Task<NewApplication> CreateApplicationAsync(
        EverestDbContext db, Student student, CreateApplicationRequest request, Guid userId, DateTimeOffset now)
    {
        var result = await CreateApplicationsAsync(
            db, student, new(request.IntakeYear, request.IntakeTerm, [new(request.ProgramId, request.Fee)]), userId, now);
        return new(result.Applications?.Single(), result.Invalid, result.Conflict);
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
