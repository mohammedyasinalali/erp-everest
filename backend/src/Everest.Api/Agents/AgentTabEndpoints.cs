using Everest.Api.Audit;
using Everest.Infrastructure.Audit;
using Everest.Api.Auth;
using Everest.Api.Common;
using Everest.Api.Notifications;
using Everest.Api.Treasury;
using Everest.Domain.Notifications;
using Everest.Domain.Agents;
using Everest.Domain.Common;
using Everest.Domain.Students;
using Everest.Domain.Treasury;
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
        // An agent's papers are part of their record: filed by those who change it (R03-01).
        agents.MapPost("/{id:guid}/documents", UploadDocumentAsync).DisableAntiforgery()
            .RequireAuthorization(Policies.For(Infrastructure.Identity.Permissions.ManageAgents));
        agents.MapGet("/{id:guid}/commissions", CommissionsAsync);
        agents.MapPost("/{id:guid}/commissions/request-payout", RequestPayoutAsync)
            .RequireAuthorization(Policies.For(Infrastructure.Identity.Permissions.ManageCommissions));
        agents.MapPost("/{id:guid}/commissions/withdraw-payout", WithdrawPayoutAsync)
            .RequireAuthorization(Policies.For(Infrastructure.Identity.Permissions.ManageCommissions));
        agents.MapPost("/{id:guid}/commissions/approve-payout", ApprovePayoutAsync)
            .RequireAuthorization(Policies.For(Infrastructure.Identity.Permissions.ApprovePayouts));
        agents.MapGet("/{id:guid}/report", ReportAsync).AuditView("Agent", AuditActions.Download);

        // Confirming a receipt settles the installment, fixes whose book the student counts in and moves the
        // commission: for those who record payments, not for everyone who sees the student (R11-02).
        var receipts = api.MapGroup("/receipts").WithTags("Receipts")
            .RequireAuthorization(Policies.For(Infrastructure.Identity.Permissions.ManageEnrollments))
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

    private static async Task<Results<Ok<StaffCommissions>, NotFound>> CommissionsAsync(Guid id, HttpContext http, EverestDbContext db) =>
        await db.Agents.AnyAsync(a => a.Id == id)
            ? TypedResults.Ok(await AgentViews.StaffCommissionsAsync(db, id, http.User))
            : TypedResults.NotFound();

    private static async Task<Results<Ok<AgentReport>, NotFound>> ReportAsync(Guid id, EverestDbContext db, CompanyClock clock, AuditLog audit)
    {
        if (await db.Agents.Where(a => a.Id == id).Select(a => a.FullName).SingleOrDefaultAsync() is not { } name)
        {
            return TypedResults.NotFound();
        }

        audit.Taken = new Download("Agent", id, null, "Report", name);
        return TypedResults.Ok(await AgentViews.ReportAsync(db, id, clock.Today));
    }

    /// <summary>
    /// Accounting asks for the payout of what the agent is owed (R05-01). A share now above Everest's commission, or
    /// with a review claim open on it, is held as a difference to review.
    /// </summary>
    private static async Task<Results<Ok<PayoutResult>, NotFound, ProblemHttpResult>> RequestPayoutAsync(
        Guid id, HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        if (!await db.Agents.AnyAsync(a => a.Id == id))
        {
            return TypedResults.NotFound();
        }

        var due = await db.Commissions.Where(c => c.AgentId == id && c.Status == CommissionStatus.Due).ToListAsync();
        // A registration another source claims is held until the dispute is settled (R03-03).
        var held = await Commissions.AgentShares.HeldAsync(db, due);
        var asked = due.Where(c => !held.Contains(c.EnrollmentId)).ToList();
        await Commissions.AgentDebts.OpenAsync(db, asked, clock.Today, http.User.UserId());
        foreach (var commission in asked)
        {
            commission.RequestPayout(http.User.UserId(), clock.Now);
        }

        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            return Problems.Conflict("commissions_changed", "The commissions changed meanwhile. Reload and try again.");
        }

        return TypedResults.Ok(new PayoutResult(asked.Count, Left(asked), due.Count - asked.Count));
    }

    /// <summary>
    /// Accounting takes back the payouts it asked for, before the CEO approved them: each share is owed again, so it can
    /// be corrected or its dispute settled, and is asked for from the start. Nothing left the treasury, so nothing
    /// moves in it.
    /// </summary>
    private static async Task<Results<Ok<PayoutResult>, NotFound, ProblemHttpResult>> WithdrawPayoutAsync(
        Guid id, EverestDbContext db)
    {
        if (!await db.Agents.AnyAsync(a => a.Id == id))
        {
            return TypedResults.NotFound();
        }

        var requested = await db.Commissions.Where(c => c.AgentId == id && c.Status == CommissionStatus.PayoutRequested).ToListAsync();
        foreach (var commission in requested)
        {
            commission.WithdrawPayoutRequest();
        }

        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            // The CEO approved one at the same moment: nothing was taken back.
            return Problems.Conflict("commissions_changed", "The commissions changed meanwhile. Reload and try again.");
        }

        return TypedResults.Ok(new PayoutResult(requested.Count, Left(requested), 0));
    }

    private static List<MoneyDto> Left(IEnumerable<Commission> commissions) =>
        MoneyTotals.Sum(commissions.Select(c => new Money(c.Remaining, c.Amount.Currency)));

    /// <summary>
    /// The CEO approves the payouts accounting asked for (R05-01): what's left of each, after what was set against
    /// grants and advances, goes out of the treasury as one payment per currency, and the agent is told.
    /// </summary>
    private static async Task<IResult> ApprovePayoutAsync(
        Guid id, ApprovePayoutRequest request, HttpContext http, EverestDbContext db, TreasuryBooks books, CompanyClock clock, Notifier notifier)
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

        await using var tx = await db.Database.BeginTransactionAsync();
        // Lock what's owed first, so a grant set against it at the same moment can't be paid as well.
        await db.Database.ExecuteSqlAsync(
            $"SELECT 1 FROM obligations WHERE id IN (SELECT obligation_id FROM commissions WHERE agent_id = {id} AND status = 'PayoutRequested') ORDER BY id FOR UPDATE");
        var requested = await db.Commissions.Where(c => c.AgentId == id && c.Status == CommissionStatus.PayoutRequested).ToListAsync();
        if (requested.Any(c => !http.User.MayDecide(Infrastructure.Identity.Permissions.ApprovePayouts, c.PayoutRequestedById)))
        {
            return Problems.Forbidden("own_request", "Someone else approves a payout you asked for.");
        }

        // A dispute or a claim opened after the request still stops the payment (R03-03); the request stays.
        var held = await Commissions.AgentShares.HeldAsync(db, requested);
        var asked = requested.Where(c => !held.Contains(c.EnrollmentId)).ToList();
        var total = Left(asked);
        await Commissions.AgentDebts.OpenAsync(db, asked, paidOn, http.User.UserId());
        var debtIds = asked.Select(c => c.ObligationId).OfType<Guid>().ToList();
        await db.Obligations.Where(o => debtIds.Contains(o.Id)).LoadAsync();
        var debts = db.Obligations.Local.Where(o => debtIds.Contains(o.Id)).ToDictionary(o => o.Id);
        var agentName = await db.Agents.Where(a => a.Id == id).Select(a => a.FullName).SingleAsync();
        foreach (var group in asked.GroupBy(c => c.Amount.Currency).OrderBy(g => g.Key))
        {
            var chosen = request.From ?? [];
            var sources = chosen.Where(f => f.Currency == group.Key).ToList();
            if (sources.Count != 1)
            {
                return Problems.Validation("from", $"Choose the one safe or account the {group.Key} is paid from.");
            }

            var (payment, problem) = await CashDesk.PostAsync(db, books, http, clock, CashMovementKind.Payment, sources[0].LocationId,
                $"from[{chosen.IndexOf(sources[0])}].locationId", group.Key, group.Sum(c => c.Remaining), sources[0].UsdRate, paidOn,
                agentName, $"Commissions ({group.Count()})", null,
                string.IsNullOrWhiteSpace(request.Note) ? "Payout approved: attach the transfer's proof" : request.Note, request.ActualRecipient);
            if (problem is not null)
            {
                return problem;
            }

            decimal used = 0;
            foreach (var commission in group)
            {
                var left = commission.Remaining;
                try
                {
                    db.Allocations.Add(Allocation.FromCash(
                        payment!, used, debts[commission.ObligationId!.Value], left, paidOn, http.User.UserId(), clock.Now, null));
                    commission.ApprovePayout(http.User.UserId(), clock.Now, paidOn);
                }
                catch (DomainException ex)
                {
                    return Problems.Validation("paidOn", ex);
                }

                used += left;
            }
        }

        try
        {
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            // Someone changed one at the same moment: nothing was saved.
            return Problems.Conflict("commissions_changed", "The commissions changed meanwhile. Reload and try again.");
        }

        if (asked.Count > 0)
        {
            await notifier.ToAgentAsync(id, NotificationType.CommissionsPaid, new()
            {
                ["count"] = asked.Count.ToString(System.Globalization.CultureInfo.InvariantCulture),
                // e.g. "850 USD; 300 EUR": currencies are never added together.
                ["total"] = string.Join("; ", total.Select(m =>
                    $"{Notifier.Amount(m.Amount)} {m.Currency}")),
            }, "/portal/commissions");
        }

        return TypedResults.Ok(new PayoutResult(asked.Count, total, requested.Count - asked.Count));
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
            await Commissions.CommissionHooks.PaymentConfirmedAsync(db, enrollment.Id, clock.Today);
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
