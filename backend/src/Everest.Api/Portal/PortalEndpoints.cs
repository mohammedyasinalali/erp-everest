using Everest.Api.Agents;
using Everest.Api.Auth;
using Everest.Api.Common;
using Everest.Api.Files;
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
using Npgsql;

namespace Everest.Api.Portal;

/// <summary>
/// The agent portal. Every endpoint works on the signed-in agent only: the agent id comes from
/// the auth cookie, never from the URL, so an agent can't reach another agent's data.
/// </summary>
internal static class PortalEndpoints
{
    public static void MapPortalEndpoints(this IEndpointRouteBuilder api)
    {
        var portal = api.MapGroup("/portal").WithTags("Agent portal").RequireAuthorization(Policies.Agent);

        portal.MapGet("/summary", SummaryAsync);
        portal.MapGet("/installments", (HttpContext http, EverestDbContext db, CompanyClock clock) =>
            AgentViews.InstallmentsAsync(db, http.User.AgentId()!.Value, clock.Today, forAgent: true));
        portal.MapPost("/installments/{id:guid}/receipt", SubmitReceiptAsync).DisableAntiforgery();
        portal.MapGet("/documents", (HttpContext http, EverestDbContext db) =>
            AgentViews.DocumentsAsync(db, http.User.AgentId()!.Value));
        portal.MapPost("/documents", UploadDocumentAsync).DisableAntiforgery();
        portal.MapGet("/commissions", CommissionsAsync);
        portal.MapGet("/report", (HttpContext http, EverestDbContext db, CompanyClock clock) =>
            AgentViews.ReportAsync(db, http.User.AgentId()!.Value, clock.Today));
    }

    private static async Task<Results<Ok<PortalSummary>, NotFound>> SummaryAsync(
        HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        var agent = await db.Agents.AsNoTracking().SingleOrDefaultAsync(a => a.Id == http.User.AgentId());
        if (agent is null)
        {
            return TypedResults.NotFound();
        }

        var profile = await AgentEndpoints.BuildProfileAsync(agent, db, clock.Today);
        var documents = await AgentViews.DocumentsAsync(db, agent.Id);
        return TypedResults.Ok(new PortalSummary(
            agent.FullName,
            agent.City,
            profile.MissingReceipts,
            profile.PendingReview,
            profile.DueCommissionCount,
            profile.CommissionsDue,
            profile.StudentCount,
            profile.NewStudentsThisMonth,
            documents.MissingRequired.Count));
    }

    /// <summary>The agent uploads the bank receipt (ديكونت) for one of their students' installments.</summary>
    private static async Task<Results<Created<AgentInstallmentRow>, NotFound, ValidationProblem, ProblemHttpResult>> SubmitReceiptAsync(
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
        var agentId = http.User.AgentId()!.Value;
        var installment = await db.InstallmentsOf(agentId).WithDetails().SingleOrDefaultAsync(i => i.Id == id);
        if (installment is null)
        {
            return TypedResults.NotFound();
        }

        var status = installment.StatusOn(clock.Today);
        if (status is InstallmentStatus.PendingReview or InstallmentStatus.Confirmed)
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
            amountPaid = new Money(amount, currency);
            if (amount == 0)
            {
                throw new DomainException("Amount paid must be greater than zero.");
            }
        }
        catch (DomainException ex)
        {
            return Problems.Validation("amount", ex);
        }

        var stored = await FileUploads.SaveAsync(file, $"receipts/{agentId}", storage);
        if (stored.Error is { } error)
        {
            return Problems.Validation("file", error);
        }

        installment.SubmitReceipt(paidOn, amountPaid, stored.File!, clock.Now);
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException
                                           {
                                               ConstraintName: "ux_payment_receipts_one_live_per_installment",
                                           })
        {
            // Two uploads for the same installment at the same moment: keep the first.
            await storage.DeleteAsync(stored.File!.StorageKey);
            return Problems.Conflict("receipt_exists", "This installment already has a receipt waiting for review or confirmed.");
        }
        catch
        {
            await storage.DeleteAsync(stored.File!.StorageKey);
            throw;
        }

        var agentName = await db.Agents.Where(a => a.Id == agentId).Select(a => a.FullName).SingleAsync();
        await notifier.ToStudentTeamAsync(installment.Enrollment.StudentId, NotificationType.ReceiptUploaded, new()
        {
            ["agent"] = agentName,
            ["student"] = installment.Enrollment.Student.FullName,
            ["amount"] = Notifier.Amount(amountPaid.Amount),
            ["currency"] = amountPaid.Currency.ToString(),
        }, $"/agents/{agentId}");

        return TypedResults.Created("/api/portal/installments", AgentViews.ToRow(installment, clock.Today, agentId));
    }

    private static async Task<Results<Created<AgentDocumentRow>, ValidationProblem>> UploadDocumentAsync(
        [FromForm] AgentDocumentType type,
        [FromForm] string? title,
        IFormFile? file,
        HttpContext http,
        EverestDbContext db,
        IFileStorage storage)
    {
        if (!AgentUploadableDocuments.Types.Contains(type))
        {
            return Problems.Validation("type", "This document type is provided by the company.");
        }

        var agent = await db.Agents.SingleAsync(a => a.Id == http.User.AgentId());
        var (row, error) = await AgentViews.UploadDocumentAsync(db, storage, agent, type, title, file, http.User.UserId());
        return row is null
            ? Problems.Validation(error!.StartsWith("Title") ? "title" : "file", error)
            : TypedResults.Created("/api/portal/documents", row);
    }

    private static async Task<Ok<PortalCommissions>> CommissionsAsync(HttpContext http, EverestDbContext db)
    {
        // The agent sees a share once accounting approved it.
        var rows = (await AgentViews.CommissionsAsync(db, http.User.AgentId()!.Value))
            .Where(r => r.Status != CommissionStatus.Entered).ToList();
        var due = rows.Where(r => !r.RegistrationCancelled && r.Status is CommissionStatus.Due or CommissionStatus.PayoutRequested).ToList();
        var paid = rows.Where(r => r.Status == CommissionStatus.Paid).ToList();
        var lastPaidOn = paid.Max(r => r.PaidOn);

        static List<MoneyDto> Sum(IEnumerable<AgentCommissionRow> list) =>
            MoneyTotals.Sum(list.Select(r => new Money(r.Amount.Amount, r.Amount.Currency)));

        // What was set against a grant or an advance is no longer owed.
        static List<MoneyDto> Left(IEnumerable<AgentCommissionRow> list) =>
            MoneyTotals.Sum(list.Select(r => new Money(r.Remaining, r.Amount.Currency)));

        return TypedResults.Ok(new PortalCommissions(
            Left(due),
            due.Count,
            Sum(paid),
            lastPaidOn,
            Sum(paid.Where(r => r.PaidOn == lastPaidOn)),
            rows));
    }
}
