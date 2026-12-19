using Everest.Api.Agents;
using Everest.Api.Auth;
using Everest.Api.Common;
using Everest.Api.Students;
using Everest.Api.Tasks;
using Everest.Domain.Common;
using Everest.Domain.Students;
using Everest.Domain.Treasury;
using Everest.Infrastructure.Identity;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.StudentServices;

/// <summary>
/// Student services after the sale and the original documents held for students (owner spec R02-03). Anyone who sees
/// the student sees them; the follow-up team enters and moves them. A charged service is owed by the student in the
/// treasury; a free one is not, and its cost still lowers the student's profitability.
/// </summary>
internal static class StudentServiceEndpoints
{
    public static void MapStudentServiceEndpoints(this IEndpointRouteBuilder api)
    {
        var manage = Policies.For(Permissions.ManageServices);

        var students = api.MapGroup("/students").WithTags("Student services").RequireAuthorization(Policies.Staff)
            .AddEndpointFilter(MarketScope.Filter(MarketScope.OfStudent));
        students.MapGet("/{id:guid}/services", OfStudentAsync);
        students.MapPost("/{id:guid}/services", AddAsync).RequireAuthorization(manage);
        students.MapPost("/{id:guid}/documents", AddDocumentAsync).RequireAuthorization(manage);

        var services = api.MapGroup("/student-services").WithTags("Student services").RequireAuthorization(manage)
            .AddEndpointFilter(MarketScope.Filter(OfService));
        services.MapGet("/", WorklistAsync);
        services.MapPut("/{id:guid}", UpdateAsync);
        services.MapPost("/{id:guid}/status", MoveAsync);
        services.MapPost("/{id:guid}/cancel", CancelAsync);

        var documents = api.MapGroup("/document-custody").WithTags("Student services").RequireAuthorization(manage)
            .AddEndpointFilter(MarketScope.Filter(OfDocument));
        documents.MapPut("/{id:guid}", UpdateDocumentAsync);
        documents.MapPost("/{id:guid}/return", GiveBackAsync);
    }

    private static async Task<MarketScope.Lookup> OfService(EverestDbContext db, Guid id) =>
        MarketScope.Lookup.Of(
            await db.StudentServices.Where(s => s.Id == id)
                .Select(s => new { Portfolio = db.Students.Where(x => x.Id == s.StudentId).Select(x => x.Agent == null ? null : x.Agent.Portfolio).FirstOrDefault() })
                .ToListAsync(),
            r => r.Portfolio);

    private static async Task<MarketScope.Lookup> OfDocument(EverestDbContext db, Guid id) =>
        MarketScope.Lookup.Of(
            await db.DocumentCustody.Where(d => d.Id == id)
                .Select(d => new { Portfolio = db.Students.Where(x => x.Id == d.StudentId).Select(x => x.Agent == null ? null : x.Agent.Portfolio).FirstOrDefault() })
                .ToListAsync(),
            r => r.Portfolio);

    // ---- Reading ----

    private static async Task<Results<Ok<StudentServicesView>, NotFound>> OfStudentAsync(Guid id, EverestDbContext db, CompanyClock clock)
    {
        if (!await db.Students.AnyAsync(s => s.Id == id))
        {
            return TypedResults.NotFound();
        }

        var services = await db.StudentServices.AsNoTracking().Where(s => s.StudentId == id).OrderByDescending(s => s.CreatedAt).ToListAsync();
        var documents = await db.DocumentCustody.AsNoTracking().Where(d => d.StudentId == id).OrderByDescending(d => d.ReceivedOn).ToListAsync();
        var rows = await RowsAsync(db, clock, services);
        var live = rows.Where(r => r.Status != ServiceStatus.Cancelled).ToList();
        return TypedResults.Ok(new StudentServicesView(
            rows,
            await DocumentRowsAsync(db, clock, documents),
            Sum(live.Select(r => (r.Currency, r.Cost))),
            Sum(live.Select(r => (r.Currency, r.Price))),
            Sum(live.Select(r => (r.Currency, r.Net)))));
    }

    private static async Task<Ok<ServiceWorklist>> WorklistAsync(HttpContext http, EverestDbContext db, CompanyClock clock, bool? mine)
    {
        var visible = MarketScope.For(http.User).Students(db.Students).Select(s => s.Id);
        var me = http.User.UserId();
        var services = db.StudentServices.AsNoTracking()
            .Where(s => (s.Status == ServiceStatus.Open || s.Status == ServiceStatus.InProgress) && visible.Contains(s.StudentId));
        var documents = db.DocumentCustody.AsNoTracking().Where(d => d.ReturnedOn == null && visible.Contains(d.StudentId));
        if (mine == true)
        {
            services = services.Where(s => s.AssignedToId == me);
            documents = documents.Where(d => d.HeldById == me);
        }

        var serviceList = await services.OrderBy(s => s.DueOn == null).ThenBy(s => s.DueOn).ThenBy(s => s.CreatedAt).ToListAsync();
        var documentList = await documents.OrderBy(d => d.ReturnDue == null).ThenBy(d => d.ReturnDue).ThenBy(d => d.ReceivedOn).ToListAsync();
        return TypedResults.Ok(new ServiceWorklist(await RowsAsync(db, clock, serviceList), await DocumentRowsAsync(db, clock, documentList)));
    }

    private static async Task<List<ServiceRow>> RowsAsync(EverestDbContext db, CompanyClock clock, List<StudentService> services)
    {
        var studentIds = services.Select(s => s.StudentId).Distinct().ToList();
        var students = await db.Students.Where(s => studentIds.Contains(s.Id))
            .Select(s => new { s.Id, s.FullName }).ToDictionaryAsync(s => s.Id, s => s.FullName);
        var enrollmentIds = services.Where(s => s.EnrollmentId != null).Select(s => s.EnrollmentId!.Value).Distinct().ToList();
        var universities = await db.Enrollments.Where(e => enrollmentIds.Contains(e.Id))
            .Select(e => new { e.Id, e.University.Name }).ToDictionaryAsync(e => e.Id, e => e.Name);
        var userIds = services.Where(s => s.AssignedToId != null).Select(s => s.AssignedToId!.Value).Distinct().ToList();
        var users = await db.Users.Where(u => userIds.Contains(u.Id))
            .Select(u => new { u.Id, u.FullName }).ToDictionaryAsync(u => u.Id, u => u.FullName);
        var obligationIds = services.Where(s => s.ObligationId != null).Select(s => s.ObligationId!.Value).ToList();
        var owed = await db.Obligations.Where(o => obligationIds.Contains(o.Id))
            .Select(o => new { o.Id, Owed = o.CancelledAt == null ? o.Amount - o.Settled : 0 }).ToDictionaryAsync(o => o.Id, o => o.Owed);
        var today = clock.Today;

        return services.Select(s => new ServiceRow(
                s.Id,
                new NamedRef(s.StudentId, students.GetValueOrDefault(s.StudentId, "")),
                s.EnrollmentId,
                s.EnrollmentId is { } e ? universities.GetValueOrDefault(e) : null,
                s.Kind,
                s.Status,
                s.Description,
                s.AssignedToId is { } a ? new NamedRef(a, users.GetValueOrDefault(a, "")) : null,
                s.DueOn,
                s.DoneOn,
                s.Status is ServiceStatus.Open or ServiceStatus.InProgress && s.DueOn is { } due && due < today,
                s.Currency,
                s.Cost,
                s.Price,
                s.Net,
                s.ObligationId,
                s.ObligationId is { } o ? owed.GetValueOrDefault(o) : null,
                s.Note,
                s.CreatedAt))
            .ToList();
    }

    private static async Task<List<DocumentRow>> DocumentRowsAsync(EverestDbContext db, CompanyClock clock, List<DocumentCustody> documents)
    {
        var userIds = documents.Where(d => d.HeldById != null).Select(d => d.HeldById!.Value).Distinct().ToList();
        var users = await db.Users.Where(u => userIds.Contains(u.Id))
            .Select(u => new { u.Id, u.FullName }).ToDictionaryAsync(u => u.Id, u => u.FullName);
        var today = clock.Today;
        return documents.Select(d => new DocumentRow(
                d.Id,
                d.StudentId,
                d.Item,
                d.ReceivedOn,
                d.HeldById is { } h ? new NamedRef(h, users.GetValueOrDefault(h, "")) : null,
                d.ReturnDue,
                d.ReturnedOn,
                d.Overdue(today),
                d.Note))
            .ToList();
    }

    private static List<MoneyDto> Sum(IEnumerable<(Currency Currency, decimal Amount)> amounts) =>
        amounts.GroupBy(a => a.Currency).OrderBy(g => g.Key).Select(g => new MoneyDto(g.Sum(a => a.Amount), g.Key)).ToList();

    // ---- Services ----

    private static async Task<Results<Created<ServiceRow>, NotFound, ValidationProblem, ProblemHttpResult>> AddAsync(
        Guid id, ServiceRequest request, HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        var student = await db.Students.SingleOrDefaultAsync(s => s.Id == id);
        if (student is null)
        {
            return TypedResults.NotFound();
        }

        if (await CheckAsync(db, id, request) is { } invalid)
        {
            return invalid;
        }

        StudentService service;
        try
        {
            service = new StudentService(id, request.EnrollmentId, request.Kind, request.Description, request.AssignedToId, request.DueOn,
                request.Currency, request.Cost, request.Price, request.Note, http.User.UserId());
            db.StudentServices.Add(service);
            Charge(db, clock, service, student, http.User.UserId());
        }
        catch (DomainException ex)
        {
            return Problems.Validation("service", ex.Message);
        }

        await db.SaveChangesAsync();
        return TypedResults.Created($"/api/student-services/{service.Id}", (await RowsAsync(db, clock, [service]))[0]);
    }

    private static async Task<Results<Ok<ServiceRow>, NotFound, ValidationProblem, ProblemHttpResult>> UpdateAsync(
        Guid id, ServiceRequest request, HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        var service = await db.StudentServices.SingleOrDefaultAsync(s => s.Id == id);
        if (service is null)
        {
            return TypedResults.NotFound();
        }

        if (request.Kind != service.Kind)
        {
            return Problems.Validation("kind", "A service keeps its kind. Cancel it and enter the other one.");
        }

        if (request.EnrollmentId != service.EnrollmentId)
        {
            return Problems.Validation("enrollmentId", "A service stays on its registration. Cancel it and enter it again.");
        }

        if (await CheckAsync(db, service.StudentId, request) is { } invalid)
        {
            return invalid;
        }

        try
        {
            service.Update(request.Description, request.AssignedToId, request.DueOn, request.Currency, request.Cost, request.Price, request.Note);
            if (service.ObligationId is null)
            {
                var student = await db.Students.SingleAsync(s => s.Id == service.StudentId);
                Charge(db, clock, service, student, http.User.UserId());
            }
        }
        catch (DomainException ex)
        {
            return Problems.Validation("service", ex.Message);
        }

        return await SaveAsync(db) is { } conflict ? conflict : TypedResults.Ok((await RowsAsync(db, clock, [service]))[0]);
    }

    private static async Task<Results<Ok<ServiceRow>, NotFound, ValidationProblem, ProblemHttpResult>> MoveAsync(
        Guid id, ServiceStatusRequest request, EverestDbContext db, CompanyClock clock)
    {
        var service = await db.StudentServices.SingleOrDefaultAsync(s => s.Id == id);
        if (service is null)
        {
            return TypedResults.NotFound();
        }

        try
        {
            service.Move(request.Status, clock.Today);
        }
        catch (DomainException ex)
        {
            return Problems.Validation("status", ex.Message);
        }

        return await SaveAsync(db) is { } conflict ? conflict : TypedResults.Ok((await RowsAsync(db, clock, [service]))[0]);
    }

    /// <summary>Cancels a service entered by mistake or dropped, and what the student owes on it while nothing was paid.</summary>
    private static async Task<Results<Ok<ServiceRow>, NotFound, ValidationProblem, ProblemHttpResult>> CancelAsync(
        Guid id, CancelServiceRequest request, HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        var service = await db.StudentServices.SingleOrDefaultAsync(s => s.Id == id);
        if (service is null)
        {
            return TypedResults.NotFound();
        }

        try
        {
            if (service.ObligationId is { } owed)
            {
                var obligation = await db.Obligations.SingleAsync(o => o.Id == owed);
                if (obligation.Settled != 0)
                {
                    return Problems.Conflict("service_paid", "The student already paid towards this service. Refund it in the treasury first.");
                }

                if (obligation.CancelledAt is null)
                {
                    obligation.Cancel(http.User.UserId(), clock.Now, request.Reason);
                }
            }

            service.Cancel(request.Reason);
        }
        catch (DomainException ex)
        {
            return Problems.Validation("reason", ex.Message);
        }

        return await SaveAsync(db) is { } conflict ? conflict : TypedResults.Ok((await RowsAsync(db, clock, [service]))[0]);
    }

    /// <summary>A charged service is owed by the student, once; a free one creates no debt (R02-03).</summary>
    private static void Charge(EverestDbContext db, CompanyClock clock, StudentService service, Student student, Guid me)
    {
        if (service.IsFree)
        {
            return;
        }

        var owed = new Obligation(ObligationKind.Debt, ObligationDirection.OwedToUs, PartyKind.Student, student.Id, student.FullName,
            service.Price, service.Currency, clock.Today, null, $"Service: {service.Kind}", me);
        db.Obligations.Add(owed);
        service.Owe(owed.Id);
    }

    private static async Task<ValidationProblem?> CheckAsync(EverestDbContext db, Guid studentId, ServiceRequest request)
    {
        if (!Enum.IsDefined(request.Kind))
        {
            return Problems.Validation("kind", "Unknown service.");
        }

        if (!Enum.IsDefined(request.Currency))
        {
            return Problems.Validation("currency", "Unknown currency.");
        }

        if (request.EnrollmentId is { } e && !await db.Enrollments.AnyAsync(x => x.Id == e && x.StudentId == studentId))
        {
            return Problems.Validation("enrollmentId", "That registration isn't this student's.");
        }

        if (request.AssignedToId is { } a && !await TaskEndpoints.CompanyUsers(db).AnyAsync(u => u.Id == a))
        {
            return Problems.Validation("assignedToId", "Choose an active employee.");
        }

        return null;
    }

    // ---- Documents held ----

    private static async Task<Results<Created<DocumentRow>, NotFound, ValidationProblem>> AddDocumentAsync(
        Guid id, DocumentRequest request, EverestDbContext db, CompanyClock clock)
    {
        if (!await db.Students.AnyAsync(s => s.Id == id))
        {
            return TypedResults.NotFound();
        }

        if (await HolderProblemAsync(db, request.HeldById) is { } invalid)
        {
            return invalid;
        }

        var received = request.ReceivedOn ?? clock.Today;
        if (received > clock.Today)
        {
            return Problems.Validation("receivedOn", "It can't be received in the future.");
        }

        DocumentCustody document;
        try
        {
            document = new DocumentCustody(id, request.Item, received, request.HeldById, request.ReturnDue, request.Note);
        }
        catch (DomainException ex)
        {
            return Problems.Validation("item", ex.Message);
        }

        db.DocumentCustody.Add(document);
        await db.SaveChangesAsync();
        return TypedResults.Created($"/api/document-custody/{document.Id}", (await DocumentRowsAsync(db, clock, [document]))[0]);
    }

    private static async Task<Results<Ok<DocumentRow>, NotFound, ValidationProblem, ProblemHttpResult>> UpdateDocumentAsync(
        Guid id, DocumentRequest request, EverestDbContext db, CompanyClock clock)
    {
        var document = await db.DocumentCustody.SingleOrDefaultAsync(d => d.Id == id);
        if (document is null)
        {
            return TypedResults.NotFound();
        }

        if (await HolderProblemAsync(db, request.HeldById) is { } invalid)
        {
            return invalid;
        }

        try
        {
            document.Update(request.HeldById, request.ReturnDue, request.Note);
        }
        catch (DomainException ex)
        {
            return Problems.Validation("returnDue", ex.Message);
        }

        return await SaveAsync(db) is { } conflict ? conflict : TypedResults.Ok((await DocumentRowsAsync(db, clock, [document]))[0]);
    }

    private static async Task<Results<Ok<DocumentRow>, NotFound, ValidationProblem, ProblemHttpResult>> GiveBackAsync(
        Guid id, GiveBackRequest request, EverestDbContext db, CompanyClock clock)
    {
        var document = await db.DocumentCustody.SingleOrDefaultAsync(d => d.Id == id);
        if (document is null)
        {
            return TypedResults.NotFound();
        }

        var on = request.On ?? clock.Today;
        if (on > clock.Today)
        {
            return Problems.Validation("on", "It can't be given back in the future.");
        }

        try
        {
            document.GiveBack(on);
        }
        catch (DomainException ex)
        {
            return Problems.Validation("on", ex.Message);
        }

        return await SaveAsync(db) is { } conflict ? conflict : TypedResults.Ok((await DocumentRowsAsync(db, clock, [document]))[0]);
    }

    private static async Task<ValidationProblem?> HolderProblemAsync(EverestDbContext db, Guid? heldById) =>
        heldById is { } h && !await TaskEndpoints.CompanyUsers(db).AnyAsync(u => u.Id == h)
            ? Problems.Validation("heldById", "Choose an active employee.")
            : null;

    private static async Task<ProblemHttpResult?> SaveAsync(EverestDbContext db)
    {
        try
        {
            await db.SaveChangesAsync();
            return null;
        }
        catch (DbUpdateConcurrencyException)
        {
            return Problems.Conflict("stale", "This changed meanwhile. Reload and try again.");
        }
    }
}
