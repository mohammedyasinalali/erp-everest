using Everest.Api.Audit;
using Everest.Api.Auth;
using Everest.Api.Common;
using Everest.Api.Notifications;
using Everest.Domain.Applications;
using Everest.Domain.Common;
using Everest.Domain.Notifications;
using Everest.Domain.Students;
using Everest.Infrastructure.Files;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Applications;

/// <summary>
/// The agent's side: they open the student's file, upload the papers and apply to universities;
/// then upload the bank receipt and, after final acceptance, the student certificate for admissions to check.
/// </summary>
internal static class PortalApplicationEndpoints
{
    public static void MapPortalApplicationEndpoints(this IEndpointRouteBuilder api)
    {
        var portal = api.MapGroup("/portal").WithTags("Agent portal").RequireAuthorization(Policies.Agent);
        portal.MapGet("/students", ListStudentsAsync);
        portal.MapPost("/students", CreateStudentAsync);
        portal.MapGet("/students/{id:guid}", GetStudentAsync).AuditView("Student");
        portal.MapPut("/students/{id:guid}", UpdateStudentAsync);
        portal.MapPost("/students/{id:guid}/files", UploadStudentFileAsync).DisableAntiforgery();
        portal.MapDelete("/students/{id:guid}/files/{fileId:guid}", RemoveStudentFileAsync);
        portal.MapPost("/students/{id:guid}/applications", CreateApplicationAsync);
        portal.MapPost("/students/{id:guid}/applications/batch", ApplyAsync);
        portal.MapGet("/applications", ListApplicationsAsync);
        portal.MapGet("/applications/{id:guid}", GetApplicationAsync).AuditView("Application");
        portal.MapPost("/applications/{id:guid}/receipt", ReceiptAsync).DisableAntiforgery();
        portal.MapPost("/applications/{id:guid}/certificate", CertificateAsync).DisableAntiforgery();
        portal.MapPost("/applications/{id:guid}/resubmit", ResubmitAsync);
    }

    private static Guid Agent(HttpContext http) => http.User.AgentId()!.Value;

    private static async Task<Ok<List<PortalStudentRow>>> ListStudentsAsync(HttpContext http, EverestDbContext db)
    {
        var agentId = Agent(http);
        var rows = await db.Students.AsNoTracking()
            .Where(s => s.AgentId == agentId)
            .OrderByDescending(s => s.CreatedAt)
            .Select(s => new
            {
                Student = s,
                Stages = db.Applications.Where(a => a.StudentId == s.Id && a.AgentId == agentId)
                    .OrderByDescending(a => a.StageChangedAt).Select(a => a.Stage).ToList(),
                Papers = db.StudentFiles.Where(f => f.StudentId == s.Id).Select(f => f.Kind).ToList(),
            })
            .ToListAsync();
        return TypedResults.Ok(rows.Select(r => new PortalStudentRow(
            r.Student.Id,
            r.Student.Code,
            r.Student.FullName,
            r.Student.PassportNumber,
            r.Student.PassportCountry,
            r.Stages,
            r.Student.CreatedAt,
            r.Student.Degree is { } degree ? StudentPapers.Missing(degree, r.Papers).Count : 0)).ToList());
    }

    private static async Task<PortalStudentProfile> ProfileAsync(EverestDbContext db, Student s, Guid agentId) =>
        new(
            s.Id,
            s.Code,
            s.FullName,
            s.Nationality,
            s.PassportNumber,
            s.PassportCountry,
            s.BirthDate,
            s.Phone,
            s.Email,
            await StudentRecords.FilesAsync(db, s.Id, agentId),
            await StudentRecords.ApplicationsAsync(db, s.Id, agentId),
            ApplicantDetails.Of(s),
            await StudentRecords.PapersOnFileAsync(db, s.Id),
            s.FirstName,
            s.LastName);

    private static async Task<Results<Created<PortalStudentProfile>, ValidationProblem, ProblemHttpResult>> CreateStudentAsync(
        PortalSaveStudentRequest request, HttpContext http, EverestDbContext db)
    {
        if (StudentRecords.PassportMissing(request.PassportNumber, request.PassportCountry) is { } missing)
        {
            return missing;
        }

        if (await StudentRecords.FindDuplicateAsync(db, http.User, request.PassportNumber, request.PassportCountry, null) is { } duplicate)
        {
            return duplicate;
        }

        var agent = await db.Agents.SingleAsync(a => a.Id == Agent(http));
        Student student;
        try
        {
            student = new Student(request.FirstName, request.LastName, agent);
            student.UpdateDetails(request.Nationality, request.Phone, request.Email, request.BirthDate);
            student.SetPassport(request.PassportNumber, request.PassportCountry);
            student.SetApplicantDetails(request.Degree, request.Gender, request.FatherName, request.MotherName);
        }
        catch (DomainException ex)
        {
            return Problems.Validation("student", ex);
        }

        db.Students.Add(student);
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (StudentRecords.IsPassportClash(ex))
        {
            db.Entry(student).State = EntityState.Detached;
            return (await StudentRecords.FindDuplicateAsync(db, http.User, request.PassportNumber, request.PassportCountry, null))!;
        }

        return TypedResults.Created($"/api/portal/students/{student.Id}", await ProfileAsync(db, student, agent.Id));
    }

    private static async Task<Results<Ok<PortalStudentProfile>, NotFound>> GetStudentAsync(Guid id, HttpContext http, EverestDbContext db)
    {
        var student = await db.Students.AsNoTracking().SingleOrDefaultAsync(s => s.Id == id && s.AgentId == Agent(http));
        return student is null ? TypedResults.NotFound() : TypedResults.Ok(await ProfileAsync(db, student, Agent(http)));
    }

    /// <summary>
    /// The agent fixes their student's details; a passport already on file is changed only by admissions, and a file
    /// that has none yet isn't saved without it.
    /// </summary>
    private static async Task<Results<Ok<PortalStudentProfile>, NotFound, ValidationProblem, ProblemHttpResult>> UpdateStudentAsync(
        Guid id, PortalSaveStudentRequest request, HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        var student = await db.Students.SingleOrDefaultAsync(s => s.Id == id && s.AgentId == Agent(http));
        if (student is null)
        {
            return TypedResults.NotFound();
        }

        if (StudentRecords.PassportMissing(request.PassportNumber, request.PassportCountry) is { } missing)
        {
            return missing;
        }

        if (student.ChangesPassport(request.PassportNumber, request.PassportCountry))
        {
            return StudentRecords.PassportChangeNeedsReview();
        }

        if (await StudentRecords.FindDuplicateAsync(db, http.User, request.PassportNumber, request.PassportCountry, id) is { } duplicate)
        {
            return duplicate;
        }

        try
        {
            student.SetName(request.FirstName, request.LastName);
            student.UpdateDetails(request.Nationality, request.Phone, request.Email, request.BirthDate);
            student.SetPassport(request.PassportNumber, request.PassportCountry);
            student.SetApplicantDetails(request.Degree, request.Gender, request.FatherName, request.MotherName);
            await Commissions.CommissionHooks.NationalityChangedAsync(db, student, clock.Today);
            await db.SaveChangesAsync();
        }
        catch (DomainException ex)
        {
            return Problems.Validation("student", ex);
        }
        catch (DbUpdateException ex) when (StudentRecords.IsPassportClash(ex))
        {
            return (await StudentRecords.FindDuplicateAsync(db, http.User, request.PassportNumber, request.PassportCountry, id))!;
        }

        return TypedResults.Ok(await ProfileAsync(db, student, Agent(http)));
    }

    private static async Task<Results<Created<StudentFileRow>, NotFound, ValidationProblem>> UploadStudentFileAsync(
        Guid id, [FromForm] StudentFileKind kind, IFormFile? file, HttpContext http, EverestDbContext db, IFileStorage storage)
    {
        var student = await db.Students.SingleOrDefaultAsync(s => s.Id == id && s.AgentId == Agent(http));
        if (student is null)
        {
            return TypedResults.NotFound();
        }

        var (row, error) = await StudentRecords.AddFileAsync(db, storage, student, kind, file, http.User.UserId(), Agent(http));
        return row is null ? Problems.Validation("file", error!) : TypedResults.Created($"/api/portal/students/{id}", row);
    }

    private static async Task<Results<Created<ApplicationDetail>, NotFound, ValidationProblem, ProblemHttpResult>> CreateApplicationAsync(
        Guid id, CreateApplicationRequest request, HttpContext http, EverestDbContext db, CompanyClock clock, Notifier notifier)
    {
        var student = await db.Students.SingleOrDefaultAsync(s => s.Id == id && s.AgentId == Agent(http));
        if (student is null)
        {
            return TypedResults.NotFound();
        }

        // Agents apply at the catalog fee; a different fee is agreed with admissions.
        var result = await StudentRecords.CreateApplicationAsync(db, student, request with { Fee = null }, http.User.UserId(), clock.Now);
        if (result.Invalid is { } invalid)
        {
            return invalid;
        }

        if (result.Conflict is { } conflict)
        {
            return conflict;
        }

        var created = (await ApplicationViews.LoadAsync(db, result.Application!.Id))!;
        await notifier.ToPositionsAsync(
            ApplicationEndpoints.AdmissionsPositions, NotificationType.ApplicationSubmitted,
            ApplicationEndpoints.Data(created), ApplicationEndpoints.Link(created), studentId: created.StudentId);
        return TypedResults.Created(
            $"/api/portal/applications/{created.Id}", await ApplicationViews.DetailAsync(db, created, http.User, Agent(http)));
    }

    /// <summary>Several programs in one step: all are applied to, or none.</summary>
    private static async Task<Results<Created<List<ApplicationRow>>, NotFound, ValidationProblem, ProblemHttpResult>> ApplyAsync(
        Guid id, ApplyRequest request, HttpContext http, EverestDbContext db, CompanyClock clock, Notifier notifier)
    {
        var student = await db.Students.SingleOrDefaultAsync(s => s.Id == id && s.AgentId == Agent(http));
        if (student is null)
        {
            return TypedResults.NotFound();
        }

        // Agents apply at the catalog fee; a different fee is agreed with admissions.
        var atCatalogFee = request with { Programs = request.Programs?.Select(p => p with { Fee = null }).ToList()! };
        var result = await StudentRecords.CreateApplicationsAsync(db, student, atCatalogFee, http.User.UserId(), clock.Now);
        if (result.Invalid is { } invalid)
        {
            return invalid;
        }

        if (result.Conflict is { } conflict)
        {
            return conflict;
        }

        foreach (var created in result.Applications!)
        {
            await notifier.ToPositionsAsync(
                ApplicationEndpoints.AdmissionsPositions, NotificationType.ApplicationSubmitted,
                ApplicationEndpoints.Data(created), ApplicationEndpoints.Link(created), studentId: created.StudentId);
        }

        return TypedResults.Created($"/api/portal/students/{id}", await ApplicationViews.RowsAsync(db, result.Applications));
    }

    /// <summary>The agent removes a paper they uploaded by mistake, before any application.</summary>
    private static async Task<Results<NoContent, NotFound, ProblemHttpResult>> RemoveStudentFileAsync(
        Guid id, Guid fileId, HttpContext http, EverestDbContext db, IFileStorage storage)
    {
        var agentId = Agent(http);
        var file = await db.StudentFiles.Include(f => f.File).SingleOrDefaultAsync(f =>
            f.Id == fileId && f.StudentId == id && f.AgentId == agentId && f.Student.AgentId == agentId);
        if (file is null)
        {
            return TypedResults.NotFound();
        }

        return await StudentRecords.RemoveFileAsync(db, storage, file) is { } problem ? problem : TypedResults.NoContent();
    }

    private static async Task<Ok<List<ApplicationRow>>> ListApplicationsAsync(HttpContext http, EverestDbContext db)
    {
        var agentId = Agent(http);
        var applications = await db.Applications.AsNoTracking().WithParts()
            .Where(a => a.AgentId == agentId)
            .OrderByDescending(a => a.StageChangedAt)
            .Take(500)
            .ToListAsync();
        return TypedResults.Ok(await ApplicationViews.RowsAsync(db, applications));
    }

    private static async Task<StudentApplication?> MineAsync(HttpContext http, EverestDbContext db, Guid id)
    {
        var application = await ApplicationViews.LoadAsync(db, id);
        return application?.AgentId == Agent(http) ? application : null;
    }

    private static async Task<Results<Ok<ApplicationDetail>, NotFound>> GetApplicationAsync(Guid id, HttpContext http, EverestDbContext db)
    {
        var application = await MineAsync(http, db, id);
        return application is null
            ? TypedResults.NotFound()
            : TypedResults.Ok(await ApplicationViews.DetailAsync(db, application, http.User, Agent(http)));
    }

    /// <summary>The bank receipt (first payment or the full amount). Allowed before the offer letter too.</summary>
    private static async Task<Results<Ok<ApplicationDetail>, NotFound, ValidationProblem, ProblemHttpResult>> ReceiptAsync(
        Guid id, IFormFile? file, HttpContext http, EverestDbContext db, IFileStorage storage, CompanyClock clock, Notifier notifier)
    {
        var application = await MineAsync(http, db, id);
        if (application is null)
        {
            return TypedResults.NotFound();
        }

        const ApplicationStage stage = ApplicationStage.PaymentUnderReview;
        if (!application.NextStages.Contains(stage))
        {
            return Problems.Conflict("stage_not_allowed", $"The application can't go from {application.Stage} to {stage}.");
        }

        var (stored, error) = await StudentRecords.AttachAsync(
            application, ApplicationFileKind.PaymentReceipt, file, storage, http.User.UserId(), Agent(http));
        if (error is not null)
        {
            return Problems.Validation("file", error);
        }

        try
        {
            application.MoveTo(stage, null, http.User.UserId(), clock.Now);
            await db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            await storage.DeleteAsync(stored!.StorageKey);
            return Problems.Conflict("application_changed", "The application just changed. Reload and try again.");
        }
        catch
        {
            await storage.DeleteAsync(stored!.StorageKey);
            throw;
        }

        await notifier.ToPositionsAsync(
            ApplicationEndpoints.AdmissionsPositions, NotificationType.ApplicationStageChanged,
            ApplicationEndpoints.Data(application), ApplicationEndpoints.Link(application), studentId: application.StudentId);
        return TypedResults.Ok(await ApplicationViews.DetailAsync(db, application, http.User, Agent(http)));
    }

    /// <summary>
    /// The öğrenci belgesi, after final acceptance. The agent's own upload only puts it on file and tells admissions:
    /// they check what an agent sends (R01-02), and the application is complete, and the agent's share owed, when they
    /// accept it by moving the stage (R05-01).
    /// </summary>
    private static async Task<Results<Ok<ApplicationDetail>, NotFound, ValidationProblem, ProblemHttpResult>> CertificateAsync(
        Guid id, IFormFile? file, HttpContext http, EverestDbContext db, IFileStorage storage, Notifier notifier)
    {
        var application = await MineAsync(http, db, id);
        if (application is null)
        {
            return TypedResults.NotFound();
        }

        if (!application.NextStages.Contains(ApplicationStage.Completed))
        {
            return Problems.Conflict("stage_not_allowed", "The student certificate comes after the final acceptance.");
        }

        var (stored, error) = await StudentRecords.AttachAsync(
            application, ApplicationFileKind.StudentCertificate, file, storage, http.User.UserId(), Agent(http));
        if (error is not null)
        {
            return Problems.Validation("file", error);
        }

        try
        {
            await db.SaveChangesAsync();
        }
        catch
        {
            await storage.DeleteAsync(stored!.StorageKey);
            throw;
        }

        await notifier.ToPositionsAsync(
            ApplicationEndpoints.AdmissionsPositions, NotificationType.CertificateUploaded,
            ApplicationEndpoints.Data(application), ApplicationEndpoints.Link(application), studentId: application.StudentId);
        return TypedResults.Ok(await ApplicationViews.DetailAsync(db, application, http.User, Agent(http)));
    }

    /// <summary>After sending what was missing, the agent puts the application back in the admissions queue.</summary>
    private static async Task<Results<Ok<ApplicationDetail>, NotFound, ProblemHttpResult>> ResubmitAsync(
        Guid id, ResubmitRequest request, HttpContext http, EverestDbContext db, CompanyClock clock, Notifier notifier)
    {
        var application = await MineAsync(http, db, id);
        if (application is null)
        {
            return TypedResults.NotFound();
        }

        if (application.Stage != ApplicationStage.MissingPapers)
        {
            return Problems.Conflict("stage_not_allowed", "Only an application with missing papers can be sent again.");
        }

        try
        {
            application.MoveTo(ApplicationStage.Submitted, request.Note, http.User.UserId(), clock.Now);
            await db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            return Problems.Conflict("application_changed", "The application just changed. Reload and try again.");
        }

        await notifier.ToPositionsAsync(
            ApplicationEndpoints.AdmissionsPositions, NotificationType.ApplicationStageChanged,
            ApplicationEndpoints.Data(application), ApplicationEndpoints.Link(application), studentId: application.StudentId);
        return TypedResults.Ok(await ApplicationViews.DetailAsync(db, application, http.User, Agent(http)));
    }
}
