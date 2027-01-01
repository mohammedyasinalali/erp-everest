using Everest.Api.Applications;
using Everest.Api.Audit;
using Everest.Api.Auth;
using Everest.Api.Common;
using Everest.Api.Files;
using Everest.Api.Agents;
using Everest.Api.Notifications;
using Everest.Domain.Applications;
using Everest.Domain.Common;
using Everest.Domain.Notifications;
using Everest.Domain.Students;
using Everest.Domain.Universities;
using Everest.Infrastructure.Files;
using Everest.Infrastructure.Identity;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Everest.Api.Students;

/// <summary>Staff screens for students, their enrollments, installment plans and commissions.</summary>
internal static class StudentEndpoints
{
    public static void MapStudentEndpoints(this IEndpointRouteBuilder api)
    {
        var students = api.MapGroup("/students").WithTags("Students").RequireAuthorization(Policies.Staff)
            .AddEndpointFilter(MarketScope.Filter(MarketScope.OfStudent));
        students.MapGet("/", ListAsync);
        students.MapGet("/summary", SummaryAsync);
        students.MapGet("/{id:guid}", GetAsync).AuditView("Student");
        // Who opens a student's file and who changes one is decided in the handlers (R01-02, R11-02).
        students.MapPost("/", CreateAsync).InHandover(Permissions.EditStudents, Permissions.ManageLeads);
        students.MapPut("/{id:guid}", UpdateAsync).InHandover(Permissions.EditStudents);
        // Removing a student record that has nothing on it is a correction before registration: admissions (R01-04).
        students.MapDelete("/{id:guid}", DeleteAsync).RequireAuthorization(Policies.For(Permissions.ProcessAdmissions));
        students.MapPut("/{id:guid}/responsible", SetResponsibleAsync).RequireAuthorization(Policies.For(Permissions.AssignStudents));
        students.MapPost("/{id:guid}/enrollments", AddEnrollmentAsync).RequireAuthorization(Policies.For(Permissions.ManageEnrollments));

        var enrollments = api.MapGroup("/enrollments").WithTags("Students").RequireAuthorization(Policies.Staff)
            .AddEndpointFilter(MarketScope.Filter(MarketScope.OfEnrollment));
        // A registration is changed or removed by the deputy and the CEO only (R01-04). A cancelled one is kept as it
        // was: nothing on it changes, except that a share not paid yet can still be taken away.
        enrollments.MapPut("/{id:guid}", UpdateEnrollmentAsync).RequireAuthorization(Policies.For(Permissions.EditRegistered))
            .AddEndpointFilter(LiveRegistrations.Standing);
        enrollments.MapDelete("/{id:guid}", DeleteEnrollmentAsync).RequireAuthorization(Policies.For(Permissions.EditRegistered))
            .AddEndpointFilter(LiveRegistrations.Standing);
        enrollments.MapPost("/{id:guid}/cancel", CancelEnrollmentAsync).RequireAuthorization(Policies.For(Permissions.EditRegistered))
            .AddEndpointFilter(LiveRegistrations.Standing);
        enrollments.MapPut("/{id:guid}/commission", SetCommissionAsync)
            .InHandover(Permissions.ReviewCommissions, Permissions.ManageAgents);
        enrollments.MapPost("/{id:guid}/commission/approve", ApproveCommissionAsync)
            .RequireAuthorization(Policies.For(Permissions.ManageCommissions)).AddEndpointFilter(LiveRegistrations.Standing);
        enrollments.MapPost("/{id:guid}/installments", AddInstallmentAsync)
            .RequireAuthorization(Policies.For(Permissions.ManageEnrollments)).AddEndpointFilter(LiveRegistrations.Standing);

        var installments = api.MapGroup("/installments").WithTags("Students").RequireAuthorization(Policies.Staff)
            .AddEndpointFilter(MarketScope.Filter(MarketScope.OfInstallment))
            .AddEndpointFilter(LiveRegistrations.StandingInstallment);
        installments.MapPut("/{id:guid}", ChangeInstallmentAsync).RequireAuthorization(Policies.For(Permissions.ManageEnrollments));
        installments.MapDelete("/{id:guid}", DeleteInstallmentAsync).RequireAuthorization(Policies.For(Permissions.ManageEnrollments));
        installments.MapPost("/{id:guid}/payment", RecordPaymentAsync).DisableAntiforgery()
            .RequireAuthorization(Policies.For(Permissions.ManageEnrollments));

        var universities = api.MapGroup("/universities").WithTags("Universities").RequireAuthorization(Policies.Staff);
        universities.MapGet("/", UniversitiesAsync);
        // Universities are the catalog's, with the protection days a source dispute is judged by (R03-03).
        universities.MapPost("/", CreateUniversityAsync).RequireAuthorization(Policies.For(Permissions.ManagePrograms));
        universities.MapPut("/{id:guid}", UpdateUniversityAsync).RequireAuthorization(Policies.For(Permissions.ManagePrograms));
    }

    // ---- Students ----

    private static async Task<Ok<List<StudentListItem>>> ListAsync(
        HttpContext http,
        EverestDbContext db,
        CompanyClock clock,
        StudentListFilter filter = StudentListFilter.All,
        string? search = null,
        Guid? agentId = null) =>
        TypedResults.Ok(await RowsAsync(db, MarketScope.For(http.User), clock.Today, filter, search, agentId));

    /// <summary>The students this user sees, filtered: the list on screen and its export.</summary>
    public static async Task<List<StudentListItem>> RowsAsync(
        EverestDbContext db, MarketScope scope, DateOnly today, StudentListFilter filter, string? search, Guid? agentId = null)
    {
        var missing = AgentQueries.MissingReceipt(today);
        var query = scope.Students(db.Students);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = StudentViews.LikePattern(search);
            query = query.Where(s =>
                EF.Functions.ILike(s.FullName, pattern)
                || EF.Functions.ILike(s.Code, pattern)
                || EF.Functions.ILike(s.LegacyCode!, pattern)
                || EF.Functions.ILike(s.PassportNumber!, pattern)
                || EF.Functions.ILike(s.Phone!, pattern)
                || EF.Functions.ILike(s.Email!, pattern));
        }

        if (agentId is { } agent)
        {
            query = query.Where(s => s.AgentId == agent);
        }

        query = filter switch
        {
            StudentListFilter.Direct => query.Where(s => s.AgentId == null),
            StudentListFilter.MissingReceipts => query.Where(s =>
                db.Installments.Where(i => i.Enrollment.StudentId == s.Id).Any(missing)),
            StudentListFilter.PendingReview => query.Where(s =>
                db.PaymentReceipts.Any(r => r.Status == ReceiptStatus.Pending && r.Installment.Enrollment.StudentId == s.Id)),
            _ => query,
        };

        var rows = await query
            .OrderBy(s => s.FullName)
            .Select(s => new
            {
                s.Id,
                s.Code,
                s.FullName,
                s.Nationality,
                s.Phone,
                Agent = s.Agent == null ? null : new NamedRef(s.Agent.Id, s.Agent.FullName),
                // A cancelled registration is on the student's page only: not a university of theirs here, nor installments.
                Universities = db.Enrollments.Live().Where(e => e.StudentId == s.Id)
                    .OrderByDescending(e => e.EnrolledOn).Select(e => e.University.Name).ToList(),
                Installments = db.Installments.Live().Count(i => i.Enrollment.StudentId == s.Id),
                Missing = db.Installments.Where(i => i.Enrollment.StudentId == s.Id).Count(missing),
                Pending = db.PaymentReceipts.Count(r =>
                    r.Status == ReceiptStatus.Pending && r.Installment.Enrollment.StudentId == s.Id),
                NextDue = db.Installments.Live()
                    .Where(i => i.Enrollment.StudentId == s.Id
                                && !i.Receipts.Any(r => r.Status == ReceiptStatus.Pending || r.Status == ReceiptStatus.Confirmed))
                    .Min(i => (DateOnly?)i.DueOn),
                s.Degree,
                Papers = db.StudentFiles.Where(f => f.StudentId == s.Id).Select(f => f.Kind).ToList(),
            })
            .ToListAsync();

        var items = rows.Select(r => new StudentListItem(
            r.Id, r.Code, r.FullName, r.Nationality, r.Phone, r.Agent, r.Universities, r.Installments, r.Missing, r.Pending, r.NextDue,
            r.Degree is { } degree ? StudentPapers.Missing(degree, r.Papers).Count : 0));
        return (filter == StudentListFilter.MissingPapers ? items.Where(i => i.MissingPapers > 0) : items).ToList();
    }

    private static async Task<Ok<StudentsSummary>> SummaryAsync(HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        var missing = AgentQueries.MissingReceipt(clock.Today);
        var scope = MarketScope.For(http.User);
        var students = scope.Students(db.Students);
        var installments = scope.Installments(db.Installments, db);
        return TypedResults.Ok(new StudentsSummary(
            await students.CountAsync(),
            await students.CountAsync(s => s.AgentId == null),
            await installments.Where(missing).Select(i => i.Enrollment.StudentId).Distinct().CountAsync(),
            // For whoever reviews them (R11-02).
            http.User.Can(Permissions.ManageEnrollments)
                ? await installments.SelectMany(i => i.Receipts).CountAsync(r => r.Status == ReceiptStatus.Pending)
                : 0));
    }

    private static async Task<Results<Ok<StudentProfile>, NotFound>> GetAsync(
        Guid id, HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        var student = await db.Students.AsNoTracking().Include(s => s.Agent).SingleOrDefaultAsync(s => s.Id == id);
        return student is null
            ? TypedResults.NotFound()
            : TypedResults.Ok(await StudentViews.ProfileAsync(db, student, clock.Today, http.User));
    }

    /// <summary>One person, one file: a passport already on file from the same country is refused (R01-01).</summary>
    private static async Task<Results<Created<StudentProfile>, ValidationProblem, ProblemHttpResult>> CreateAsync(
        SaveStudentRequest request, HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        if (!StudentRecords.StaffMayOpenFile(http.User))
        {
            return Problems.Forbidden("student_create_not_allowed", "A student's file is opened by admissions, the managers or sales.");
        }

        if (StudentRecords.PassportMissing(request.PassportNumber, request.PassportCountry) is { } missing)
        {
            return missing;
        }

        var scope = MarketScope.For(http.User);
        var agent = request.AgentId is { } agentId ? await scope.Agents(db.Agents).SingleOrDefaultAsync(a => a.Id == agentId) : null;
        if (request.AgentId is not null && agent is null)
        {
            return Problems.Validation("agentId", "Agent not found.");
        }

        if (await StudentRecords.FindDuplicateAsync(db, http.User, request.PassportNumber, request.PassportCountry, null) is { } duplicate)
        {
            return duplicate;
        }

        // A market manager's students are those of their market's agents (R11-04); direct ones belong to sales.
        if (agent is null && http.User.Position() == Positions.MarketManager && !http.User.Can(Permissions.SeeDirectStudents))
        {
            return Problems.Validation("agentId", "Pick one of your market's agents.");
        }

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

        // Whoever opens a file they couldn't change afterwards, or a direct student's they wouldn't see (a sales
        // consultant), is responsible for the student.
        if (!http.User.Can(Permissions.EditStudents) || (agent is null && !scope.SeesDirectStudents))
        {
            student.SetResponsible(http.User.UserId(), http.User.UserId(), clock.Now);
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

        return TypedResults.Created($"/api/students/{student.Id}", await StudentViews.ProfileAsync(db, student, clock.Today, http.User));
    }

    private static async Task<Results<Ok<StudentProfile>, NotFound, ValidationProblem, ProblemHttpResult>> UpdateAsync(
        Guid id, SaveStudentRequest request, HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        var student = await db.Students.Include(s => s.Agent).SingleOrDefaultAsync(s => s.Id == id);
        if (student is null)
        {
            return TypedResults.NotFound();
        }

        if (!StudentRecords.StaffMayEdit(http.User, student))
        {
            return Problems.Forbidden("student_edit_not_allowed",
                "A student's details are changed by admissions, the managers or the employee responsible for them.");
        }

        // R01-01: a passport on file is changed by admissions after checking it; the old one stays in the activity log.
        if (student.ChangesPassport(request.PassportNumber, request.PassportCountry) && !http.User.Can(Permissions.ChangePassport))
        {
            return StudentRecords.PassportChangeNeedsReview();
        }

        if (await StudentRecords.FindDuplicateAsync(db, http.User, request.PassportNumber, request.PassportCountry, id) is { } duplicate)
        {
            return duplicate;
        }

        if (request.AgentId != student.AgentId)
        {
            if (!StudentRecords.StaffMayMoveAgent(http.User, student, await StudentRecords.HasAppliedAsync(db, id)))
            {
                return Problems.Forbidden("agent_move_needs_management",
                    "Once a student has applied, only the deputy or the CEO gives them to another agent.");
            }

            var scope = MarketScope.For(http.User);
            var agent = request.AgentId is { } agentId ? await scope.Agents(db.Agents).SingleOrDefaultAsync(a => a.Id == agentId) : null;
            if (request.AgentId is not null && agent is null)
            {
                return Problems.Validation("agentId", "Agent not found.");
            }

            // Taking the agent off makes the student a direct one: not by someone who would stop seeing them.
            if (agent is null && !scope.SeesDirectStudents && student.ResponsibleId != http.User.UserId())
            {
                return Problems.Validation("agentId", "Pick one of your market's agents.");
            }

            // Commissions already recorded stay with the agent they were recorded for.
            student.AssignAgent(agent);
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

        return TypedResults.Ok(await StudentViews.ProfileAsync(db, student, clock.Today, http.User));
    }

    /// <summary>Gives the student to an employee, or to nobody; everyone who had them stays on record.</summary>
    private static async Task<Results<NoContent, NotFound, ValidationProblem>> SetResponsibleAsync(
        Guid id, SetResponsibleRequest request, HttpContext http, EverestDbContext db, CompanyClock clock, Notifier notifier)
    {
        var student = await db.Students.Include(s => s.Responsibles).SingleOrDefaultAsync(s => s.Id == id);
        if (student is null)
        {
            return TypedResults.NotFound();
        }

        if (request.UserId == student.ResponsibleId)
        {
            return TypedResults.NoContent();
        }

        if (request.UserId is { } userId && !await AgentEndpoints.IsOwnerCandidateAsync(db, userId))
        {
            return Problems.Validation("userId", "Pick an active company employee.");
        }

        student.SetResponsible(request.UserId, http.User.UserId(), clock.Now);
        await db.SaveChangesAsync();
        if (request.UserId is { } to && to != http.User.UserId())
        {
            await notifier.ToUsersAsync([to], NotificationType.StudentAssigned, new()
            {
                ["student"] = student.FullName,
                ["by"] = http.User.FindFirst(EverestClaims.FullName)?.Value ?? "",
            }, $"/students/{id}");
        }

        return TypedResults.NoContent();
    }

    private static async Task<Results<NoContent, NotFound, ProblemHttpResult>> DeleteAsync(Guid id, EverestDbContext db)
    {
        var student = await db.Students.SingleOrDefaultAsync(s => s.Id == id);
        if (student is null)
        {
            return TypedResults.NotFound();
        }

        if (await db.Applications.AnyAsync(a => a.StudentId == id))
        {
            return Problems.Conflict("has_applications", "A student with applications is kept; cancel the applications instead.");
        }

        if (await db.StudentFiles.AnyAsync(f => f.StudentId == id))
        {
            return Problems.Conflict("has_files", "A student with papers on file is kept.");
        }

        if (await db.Enrollments.AnyAsync(e => e.StudentId == id))
        {
            return Problems.Conflict("has_enrollments", "Remove the student's enrollments first.");
        }

        if (await db.StudentServices.AnyAsync(x => x.StudentId == id) || await db.DocumentCustody.AnyAsync(d => d.StudentId == id))
        {
            return Problems.Conflict("has_services", "A student with services or documents on record is kept.");
        }

        db.Students.Remove(student);
        await db.SaveChangesAsync();
        return TypedResults.NoContent();
    }

    // ---- Enrollments ----

    private static async Task<Results<Created<EnrollmentView>, NotFound, ValidationProblem>> AddEnrollmentAsync(
        Guid id, CreateEnrollmentRequest request, HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        var student = await db.Students.Include(s => s.Agent).SingleOrDefaultAsync(s => s.Id == id);
        if (student is null)
        {
            return TypedResults.NotFound();
        }

        var university = await db.Universities.SingleOrDefaultAsync(u => u.Id == request.UniversityId);
        if (university is null)
        {
            return Problems.Validation("universityId", "University not found.");
        }

        if (request.Installments is { Count: > 60 })
        {
            return Problems.Validation("installments", "At most 60 installments.");
        }

        if (await HandRegistrations.DateProblemAsync(db, request.EnrolledOn) is { } dated)
        {
            return dated;
        }

        var enrollment = new Enrollment(student, university, request.EnrolledOn, request.Program);
        try
        {
            foreach (var i in request.Installments ?? [])
            {
                enrollment.AddInstallment(new Money(i.Amount, i.Currency), i.DueOn);
            }

            if (request.Commission is { } commission)
            {
                if (student.Agent is not null && !Commissions.AgentShares.CanEnter(http.User, student.Agent))
                {
                    return Problems.Validation("commission", "The agent's account owner enters the agent's share.");
                }

                var share = PositiveMoney(commission);
                // A student without an agent is refused by the registration itself: nobody is owed a share.
                var agreed = student.AgentId is { } agentId
                    ? (await Agents.AgentRates.AgreedAsync(
                        db, [new Agents.ShareFacts(enrollment.Id, agentId, university.Id, request.Program, request.EnrolledOn)]))
                        .GetValueOrDefault(enrollment.Id)
                    : null;
                if (Agents.AgentRates.NeedsReason(share, agreed, request.CommissionReason))
                {
                    return Problems.Validation("commissionReason", Agents.AgentRates.ReasonMessage);
                }

                Agents.AgentRates.Keep(
                    enrollment.EnterShare(student.AgentId, share, http.User.UserId(), clock.Now), agreed, request.CommissionReason);
            }
        }
        catch (DomainException ex)
        {
            return Problems.Validation("enrollment", ex);
        }

        db.Enrollments.Add(enrollment);
        await db.SaveChangesAsync();
        return TypedResults.Created($"/api/students/{id}", await ViewAsync(db, enrollment.Id, clock.Today));
    }

    private static async Task<Results<Ok<EnrollmentView>, NotFound, ValidationProblem, ProblemHttpResult>> UpdateEnrollmentAsync(
        Guid id, UpdateEnrollmentRequest request, EverestDbContext db, CompanyClock clock)
    {
        var enrollment = await db.Enrollments.SingleOrDefaultAsync(e => e.Id == id);
        if (enrollment is null)
        {
            return TypedResults.NotFound();
        }

        // A registration made from an application follows it: its university and program change there, where the
        // route and Everest's commission are kept in step with them (R04-01). Here only its date is corrected.
        var program = string.IsNullOrWhiteSpace(request.Program) ? null : request.Program.Trim();
        var fromApplication = await db.Applications.AnyAsync(a => a.EnrollmentId == id);
        if ((request.UniversityId != enrollment.UniversityId || program != enrollment.Program) && fromApplication)
        {
            return Problems.Conflict("from_application",
                "This registration came from an application; change its university or program there.");
        }

        // Entered by hand it is an old registration, and stays one when its date is corrected (R01-02).
        if (!fromApplication && request.EnrolledOn != enrollment.EnrolledOn
            && await HandRegistrations.DateProblemAsync(db, request.EnrolledOn) is { } dated)
        {
            return dated;
        }

        var university = await db.Universities.SingleOrDefaultAsync(u => u.Id == request.UniversityId);
        if (university is null)
        {
            return Problems.Validation("universityId", "University not found.");
        }

        enrollment.Update(university, request.EnrolledOn, request.Program);
        await db.SaveChangesAsync();
        return TypedResults.Ok(await ViewAsync(db, id, clock.Today));
    }

    private static async Task<Results<NoContent, NotFound, ProblemHttpResult>> DeleteEnrollmentAsync(
        Guid id, HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        var enrollment = await db.Enrollments.WithDetails().SingleOrDefaultAsync(e => e.Id == id);
        if (enrollment is null)
        {
            return TypedResults.NotFound();
        }

        // A registration made from an application is cancelled on the application, which keeps its history (R01-04).
        if (await db.Applications.AnyAsync(a => a.EnrollmentId == id))
        {
            return Problems.Conflict("from_application", "This registration came from an application; cancel it there.");
        }

        if (await db.InstallmentFundings.AnyAsync(f => f.EnrollmentId == id))
        {
            return Problems.Conflict("installment_funded", "Remove the installments' splits first.");
        }

        if (!enrollment.CanBeDeleted)
        {
            return Problems.Conflict("enrollment_in_use", "Enrollments with receipts or a paid commission can't be deleted.");
        }

        await Commissions.AgentDebts.WithdrawAsync(db, enrollment.Commission, http.User.UserId(), clock.Now);
        db.Enrollments.Remove(enrollment);
        await db.SaveChangesAsync();
        return TypedResults.NoContent();
    }

    /// <summary>
    /// The documented cancellation of a registration added by hand (R01-04): the deputy or the CEO, with a reason. It is
    /// kept with everything on it and counts nowhere from here on, like one whose application was cancelled.
    /// </summary>
    private static async Task<Results<Ok<EnrollmentView>, NotFound, ValidationProblem, ProblemHttpResult>> CancelEnrollmentAsync(
        Guid id, CancelEnrollmentRequest request, HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        var enrollment = await db.Enrollments.SingleOrDefaultAsync(e => e.Id == id);
        if (enrollment is null)
        {
            return TypedResults.NotFound();
        }

        // One made from an application is cancelled there, where its route and Everest's commission are settled with it.
        if (await db.Applications.AnyAsync(a => a.EnrollmentId == id))
        {
            return Problems.Conflict("from_application", "This registration came from an application; cancel it there.");
        }

        // What a receipt under review says about a payment is settled before the registration is closed for good.
        if (await db.PaymentReceipts.AnyAsync(r => r.Status == ReceiptStatus.Pending && r.Installment.EnrollmentId == id))
        {
            return Problems.Conflict("receipt_pending",
                "A payment receipt on this registration is waiting for review. Confirm or reject it first.");
        }

        try
        {
            enrollment.Cancel(request.Reason, http.User.UserId(), clock.Now);
        }
        catch (DomainException ex)
        {
            return Problems.Validation("reason", ex);
        }

        await db.SaveChangesAsync();
        return TypedResults.Ok(await ViewAsync(db, id, clock.Today));
    }

    /// <summary>The agent's account owner enters, corrects or removes the agent's share (R05-01).</summary>
    private static async Task<Results<Ok<EnrollmentView>, NotFound, ValidationProblem, ProblemHttpResult>> SetCommissionAsync(
        Guid id, SetCommissionRequest request, HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        var enrollment = await db.Enrollments.Include(e => e.Commission).SingleOrDefaultAsync(e => e.Id == id);
        if (enrollment is null)
        {
            return TypedResults.NotFound();
        }

        // The agent the registration came through, who isn't always the student's: a settled dispute may have given
        // the application to another (R03-03). A share already recorded stays with its agent.
        var agentId = enrollment.Commission?.AgentId ?? await Commissions.AgentShares.SourceAsync(db, id);
        var agent = agentId is { } a ? await db.Agents.SingleOrDefaultAsync(x => x.Id == a) : null;
        // A registration nobody brought is refused below: nobody is owed a commission.
        if (agent is not null && !Commissions.AgentShares.CanEnter(http.User, agent))
        {
            return Problems.Forbidden("agent_owner_only", "The agent's account owner enters the agent's share.");
        }

        if (enrollment.IsCancelled && request.Amount is not null)
        {
            return LiveRegistrations.Kept();
        }

        try
        {
            if (request.Amount is { } amount)
            {
                var share = PositiveMoney(amount);
                var everest = await Commissions.AgentShares.EverestAsync(db, [id]);
                if (Commissions.AgentShares.Refusal(share, everest.GetValueOrDefault(id)) is { } refusal)
                {
                    return Problems.Validation(refusal.Field, refusal.Message);
                }

                var agreed = (await Agents.AgentRates.AgreedAsync(db, [id])).GetValueOrDefault(id);
                if (Agents.AgentRates.NeedsReason(share, agreed, request.Reason))
                {
                    return Problems.Validation("reason", Agents.AgentRates.ReasonMessage);
                }

                await Commissions.AgentDebts.WithdrawAsync(db, enrollment.Commission, http.User.UserId(), clock.Now);
                Agents.AgentRates.Keep(enrollment.EnterShare(agentId, share, http.User.UserId(), clock.Now), agreed, request.Reason);
            }
            else
            {
                await Commissions.AgentDebts.WithdrawAsync(db, enrollment.Commission, http.User.UserId(), clock.Now);
                enrollment.ClearCommission();
            }

            await db.SaveChangesAsync();
        }
        catch (DomainException ex)
        {
            return Problems.Validation("amount", ex);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Problems.Validation("amount", "The commission was just paid or changed. Reload and try again.");
        }

        return TypedResults.Ok(await ViewAsync(db, id, clock.Today));
    }

    /// <summary>Accounting approves the share someone else entered. Owed now, or once the student certificate is in.</summary>
    private static async Task<Results<Ok<EnrollmentView>, NotFound, ValidationProblem, ProblemHttpResult>> ApproveCommissionAsync(
        Guid id, HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        var enrollment = await db.Enrollments.Include(e => e.Commission).SingleOrDefaultAsync(e => e.Id == id);
        if (enrollment?.Commission is not { } commission)
        {
            return TypedResults.NotFound();
        }

        if (await Disputes.DisputeEndpoints.DisputedEnrollments(db).AnyAsync(e => e == id))
        {
            return Problems.Conflict("source_disputed",
                "Another source claims this registration. The commission waits until the dispute is settled.");
        }

        var everest = (await Commissions.AgentShares.EverestAsync(db, [id])).GetValueOrDefault(id);
        if (everest is null && await Commissions.AgentShares.NoCapProblemAsync(db, http.User, id) is { } noCap)
        {
            return noCap;
        }

        if (Commissions.AgentShares.Refusal(commission.Amount, everest) is { } refusal)
        {
            return Problems.Validation(refusal.Field, refusal.Message);
        }

        try
        {
            // A registration made through an application is owed only once the student certificate is in.
            var awaitingCertificate = await db.Applications.AnyAsync(a =>
                a.EnrollmentId == id && a.Stage != ApplicationStage.Completed);
            commission.Approve(http.User.UserId(), clock.Now, awaitingCertificate);
            await Commissions.AgentDebts.OpenAsync(db, [commission], clock.Today, http.User.UserId());
            await db.SaveChangesAsync();
        }
        catch (DomainException ex)
        {
            return Problems.Validation("amount", ex);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Problems.Validation("amount", "The commission was just changed. Reload and try again.");
        }

        return TypedResults.Ok(await ViewAsync(db, id, clock.Today));
    }

    // ---- Installments ----

    private static async Task<Results<Created<EnrollmentView>, NotFound, ValidationProblem>> AddInstallmentAsync(
        Guid id, InstallmentInput request, EverestDbContext db, CompanyClock clock)
    {
        var enrollment = await db.Enrollments.Include(e => e.Installments).SingleOrDefaultAsync(e => e.Id == id);
        if (enrollment is null)
        {
            return TypedResults.NotFound();
        }

        try
        {
            enrollment.AddInstallment(new Money(request.Amount, request.Currency), request.DueOn);
        }
        catch (DomainException ex)
        {
            return Problems.Validation("amount", ex);
        }

        await db.SaveChangesAsync();
        return TypedResults.Created($"/api/enrollments/{id}", await ViewAsync(db, id, clock.Today));
    }

    private static async Task<Results<Ok<EnrollmentView>, NotFound, ValidationProblem>> ChangeInstallmentAsync(
        Guid id, InstallmentInput request, EverestDbContext db, CompanyClock clock)
    {
        var enrollment = await EnrollmentOfInstallmentAsync(db, id);
        if (enrollment is null)
        {
            return TypedResults.NotFound();
        }

        // A split installment keeps its currency and covers at least its parts (R02-04).
        if (await db.InstallmentFundings.AsNoTracking().SingleOrDefaultAsync(f => f.InstallmentId == id) is { } funding
            && (funding.Currency != request.Currency || funding.StudentShare + funding.Cashback + funding.Advance > request.Amount))
        {
            return Problems.Validation(
                funding.Currency != request.Currency ? "currency" : "amount",
                "The installment's split needs its currency and at least the parts it already has.");
        }

        try
        {
            enrollment.ChangeInstallment(
                enrollment.Installments.Single(i => i.Id == id), new Money(request.Amount, request.Currency), request.DueOn);
        }
        catch (DomainException ex)
        {
            return Problems.Validation("installment", ex);
        }

        await db.SaveChangesAsync();
        return TypedResults.Ok(await ViewAsync(db, enrollment.Id, clock.Today));
    }

    private static async Task<Results<Ok<EnrollmentView>, NotFound, ProblemHttpResult>> DeleteInstallmentAsync(
        Guid id, EverestDbContext db, CompanyClock clock)
    {
        var enrollment = await EnrollmentOfInstallmentAsync(db, id);
        if (enrollment is null)
        {
            return TypedResults.NotFound();
        }

        if (await db.InstallmentFundings.AnyAsync(f => f.InstallmentId == id))
        {
            return Problems.Conflict("installment_funded", "Remove the installment's split first.");
        }

        try
        {
            enrollment.RemoveInstallment(enrollment.Installments.Single(i => i.Id == id));
        }
        catch (DomainException)
        {
            return Problems.Conflict("installment_has_receipts", "An installment with receipts can't be removed.");
        }

        await db.SaveChangesAsync();
        return TypedResults.Ok(await ViewAsync(db, enrollment.Id, clock.Today));
    }

    /// <summary>
    /// Staff record a payment with its bank receipt themselves (a direct student, or a receipt that
    /// arrived by other means). It is confirmed at once.
    /// </summary>
    private static async Task<Results<Ok<EnrollmentView>, NotFound, ValidationProblem, ProblemHttpResult>> RecordPaymentAsync(
        Guid id,
        [FromForm] DateOnly paidOn,
        [FromForm] decimal amount,
        [FromForm] Currency currency,
        IFormFile? file,
        HttpContext http,
        EverestDbContext db,
        IFileStorage storage,
        CompanyClock clock,
        Notifier notifier)
    {
        var installment = await db.Installments.WithDetails().SingleOrDefaultAsync(i => i.Id == id);
        if (installment is null)
        {
            return TypedResults.NotFound();
        }

        if (installment.HasLiveReceipt)
        {
            return Problems.Conflict("receipt_exists", "This installment already has a receipt waiting for review or confirmed.");
        }

        if (paidOn > clock.Today)
        {
            return Problems.Validation("paidOn", "The payment date can't be in the future.");
        }

        Money amountPaid;
        try
        {
            amountPaid = PositiveMoney(new MoneyDto(amount, currency));
        }
        catch (DomainException ex)
        {
            return Problems.Validation("amount", ex);
        }

        var stored = await FileUploads.SaveAsync(file, $"receipts/student-{installment.Enrollment.StudentId}", storage);
        if (stored.Error is { } error)
        {
            return Problems.Validation("file", error);
        }

        installment.RecordPayment(paidOn, amountPaid, stored.File!, http.User.UserId(), clock.Now);
        await db.CreditFirstPaymentAsync(installment.Enrollment, clock.Now);
        await Commissions.CommissionHooks.PaymentConfirmedAsync(db, installment.EnrollmentId, clock.Today);
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException
                                           {
                                               ConstraintName: "ux_payment_receipts_one_live_per_installment",
                                           })
        {
            await storage.DeleteAsync(stored.File!.StorageKey);
            return Problems.Conflict("receipt_exists", "This installment already has a receipt waiting for review or confirmed.");
        }
        catch
        {
            await storage.DeleteAsync(stored.File!.StorageKey);
            throw;
        }

        // The agent sees the installment as paid in their portal; let them know.
        if (installment.Enrollment.Student.AgentId is { } agentId)
        {
            await notifier.ToAgentAsync(agentId, NotificationType.ReceiptConfirmed, new()
            {
                ["student"] = installment.Enrollment.Student.FullName,
                ["amount"] = Notifier.Amount(amountPaid.Amount),
                ["currency"] = amountPaid.Currency.ToString(),
            }, "/portal/installments");
        }

        return TypedResults.Ok(await ViewAsync(db, installment.EnrollmentId, clock.Today));
    }

    // ---- Universities ----

    private static async Task<Ok<List<UniversityRow>>> UniversitiesAsync(EverestDbContext db) =>
        TypedResults.Ok(await db.Universities
            .OrderBy(u => u.Name)
            .Select(u => new UniversityRow(
                u.Id, u.Name, u.Country, u.City,
                db.Enrollments.Live().Where(e => e.UniversityId == u.Id).Select(e => e.StudentId).Distinct().Count(),
                u.LogoFileId != null,
                u.ProtectionDays))
            .ToListAsync());

    private static async Task<Results<Created<UniversityRow>, ValidationProblem, ProblemHttpResult>> CreateUniversityAsync(
        SaveUniversityRequest request, EverestDbContext db)
    {
        var university = new University(request.Name, request.Country, request.City);
        try
        {
            university.SetProtection(request.ProtectionDays);
        }
        catch (DomainException ex)
        {
            return Problems.Validation("protectionDays", ex);
        }

        db.Universities.Add(university);
        if (await SaveUniqueNameAsync(db) is { } conflict)
        {
            return conflict;
        }

        return TypedResults.Created("/api/universities",
            new UniversityRow(university.Id, university.Name, university.Country, university.City, 0, false, university.ProtectionDays));
    }

    private static async Task<Results<Ok<UniversityRow>, NotFound, ValidationProblem, ProblemHttpResult>> UpdateUniversityAsync(
        Guid id, SaveUniversityRequest request, EverestDbContext db)
    {
        var university = await db.Universities.SingleOrDefaultAsync(u => u.Id == id);
        if (university is null)
        {
            return TypedResults.NotFound();
        }

        university.Update(request.Name, request.Country, request.City);
        try
        {
            university.SetProtection(request.ProtectionDays);
        }
        catch (DomainException ex)
        {
            return Problems.Validation("protectionDays", ex);
        }

        if (await SaveUniqueNameAsync(db) is { } conflict)
        {
            return conflict;
        }

        var students = await db.Enrollments.Live().Where(e => e.UniversityId == id).Select(e => e.StudentId).Distinct().CountAsync();
        return TypedResults.Ok(new UniversityRow(
            university.Id, university.Name, university.Country, university.City, students, university.LogoFileId is not null,
            university.ProtectionDays));
    }

    private static async Task<ProblemHttpResult?> SaveUniqueNameAsync(EverestDbContext db)
    {
        try
        {
            await db.SaveChangesAsync();
            return null;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return Problems.Conflict("duplicate_name", "A university with this name already exists.");
        }
    }

    // ---- Helpers ----

    private static Money PositiveMoney(MoneyDto money)
    {
        if (money.Amount <= 0)
        {
            throw new DomainException("Amount must be greater than zero.");
        }

        return new Money(money.Amount, money.Currency);
    }

    private static Task<Enrollment?> EnrollmentOfInstallmentAsync(EverestDbContext db, Guid installmentId) =>
        db.Enrollments
            .Include(e => e.Installments).ThenInclude(i => i.Receipts)
            .AsSplitQuery()
            .SingleOrDefaultAsync(e => e.Installments.Any(i => i.Id == installmentId));

    private static async Task<EnrollmentView> ViewAsync(EverestDbContext db, Guid enrollmentId, DateOnly today)
    {
        var enrollment = await db.Enrollments.AsNoTracking().WithDetails().SingleAsync(e => e.Id == enrollmentId);
        var cancelledBy = (await AgentEndpoints.OwnerNamesAsync(db, [enrollment.CancelledById])).Values.SingleOrDefault();
        return StudentViews.ToView(
            enrollment, today, (await StudentViews.FromApplicationsAsync(db, [enrollmentId])).Count > 0, cancelledBy);
    }
}
