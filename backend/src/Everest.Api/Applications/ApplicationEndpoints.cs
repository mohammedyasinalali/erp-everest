using Everest.Api.Agents;
using Everest.Api.Audit;
using Everest.Infrastructure.Audit;
using Everest.Api.Auth;
using Everest.Api.Common;
using Everest.Api.Notifications;
using Everest.Api.Students;
using Everest.Domain.Applications;
using Everest.Domain.Common;
using Everest.Domain.Notifications;
using Everest.Domain.Students;
using Everest.Infrastructure.Files;
using Everest.Infrastructure.Identity;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Applications;

/// <summary>Staff side of applications (طلبات): the admissions queue, stages, visa, edits and cancelling.</summary>
internal static class ApplicationEndpoints
{
    /// <summary>Who hears about new applications and agents' uploads.</summary>
    public static readonly string[] AdmissionsPositions = [Positions.AdmissionsManager, Positions.AdmissionsOfficer];

    public static void MapApplicationEndpoints(this IEndpointRouteBuilder api)
    {
        var students = api.MapGroup("/students").WithTags("Applications").RequireAuthorization(Policies.Staff)
            .AddEndpointFilter(MarketScope.Filter(MarketScope.OfStudent))
            .InHandover(StudentRecords.FileWork);
        students.MapPost("/{id:guid}/files", UploadStudentFileAsync).DisableAntiforgery();
        students.MapDelete("/{id:guid}/files/{fileId:guid}", RemoveStudentFileAsync);
        students.MapGet("/{id:guid}/papers.zip", DownloadPapersAsync).AuditView("Student", AuditActions.Download);
        students.MapPost("/{id:guid}/applications", CreateAsync);
        students.MapPost("/{id:guid}/applications/batch", ApplyAsync);

        // Each change is admissions' work, checked by its handler: in a handover it goes on when that was named.
        var applications = api.MapGroup("/applications").WithTags("Applications").RequireAuthorization(Policies.Staff)
            .AddEndpointFilter(MarketScope.Filter(MarketScope.OfApplication))
            .InHandover(Permissions.ProcessAdmissions, Permissions.EditRegistered);
        applications.MapGet("/", ListAsync);
        applications.MapGet("/{id:guid}", GetAsync).AuditView("Application");
        applications.MapPut("/{id:guid}", UpdateAsync);
        applications.MapPost("/{id:guid}/stage", MoveAsync).DisableAntiforgery();
        applications.MapPost("/{id:guid}/files", UploadFileAsync).DisableAntiforgery();
        applications.MapPut("/{id:guid}/visa", SetVisaAsync);
        applications.MapPost("/{id:guid}/cancel", CancelAsync);
    }

    private static async Task<Results<Created<StudentFileRow>, NotFound, ValidationProblem>> UploadStudentFileAsync(
        Guid id, [FromForm] StudentFileKind kind, IFormFile? file, HttpContext http, EverestDbContext db, IFileStorage storage)
    {
        var student = await db.Students.SingleOrDefaultAsync(s => s.Id == id);
        if (student is null)
        {
            return TypedResults.NotFound();
        }

        var (row, error) = await StudentRecords.AddFileAsync(db, storage, student, kind, file, http.User.UserId(), null);
        return row is null ? Problems.Validation("file", error!) : TypedResults.Created($"/api/students/{id}", row);
    }

    private static async Task<Results<Created<ApplicationDetail>, NotFound, ValidationProblem, ProblemHttpResult>> CreateAsync(
        Guid id, CreateApplicationRequest request, HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        var student = await db.Students.SingleOrDefaultAsync(s => s.Id == id);
        if (student is null)
        {
            return TypedResults.NotFound();
        }

        var result = await StudentRecords.CreateApplicationAsync(db, student, request, http.User.UserId(), clock.Now);
        if (result.Invalid is { } invalid)
        {
            return invalid;
        }

        if (result.Conflict is { } conflict)
        {
            return conflict;
        }

        var created = (await ApplicationViews.LoadAsync(db, result.Application!.Id))!;
        return TypedResults.Created($"/api/applications/{created.Id}", await ApplicationViews.DetailAsync(db, created, http.User));
    }

    /// <summary>Several programs in one step: all are applied to, or none.</summary>
    private static async Task<Results<Created<List<ApplicationRow>>, NotFound, ValidationProblem, ProblemHttpResult>> ApplyAsync(
        Guid id, ApplyRequest request, HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        var student = await db.Students.SingleOrDefaultAsync(s => s.Id == id);
        if (student is null)
        {
            return TypedResults.NotFound();
        }

        var result = await StudentRecords.CreateApplicationsAsync(db, student, request, http.User.UserId(), clock.Now);
        if (result.Invalid is { } invalid)
        {
            return invalid;
        }

        if (result.Conflict is { } conflict)
        {
            return conflict;
        }

        return TypedResults.Created($"/api/students/{id}", await ApplicationViews.RowsAsync(db, result.Applications!));
    }

    /// <summary>A paper uploaded by mistake: removed by who uploaded it or by admissions, before any application.</summary>
    private static async Task<Results<NoContent, NotFound, ProblemHttpResult>> RemoveStudentFileAsync(
        Guid id, Guid fileId, HttpContext http, EverestDbContext db, IFileStorage storage)
    {
        var file = await db.StudentFiles.Include(f => f.File).SingleOrDefaultAsync(f => f.Id == fileId && f.StudentId == id);
        if (file is null)
        {
            return TypedResults.NotFound();
        }

        if (!StudentRecords.StaffMayRemove(file, http.User))
        {
            return Problems.Forbidden("admissions_only", "Only admissions or whoever uploaded a paper can remove it.");
        }

        return await StudentRecords.RemoveFileAsync(db, storage, file) is { } problem ? problem : TypedResults.NoContent();
    }

    /// <summary>Every paper on the file in one zip, named by the student's code: for admissions to submit them.</summary>
    private static async Task<Results<FileStreamHttpResult, NotFound, ProblemHttpResult>> DownloadPapersAsync(
        Guid id, HttpContext http, EverestDbContext db, IFileStorage storage, AuditLog audit)
    {
        if (!http.User.Can(Permissions.ProcessAdmissions))
        {
            return Problems.Forbidden("admissions_only", "Only admissions downloads a student's papers together.");
        }

        var student = await db.Students.AsNoTracking().SingleOrDefaultAsync(s => s.Id == id);
        if (student is null || await PaperArchive.BuildAsync(student, db, storage, http.RequestAborted) is not { } zip)
        {
            return TypedResults.NotFound();
        }

        audit.Taken = new Download("Student", id, $"{student.Code}.zip", null, Files.FileOwners.Student(student.FullName, student.Code));
        http.Response.Headers.XContentTypeOptions = "nosniff";
        return TypedResults.File(zip, "application/zip", $"{student.Code}.zip");
    }

    /// <summary>
    /// The admissions queue: open applications oldest-waiting first (R01-05), or any stage on request.
    /// Search by application code, student code, name or passport.
    /// </summary>
    private static async Task<Ok<ApplicationsPage>> ListAsync(
        HttpContext http, EverestDbContext db, ApplicationStage? stage = null, string? search = null, Guid? agentId = null, int page = 1)
    {
        page = Math.Clamp(page, 1, 10_000);
        var query = Matching(db, MarketScope.For(http.User), search);
        if (agentId is { } agent)
        {
            query = query.Where(a => a.AgentId == agent);
        }

        var counts = await query.GroupBy(a => a.Stage).Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.Key, g => g.Count);

        var items = await InStage(query, stage)
            .Skip((page - 1) * ApplicationViews.PageSize)
            .Take(ApplicationViews.PageSize + 1)
            .ToListAsync();

        var rows = await ApplicationViews.RowsAsync(db, items.Take(ApplicationViews.PageSize).ToList());
        return TypedResults.Ok(new ApplicationsPage(rows, items.Count > ApplicationViews.PageSize, counts));
    }

    /// <summary>The applications this user sees that match the search.</summary>
    private static IQueryable<StudentApplication> Matching(EverestDbContext db, MarketScope scope, string? search)
    {
        var query = scope.Applications(db.Applications.AsNoTracking(), db);
        if (string.IsNullOrWhiteSpace(search))
        {
            return query;
        }

        var pattern = StudentViews.LikePattern(search);
        var key = Passports.Key(search);
        return query.Where(a =>
            EF.Functions.ILike(a.Code, pattern)
            || EF.Functions.ILike(a.Student.Code, pattern)
            || EF.Functions.ILike(a.Student.FullName, pattern)
            || (key.Length > 0 && a.Student.PassportKey == key));
    }

    /// <summary>One stage, or every open one; the longest waiting first (R01-05).</summary>
    private static IQueryable<StudentApplication> InStage(IQueryable<StudentApplication> query, ApplicationStage? stage) =>
        (stage is { } s ? query.Where(a => a.Stage == s) : query.Where(a => StudentApplication.OpenStages.Contains(a.Stage)))
            .WithParts()
            .OrderBy(a => a.StageChangedAt).ThenBy(a => a.Id);

    /// <summary>Every page of the list on screen, for its export.</summary>
    public static async Task<List<ApplicationRow>> RowsAsync(EverestDbContext db, MarketScope scope, ApplicationStage? stage, string? search) =>
        await ApplicationViews.RowsAsync(db, await InStage(Matching(db, scope, search), stage).ToListAsync());

    private static async Task<Results<Ok<ApplicationDetail>, NotFound>> GetAsync(Guid id, HttpContext http, EverestDbContext db)
    {
        var application = await ApplicationViews.LoadAsync(db, id);
        return application is null
            ? TypedResults.NotFound()
            : TypedResults.Ok(await ApplicationViews.DetailAsync(db, application, http.User));
    }

    /// <summary>
    /// R01-04: before registration admissions may correct it and the admissions manager is told;
    /// after registration only the deputy or the CEO may. Every version stays in the activity log.
    /// </summary>
    private static async Task<Results<Ok<ApplicationDetail>, NotFound, ValidationProblem, ProblemHttpResult>> UpdateAsync(
        Guid id, UpdateApplicationRequest request, HttpContext http, EverestDbContext db, CompanyClock clock, Notifier notifier)
    {
        var application = await ApplicationViews.LoadAsync(db, id);
        if (application is null)
        {
            return TypedResults.NotFound();
        }

        if (MayNotChange(http, application) is { } refused)
        {
            return refused;
        }

        var program = await db.Programs.Include(p => p.University).SingleOrDefaultAsync(p => p.Id == request.ProgramId);
        if (program is null)
        {
            return Problems.Validation("programId", "Program not found.");
        }

        if (program.UniversityId != application.UniversityId && application.IsOpen
            && await db.Applications.AnyAsync(a => a.Id != id && a.StudentId == application.StudentId
                                                   && a.UniversityId == program.UniversityId
                                                   && StudentApplication.OpenStages.Contains(a.Stage)))
        {
            return StudentRecords.OpenApplicationExists();
        }

        // Another degree may need more papers than the file was opened with.
        if (program.Degree != application.Program.Degree
            && await StudentRecords.MissingPapersAsync(db, application.StudentId, [program.Degree]) is { } missing)
        {
            return missing;
        }

        // At another university the route chosen for the old one doesn't stand, nor a commission priced from it.
        var leavesRoute = application.AgreementId is not null && program.UniversityId != application.UniversityId;
        if (leavesRoute && !await Commissions.CommissionHooks.RouteWithdrawnAsync(db, application))
        {
            return Problems.Conflict("route_fixed",
                "Everest's commission on this application is confirmed, collected or under review, so it can't move to another university. "
                + "Cancel it and apply to the other university instead.");
        }

        try
        {
            application.Change(program, request.IntakeYear, request.IntakeTerm, new Money(request.Fee, program.Currency));
            if (!leavesRoute)
            {
                await Commissions.CommissionHooks.ApplicationChangedAsync(db, application, clock.Today);
            }

            await db.SaveChangesAsync();
        }
        catch (DomainException ex)
        {
            return Problems.Validation("application", ex);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Changed();
        }
        catch (DbUpdateException ex) when (StudentRecords.IsOpenApplicationClash(ex))
        {
            return StudentRecords.OpenApplicationExists();
        }

        if (!application.IsRegistered && http.User.Position() != Positions.AdmissionsManager)
        {
            await notifier.ToPositionsAsync(
                [Positions.AdmissionsManager], NotificationType.ApplicationChanged, Data(application), Link(application), http.User.UserId(),
                application.StudentId);
        }

        // Choosing the route is the CEO's alone (R04-01): they are told it waits for them again.
        if (leavesRoute)
        {
            await notifier.ToHoldersAsync(
                Permissions.ChooseRoute, NotificationType.ApplicationRouteWithdrawn, Data(application), Link(application), http.User.UserId(),
                application.StudentId);
        }

        return TypedResults.Ok(await ApplicationViews.DetailAsync(db, application, http.User));
    }

    /// <summary>
    /// Moves the application to its next stage. Stages that need a file take it in the same request
    /// (offer letter, receipt, final acceptance, student certificate). Final acceptance creates the registration.
    /// </summary>
    private static async Task<Results<Ok<ApplicationDetail>, NotFound, ValidationProblem, ProblemHttpResult>> MoveAsync(
        Guid id,
        [FromForm] ApplicationStage stage,
        [FromForm] string? note,
        [FromForm] DateOnly? offerExpiresOn,
        IFormFile? file,
        HttpContext http,
        EverestDbContext db,
        IFileStorage storage,
        CompanyClock clock,
        Notifier notifier)
    {
        if (!http.User.Can(Permissions.ProcessAdmissions))
        {
            return Problems.Forbidden("admissions_only", "Only admissions move applications through their stages.");
        }

        var application = await ApplicationViews.LoadAsync(db, id);
        if (application is null)
        {
            return TypedResults.NotFound();
        }

        if (note is { Length: > 2000 })
        {
            return Problems.Validation("note", "The note is too long.");
        }

        if (!application.NextStages.Contains(stage))
        {
            return Problems.Conflict("stage_not_allowed", $"The application can't go from {application.Stage} to {stage}.");
        }

        var wasPaid = application.IsPaid;
        Everest.Domain.Partners.PartnerCommission? claimed = null;
        var stored = default(Everest.Domain.Files.StoredFile);
        if (file is not null && StudentApplication.RequiredFile(stage) is { } kind)
        {
            var (saved, error) = await StudentRecords.AttachAsync(application, kind, file, storage, http.User.UserId(), null);
            if (error is not null)
            {
                return Problems.Validation("file", error);
            }

            stored = saved;
        }

        try
        {
            if (stage == ApplicationStage.FinalAcceptance)
            {
                application.Register(clock.Today, note, http.User.UserId(), clock.Now);
            }
            else
            {
                application.MoveTo(stage, note, http.User.UserId(), clock.Now, offerExpiresOn);
            }

            if (application.IsClosed)
            {
                claimed = await Commissions.CommissionHooks.ApplicationClosedAsync(db, application, wasPaid, note, clock.Now);
            }

            // The student certificate is in: the agent's approved share is owed now.
            if (stage == ApplicationStage.Completed && application.Enrollment?.Commission is { } share)
            {
                await Commissions.AgentDebts.OpenAsync(db, [share], clock.Today, http.User.UserId());
            }

            await db.SaveChangesAsync();
        }
        catch (Exception ex) when (ex is DomainException or DbUpdateConcurrencyException)
        {
            if (stored is not null)
            {
                await storage.DeleteAsync(stored.StorageKey);
            }

            return ex is DomainException broken ? Problems.Validation("stage", broken) : Changed();
        }
        catch
        {
            if (stored is not null)
            {
                await storage.DeleteAsync(stored.StorageKey);
            }

            throw;
        }

        if (claimed is not null)
        {
            await Commissions.ClaimNotices.OpenedAsync(notifier, claimed, http.User.UserId());
        }

        if (application.AgentId is { } agentId)
        {
            await notifier.ToAgentAsync(agentId, NotificationType.ApplicationStageChanged, Data(application), $"/portal/applications/{id}");
        }

        return TypedResults.Ok(await ApplicationViews.DetailAsync(db, application, http.User));
    }

    private static async Task<Results<Ok<ApplicationDetail>, NotFound, ValidationProblem, ProblemHttpResult>> UploadFileAsync(
        Guid id, [FromForm] ApplicationFileKind kind, IFormFile? file, HttpContext http, EverestDbContext db, IFileStorage storage)
    {
        var application = await ApplicationViews.LoadAsync(db, id);
        if (application is null)
        {
            return TypedResults.NotFound();
        }

        if (!http.User.Can(Permissions.ProcessAdmissions))
        {
            return Problems.Forbidden("admissions_only", "Only admissions add papers to an application.");
        }

        var (stored, error) = await StudentRecords.AttachAsync(application, kind, file, storage, http.User.UserId(), null);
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

        return TypedResults.Ok(await ApplicationViews.DetailAsync(db, application, http.User));
    }

    /// <summary>Visa follow-up is kept apart from the stage (R01-03): moving stages never resets it.</summary>
    private static async Task<Results<Ok<ApplicationDetail>, NotFound, ProblemHttpResult>> SetVisaAsync(
        Guid id, VisaRequest request, HttpContext http, EverestDbContext db)
    {
        if (!http.User.Can(Permissions.ProcessAdmissions))
        {
            return Problems.Forbidden("admissions_only", "Only admissions follow up visas.");
        }

        var application = await ApplicationViews.LoadAsync(db, id);
        if (application is null)
        {
            return TypedResults.NotFound();
        }

        application.SetVisa(request.Status, request.Note);
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            return Changed();
        }

        return TypedResults.Ok(await ApplicationViews.DetailAsync(db, application, http.User));
    }

    /// <summary>Cancelling needs a reason (R01-03); after registration only the deputy or the CEO may (R01-04).</summary>
    private static async Task<Results<Ok<ApplicationDetail>, NotFound, ValidationProblem, ProblemHttpResult>> CancelAsync(
        Guid id, CancelApplicationRequest request, HttpContext http, EverestDbContext db, CompanyClock clock, Notifier notifier)
    {
        var application = await ApplicationViews.LoadAsync(db, id);
        if (application is null)
        {
            return TypedResults.NotFound();
        }

        if (MayNotChange(http, application) is { } refused)
        {
            return refused;
        }

        // What a receipt under review says about a payment is settled before its registration is closed for good.
        if (application.EnrollmentId is { } registration
            && await db.PaymentReceipts.AnyAsync(r => r.Status == ReceiptStatus.Pending && r.Installment.EnrollmentId == registration))
        {
            return Problems.Conflict("receipt_pending",
                "A payment receipt on this registration is waiting for review. Confirm or reject it first.");
        }

        Everest.Domain.Partners.PartnerCommission? claimed;
        var beforeRegistration = !application.IsRegistered;
        try
        {
            var wasPaid = application.IsPaid;
            application.Cancel(request.Reason, request.Notes, http.User.UserId(), clock.Now);
            claimed = await Commissions.CommissionHooks.ApplicationClosedAsync(db, application, wasPaid, request.Reason, clock.Now);
            await db.SaveChangesAsync();
        }
        catch (DomainException ex)
        {
            return Problems.Validation("reason", ex);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Changed();
        }

        if (claimed is not null)
        {
            await Commissions.ClaimNotices.OpenedAsync(notifier, claimed, http.User.UserId());
        }

        // R01-04: before registration the admissions manager is told of what their team undid, as with a correction.
        if (beforeRegistration && http.User.Position() != Positions.AdmissionsManager)
        {
            var data = Data(application);
            data["reason"] = application.CancelReason!;
            await notifier.ToPositionsAsync(
                [Positions.AdmissionsManager], NotificationType.ApplicationCancelled, data, Link(application), http.User.UserId(),
                application.StudentId);
        }

        if (application.AgentId is { } agentId)
        {
            await notifier.ToAgentAsync(agentId, NotificationType.ApplicationStageChanged, Data(application), $"/portal/applications/{id}");
        }

        return TypedResults.Ok(await ApplicationViews.DetailAsync(db, application, http.User));
    }

    private static ProblemHttpResult? MayNotChange(HttpContext http, StudentApplication application)
    {
        if (application.IsClosed)
        {
            return Problems.Conflict("application_closed", "A rejected or cancelled application can't be changed.");
        }

        if (application.IsRegistered)
        {
            return http.User.Can(Permissions.EditRegistered)
                ? null
                : Problems.Forbidden("deputy_only", "After registration only the deputy or the CEO can change or cancel it.");
        }

        return http.User.Can(Permissions.ProcessAdmissions)
            ? null
            : Problems.Forbidden("admissions_only", "Only admissions change applications.");
    }

    private static ProblemHttpResult Changed() =>
        Problems.Conflict("application_changed", "Someone just changed this application. Reload and try again.");

    public static Dictionary<string, string> Data(StudentApplication a) => new()
    {
        ["code"] = a.Code,
        ["student"] = a.Student.FullName,
        ["university"] = a.University.Name,
        ["stage"] = a.Stage.ToString(),
    };

    public static string Link(StudentApplication a) => $"/applications/{a.Id}";
}
