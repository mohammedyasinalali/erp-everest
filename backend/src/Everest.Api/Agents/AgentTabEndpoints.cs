using Everest.Api.Audit;
using Everest.Infrastructure.Audit;
using Everest.Api.Auth;
using Everest.Api.Common;
using Everest.Api.Notifications;
using Everest.Domain.Notifications;
using Everest.Domain.Agents;
using Everest.Domain.Common;
using Everest.Domain.Students;
using Everest.Infrastructure.Files;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Agents;

/// <summary>Staff endpoints for the tabs on an agent's profile, plus receipt review.</summary>
internal static class AgentTabEndpoints
{
    public static void MapAgentTabEndpoints(this RouteGroupBuilder agents, IEndpointRouteBuilder api)
    {
        agents.MapGet("/{id:guid}/installments", InstallmentsAsync);
        agents.MapGet("/{id:guid}/documents", DocumentsAsync);
        agents.MapPost("/{id:guid}/documents", UploadDocumentAsync).DisableAntiforgery();
        agents.MapGet("/{id:guid}/commissions", CommissionsAsync);
        agents.MapPost("/{id:guid}/commissions/pay-due", PayDueCommissionsAsync);
        agents.MapGet("/{id:guid}/report", ReportAsync).AuditView("Agent", AuditActions.Download);

        var receipts = api.MapGroup("/receipts").WithTags("Receipts").RequireAuthorization(Policies.Staff)
            .AddEndpointFilter(MarketScope.Filter(MarketScope.OfReceipt));
        receipts.MapPost("/{id:guid}/confirm", ConfirmReceiptAsync);
        receipts.MapPost("/{id:guid}/reject", RejectReceiptAsync);
    }

    private static async Task<Results<Ok<List<AgentInstallmentRow>>, NotFound>> InstallmentsAsync(
        Guid id, EverestDbContext db, CompanyClock clock) =>
        await db.Agents.AnyAsync(a => a.Id == id)
            ? TypedResults.Ok(await AgentViews.InstallmentsAsync(db, id, clock.Today))
            : TypedResults.NotFound();

    private static async Task<Results<Ok<AgentDocumentsResponse>, NotFound>> DocumentsAsync(Guid id, EverestDbContext db) =>
        await db.Agents.AnyAsync(a => a.Id == id)
            ? TypedResults.Ok(await AgentViews.DocumentsAsync(db, id))
            : TypedResults.NotFound();

    private static async Task<Results<Created<AgentDocumentRow>, NotFound, ValidationProblem>> UploadDocumentAsync(
        Guid id,
        [FromForm] AgentDocumentType type,
        [FromForm] string? title,
        IFormFile? file,
        HttpContext http,
        EverestDbContext db,
        IFileStorage storage)
    {
        var agent = await db.Agents.SingleOrDefaultAsync(a => a.Id == id);
        if (agent is null)
        {
            return TypedResults.NotFound();
        }

        var (row, error) = await AgentViews.UploadDocumentAsync(db, storage, agent, type, title, file, http.User.UserId());
        return row is null
            ? Problems.Validation(error!.StartsWith("Title") ? "title" : "file", error)
            : TypedResults.Created($"/api/agents/{id}/documents", row);
    }

    private static async Task<Results<Ok<List<AgentCommissionRow>>, NotFound>> CommissionsAsync(Guid id, EverestDbContext db) =>
        await db.Agents.AnyAsync(a => a.Id == id)
            ? TypedResults.Ok(await AgentViews.CommissionsAsync(db, id))
            : TypedResults.NotFound();

    private static async Task<Results<Ok<AgentReport>, NotFound>> ReportAsync(Guid id, EverestDbContext db, CompanyClock clock) =>
        await db.Agents.AnyAsync(a => a.Id == id)
            ? TypedResults.Ok(await AgentViews.ReportAsync(db, id, clock.Today))
            : TypedResults.NotFound();

    private static async Task<Results<Ok<PayDueCommissionsResult>, NotFound, ValidationProblem, ProblemHttpResult>> PayDueCommissionsAsync(
        Guid id, PayDueCommissionsRequest request, EverestDbContext db, CompanyClock clock, Notifier notifier)
    {
        if (!await db.Agents.AnyAsync(a => a.Id == id))
        {
            return TypedResults.NotFound();
        }

        var paidOn = request.PaidOn ?? clock.Today;
        if (paidOn > clock.Today)
        {
            return Problems.Validation("paidOn", "The payment date can't be in the future.");
        }

        var due = await db.Commissions.Where(c => c.AgentId == id && c.Status == CommissionStatus.Due).ToListAsync();
        foreach (var commission in due)
        {
            commission.MarkPaid(paidOn);
        }

        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            // Someone paid them or changed an amount at the same moment: nothing was saved.
            return Problems.Conflict("commissions_changed", "The commissions changed meanwhile. Reload and try again.");
        }

        var total = MoneyTotals.Sum(due.Select(c => c.Amount));
        if (due.Count > 0)
        {
            await notifier.ToAgentAsync(id, NotificationType.CommissionsPaid, new()
            {
                ["count"] = due.Count.ToString(System.Globalization.CultureInfo.InvariantCulture),
                // e.g. "850 USD; 300 EUR": currencies are never added together.
                ["total"] = string.Join("; ", total.Select(m =>
                    $"{Notifier.Amount(m.Amount)} {m.Currency}")),
            }, "/portal/commissions");
        }

        return TypedResults.Ok(new PayDueCommissionsResult(due.Count, total));
    }

    private static async Task<Results<Ok<AgentInstallmentRow>, NotFound, ProblemHttpResult>> ConfirmReceiptAsync(
        Guid id, HttpContext http, EverestDbContext db, CompanyClock clock, Notifier notifier) =>
        await ReviewAsync(id, http, db, clock, notifier, (receipt, reviewer) => receipt.Confirm(reviewer, clock.Now));

    private static async Task<Results<Ok<AgentInstallmentRow>, NotFound, ProblemHttpResult>> RejectReceiptAsync(
        Guid id, RejectReceiptRequest request, HttpContext http, EverestDbContext db, CompanyClock clock, Notifier notifier) =>
        await ReviewAsync(id, http, db, clock, notifier, (receipt, reviewer) => receipt.Reject(request.Reason, reviewer, clock.Now));

    private static async Task<Results<Ok<AgentInstallmentRow>, NotFound, ProblemHttpResult>> ReviewAsync(
        Guid receiptId, HttpContext http, EverestDbContext db, CompanyClock clock, Notifier notifier, Action<PaymentReceipt, Guid> review)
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

        if (receipt.Status == ReceiptStatus.Confirmed)
        {
            var enrollment = await db.Installments.Where(i => i.Id == receipt.InstallmentId).Select(i => i.Enrollment).SingleAsync();
            await db.CreditFirstPaymentAsync(enrollment, clock.Now);
        }

        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            return Problems.Conflict("already_reviewed", "This receipt was already reviewed.");
        }

        var installment = await db.Installments.AsNoTracking().WithDetails()
            .SingleAsync(i => i.Id == receipt.InstallmentId);
        if (installment.Enrollment.Student.AgentId is { } agentId)
        {
            var data = new Dictionary<string, string>
            {
                ["student"] = installment.Enrollment.Student.FullName,
                ["amount"] = Notifier.Amount(receipt.AmountPaid.Amount),
                ["currency"] = receipt.AmountPaid.Currency.ToString(),
            };
            if (receipt.RejectionReason is { } reason)
            {
                data["reason"] = reason;
            }

            await notifier.ToAgentAsync(
                agentId,
                receipt.Status == ReceiptStatus.Confirmed ? NotificationType.ReceiptConfirmed : NotificationType.ReceiptRejected,
                data,
                "/portal/installments");
        }

        return TypedResults.Ok(AgentViews.ToRow(installment, clock.Today));
    }
}
