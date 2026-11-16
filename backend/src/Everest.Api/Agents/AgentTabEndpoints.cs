using Everest.Api.Auth;
using Everest.Api.Common;
using Everest.Api.Files;
using Everest.Domain.Agents;
using Everest.Domain.Common;
using Everest.Domain.Files;
using Everest.Domain.Students;
using Everest.Infrastructure.Files;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Agents;

/// <summary>The tabs on an agent's profile: installments, documents, commissions and report.</summary>
internal static class AgentTabEndpoints
{
    /// <summary>Documents every agent must have on file; missing ones are flagged on the profile.</summary>
    public static readonly AgentDocumentType[] RequiredDocuments =
        [AgentDocumentType.AgencyContract, AgentDocumentType.IdentityDocument, AgentDocumentType.BankDetails];

    public static void MapAgentTabEndpoints(this RouteGroupBuilder agents, IEndpointRouteBuilder api)
    {
        agents.MapGet("/{id:guid}/installments", InstallmentsAsync);
        agents.MapGet("/{id:guid}/documents", DocumentsAsync);
        agents.MapPost("/{id:guid}/documents", UploadDocumentAsync).DisableAntiforgery();
        agents.MapGet("/{id:guid}/commissions", CommissionsAsync);
        agents.MapPost("/{id:guid}/commissions/pay-due", PayDueCommissionsAsync);
        agents.MapGet("/{id:guid}/report", ReportAsync);

        var receipts = api.MapGroup("/receipts").WithTags("Receipts").RequireAuthorization(Policies.Staff);
        receipts.MapPost("/{id:guid}/confirm", ConfirmReceiptAsync);
        receipts.MapPost("/{id:guid}/reject", RejectReceiptAsync);
    }

    private static async Task<Results<Ok<List<AgentInstallmentRow>>, NotFound>> InstallmentsAsync(
        Guid id, EverestDbContext db, CompanyClock clock)
    {
        if (!await db.Agents.AnyAsync(a => a.Id == id))
        {
            return TypedResults.NotFound();
        }

        var today = clock.Today;
        var installments = await db.InstallmentsOf(id)
            .AsNoTracking()
            .Include(i => i.Enrollment).ThenInclude(e => e.Student)
            .Include(i => i.Enrollment).ThenInclude(e => e.University)
            .Include(i => i.Receipts).ThenInclude(r => r.File)
            .AsSplitQuery()
            .ToListAsync();

        var rows = installments
            .Select(i => ToRow(i, today))
            // What needs attention first: receipts to review, then missing, then upcoming, then done.
            .OrderBy(r => r.Status switch
            {
                InstallmentStatus.PendingReview => 0,
                InstallmentStatus.AwaitingReceipt => 1,
                InstallmentStatus.Rejected => 1,
                InstallmentStatus.Upcoming => 2,
                _ => 3,
            })
            .ThenBy(r => r.Status == InstallmentStatus.Confirmed ? -r.DueOn.DayNumber : r.DueOn.DayNumber)
            .ToList();

        return TypedResults.Ok(rows);
    }

    internal static AgentInstallmentRow ToRow(Installment i, DateOnly today)
    {
        var status = i.StatusOn(today);
        var missing = status is InstallmentStatus.AwaitingReceipt or InstallmentStatus.Rejected;
        var latest = i.LatestReceipt;
        return new AgentInstallmentRow(
            i.Id,
            i.Enrollment.Student.FullName,
            i.Enrollment.University.Name,
            i.Number,
            MoneyDto.From(i.Amount),
            i.DueOn,
            status,
            missing ? Math.Max(0, today.DayNumber - i.DueOn.DayNumber) : 0,
            latest is null ? null : ToDto(latest));
    }

    private static ReceiptDto ToDto(PaymentReceipt r) => new(
        r.Id, r.PaidOn, MoneyDto.From(r.AmountPaid), r.SubmittedAt, r.Status, r.RejectionReason, r.ReviewedAt, ToDto(r.File));

    internal static FileDto ToDto(StoredFile f) => new(f.Id, f.FileName, f.ContentType, f.SizeBytes);

    private static async Task<Results<Ok<AgentInstallmentRow>, NotFound, ProblemHttpResult>> ConfirmReceiptAsync(
        Guid id, HttpContext http, EverestDbContext db, CompanyClock clock) =>
        await ReviewAsync(id, http, db, clock, (receipt, reviewer) => receipt.Confirm(reviewer, clock.Now));

    private static async Task<Results<Ok<AgentInstallmentRow>, NotFound, ProblemHttpResult>> RejectReceiptAsync(
        Guid id, RejectReceiptRequest request, HttpContext http, EverestDbContext db, CompanyClock clock) =>
        await ReviewAsync(id, http, db, clock, (receipt, reviewer) => receipt.Reject(request.Reason, reviewer, clock.Now));

    private static async Task<Results<Ok<AgentInstallmentRow>, NotFound, ProblemHttpResult>> ReviewAsync(
        Guid receiptId, HttpContext http, EverestDbContext db, CompanyClock clock, Action<PaymentReceipt, Guid> review)
    {
        var receipt = await db.PaymentReceipts.SingleOrDefaultAsync(r => r.Id == receiptId);
        if (receipt is null)
        {
            return TypedResults.NotFound();
        }

        if (receipt.Status != ReceiptStatus.Pending)
        {
            return Problems.Conflict("already_reviewed", "This receipt was already reviewed.");
        }

        try
        {
            review(receipt, http.User.UserId());
        }
        catch (DomainException ex)
        {
            return TypedResults.Problem(title: ex.Message, statusCode: StatusCodes.Status400BadRequest);
        }

        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            return Problems.Conflict("already_reviewed", "This receipt was already reviewed.");
        }

        var installment = await db.Installments
            .AsNoTracking()
            .Include(i => i.Enrollment).ThenInclude(e => e.Student)
            .Include(i => i.Enrollment).ThenInclude(e => e.University)
            .Include(i => i.Receipts).ThenInclude(r => r.File)
            .AsSplitQuery()
            .SingleAsync(i => i.Id == receipt.InstallmentId);
        return TypedResults.Ok(ToRow(installment, clock.Today));
    }

    private static async Task<Results<Ok<AgentDocumentsResponse>, NotFound>> DocumentsAsync(Guid id, EverestDbContext db)
    {
        if (!await db.Agents.AnyAsync(a => a.Id == id))
        {
            return TypedResults.NotFound();
        }

        var docs = await db.AgentDocuments.AsNoTracking()
            .Where(d => d.AgentId == id)
            .Include(d => d.File)
            .OrderBy(d => d.CreatedAt)
            .ToListAsync();

        var rows = docs.Select(d => new AgentDocumentRow(d.Id, d.Type, d.Title, d.CreatedAt, ToDto(d.File))).ToList();
        var missing = RequiredDocuments.Where(t => docs.All(d => d.Type != t)).ToList();
        return TypedResults.Ok(new AgentDocumentsResponse(rows, missing));
    }

    private static async Task<Results<Created<AgentDocumentRow>, NotFound, ValidationProblem>> UploadDocumentAsync(
        Guid id,
        [FromForm] AgentDocumentType type,
        [FromForm] string title,
        IFormFile file,
        EverestDbContext db,
        IFileStorage storage)
    {
        var agent = await db.Agents.SingleOrDefaultAsync(a => a.Id == id);
        if (agent is null)
        {
            return TypedResults.NotFound();
        }

        if (string.IsNullOrWhiteSpace(title))
        {
            return Problems.Validation("title", "Title is required.");
        }

        var stored = await FileUploads.SaveAsync(file, $"agents/{id}", storage);
        if (stored.Error is { } error)
        {
            return Problems.Validation("file", error);
        }

        var document = new AgentDocument(agent, type, title, stored.File!);
        db.AgentDocuments.Add(document);
        try
        {
            await db.SaveChangesAsync();
        }
        catch
        {
            await storage.DeleteAsync(stored.File!.StorageKey);
            throw;
        }

        return TypedResults.Created(
            $"/api/agents/{id}/documents",
            new AgentDocumentRow(document.Id, document.Type, document.Title, document.CreatedAt, ToDto(stored.File!)));
    }

    private static async Task<Results<Ok<List<AgentCommissionRow>>, NotFound>> CommissionsAsync(Guid id, EverestDbContext db)
    {
        if (!await db.Agents.AnyAsync(a => a.Id == id))
        {
            return TypedResults.NotFound();
        }

        var rows = await db.Commissions.AsNoTracking()
            .Where(c => c.AgentId == id)
            .OrderBy(c => c.Status)
            .ThenByDescending(c => c.Enrollment.EnrolledOn)
            .Select(c => new
            {
                c.Id,
                Student = c.Enrollment.Student.FullName,
                University = c.Enrollment.University.Name,
                c.Amount,
                c.Status,
                c.PaidOn,
            })
            .ToListAsync();

        return TypedResults.Ok(rows.Select(c => new AgentCommissionRow(
            c.Id, c.Student, c.University, MoneyDto.From(c.Amount), c.Status, c.PaidOn)).ToList());
    }

    private static async Task<Results<Ok<PayDueCommissionsResult>, NotFound>> PayDueCommissionsAsync(
        Guid id, PayDueCommissionsRequest request, EverestDbContext db, CompanyClock clock)
    {
        if (!await db.Agents.AnyAsync(a => a.Id == id))
        {
            return TypedResults.NotFound();
        }

        var due = await db.Commissions.Where(c => c.AgentId == id && c.Status == CommissionStatus.Due).ToListAsync();
        var paidOn = request.PaidOn ?? clock.Today;
        foreach (var commission in due)
        {
            commission.MarkPaid(paidOn);
        }

        await db.SaveChangesAsync();
        return TypedResults.Ok(new PayDueCommissionsResult(due.Count, MoneyTotals.Sum(due.Select(c => c.Amount))));
    }

    private static async Task<Results<Ok<AgentReport>, NotFound>> ReportAsync(Guid id, EverestDbContext db, CompanyClock clock)
    {
        if (!await db.Agents.AnyAsync(a => a.Id == id))
        {
            return TypedResults.NotFound();
        }

        var enrollments = await db.Enrollments.Where(e => e.Student.AgentId == id)
            .Select(e => e.EnrolledOn).ToListAsync();
        var receipts = await db.PaymentReceipts.Where(r => r.Installment.Enrollment.Student.AgentId == id)
            .Select(r => r.SubmittedAt).ToListAsync();
        var commissions = await db.Commissions.Where(c => c.AgentId == id)
            .Select(c => new { c.Enrollment.EnrolledOn, c.Amount }).ToListAsync();
        var confirmed = await db.InstallmentsOf(id)
            .CountAsync(i => i.Receipts.Any(r => r.Status == ReceiptStatus.Confirmed));

        // Last 12 months, newest first; only months with activity.
        var today = clock.Today;
        var months = Enumerable.Range(0, 12)
            .Select(back => today.AddMonths(-back))
            .Select(d => (d.Year, d.Month))
            .Select(m => new AgentReportMonth(
                m.Year,
                m.Month,
                enrollments.Count(d => d.Year == m.Year && d.Month == m.Month),
                receipts.Count(d => d.Year == m.Year && d.Month == m.Month),
                MoneyTotals.Sum(commissions
                    .Where(c => c.EnrolledOn.Year == m.Year && c.EnrolledOn.Month == m.Month)
                    .Select(c => c.Amount))))
            .Where(m => m.NewStudents > 0 || m.ReceiptsUploaded > 0 || m.Commissions.Count > 0)
            .ToList();

        return TypedResults.Ok(new AgentReport(
            confirmed,
            MoneyTotals.Sum(commissions.Select(c => c.Amount)),
            await db.Students.CountAsync(s => s.AgentId == id),
            months));
    }
}
