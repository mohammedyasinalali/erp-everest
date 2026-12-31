using System.Security.Claims;
using Everest.Api.Auth;
using Everest.Api.Common;
using Everest.Api.Files;
using Everest.Domain.Agents;
using Everest.Domain.Files;
using Everest.Domain.Students;
using Everest.Infrastructure.Files;
using Everest.Infrastructure.Identity;
using Everest.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Agents;

/// <summary>
/// One agent's installments, documents, commissions and report. Shared by the staff screens
/// (any agent) and the agent portal (the signed-in agent only), so both always show the same thing.
/// </summary>
internal static class AgentViews
{
    /// <summary>Documents every agent must have on file; missing ones are flagged.</summary>
    public static readonly AgentDocumentType[] RequiredDocuments =
        [AgentDocumentType.AgencyContract, AgentDocumentType.IdentityDocument, AgentDocumentType.BankDetails];

    public static IQueryable<Installment> WithDetails(this IQueryable<Installment> query) =>
        query
            .Include(i => i.Enrollment).ThenInclude(e => e.Student)
            .Include(i => i.Enrollment).ThenInclude(e => e.University)
            .Include(i => i.Receipts).ThenInclude(r => r.File)
            .AsSplitQuery();

    /// <param name="forAgent">True for the agent's own portal: receipt files another agent sent are left out.</param>
    public static async Task<List<AgentInstallmentRow>> InstallmentsAsync(EverestDbContext db, Guid agentId, DateOnly today, bool forAgent = false)
    {
        var installments = await db.InstallmentsOf(agentId).AsNoTracking().WithDetails().ToListAsync();

        return installments
            .Select(i => ToRow(i, today, forAgent ? agentId : null))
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
    }

    /// <param name="viewingAgentId">The agent looking, in the portal; null for staff, who see every file.</param>
    public static AgentInstallmentRow ToRow(Installment i, DateOnly today, Guid? viewingAgentId = null)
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
            latest is null ? null : ToDto(latest, viewingAgentId));
    }

    internal static ReceiptDto ToDto(PaymentReceipt r, Guid? viewingAgentId = null) => new(
        r.Id, r.PaidOn, MoneyDto.From(r.AmountPaid), r.SubmittedAt, r.Status, r.RejectionReason, r.ReviewedAt,
        viewingAgentId is null || r.AgentId == viewingAgentId ? ToDto(r.File) : null);

    public static FileDto ToDto(StoredFile f) => new(f.Id, f.FileName, f.ContentType, f.SizeBytes);

    public static async Task<AgentDocumentsResponse> DocumentsAsync(EverestDbContext db, Guid agentId)
    {
        var docs = await db.AgentDocuments.AsNoTracking()
            .Where(d => d.AgentId == agentId)
            .Include(d => d.File)
            .OrderBy(d => d.CreatedAt)
            .ToListAsync();

        var rows = docs.Select(d => new AgentDocumentRow(d.Id, d.Type, d.Title, d.CreatedAt, ToDto(d.File))).ToList();
        var missing = RequiredDocuments.Where(t => docs.All(d => d.Type != t)).ToList();
        return new AgentDocumentsResponse(rows, missing);
    }

    /// <summary>Stores the file and records the document. Returns an error message instead when the upload is invalid.</summary>
    public static async Task<(AgentDocumentRow? Row, string? Error)> UploadDocumentAsync(
        EverestDbContext db, IFileStorage storage, Agent agent, AgentDocumentType type, string? title, IFormFile? file, Guid uploadedById)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return (null, "Title is required.");
        }

        var stored = await FileUploads.SaveAsync(file, $"agents/{agent.Id}", storage);
        if (stored.Error is { } error)
        {
            return (null, error);
        }

        var document = new AgentDocument(agent, type, title, stored.File!, uploadedById);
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

        return (new AgentDocumentRow(document.Id, document.Type, document.Title, document.CreatedAt, ToDto(stored.File!)), null);
    }

    public static async Task<List<AgentCommissionRow>> CommissionsAsync(EverestDbContext db, Guid agentId)
    {
        var rows = await db.Commissions.AsNoTracking()
            .Where(c => c.AgentId == agentId)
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
                Remaining = c.Amount.Amount - c.Settled,
                c.EnrollmentId,
            })
            .ToListAsync();
        var cancelled = await LiveRegistrations.CancelledAsync(db, rows.Select(c => c.EnrollmentId));

        return rows.Select(c => new AgentCommissionRow(
            c.Id, c.Student, c.University, MoneyDto.From(c.Amount), c.Status, c.PaidOn, c.Remaining, cancelled.Contains(c.EnrollmentId))).ToList();
    }

    /// <summary>The agent's commissions for staff: who entered and approved each, against Everest's own commission.</summary>
    public static async Task<StaffCommissions> StaffCommissionsAsync(EverestDbContext db, Guid agentId, ClaimsPrincipal user)
    {
        var rows = await db.Commissions.AsNoTracking()
            .Where(c => c.AgentId == agentId)
            .OrderBy(c => c.Status)
            .ThenByDescending(c => c.Enrollment.EnrolledOn)
            .Select(c => new
            {
                Commission = c,
                StudentId = c.Enrollment.StudentId,
                Student = c.Enrollment.Student.FullName,
                University = c.Enrollment.University.Name,
            })
            .ToListAsync();
        var cancelled = await LiveRegistrations.CancelledAsync(db, rows.Select(r => r.Commission.EnrollmentId));
        var userIds = rows.SelectMany(r => new[] { r.Commission.EnteredById, r.Commission.ApprovedById })
            .OfType<Guid>().Distinct().ToList();
        var names = await db.Users.Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName);
        var manages = user.Can(Permissions.ManageCommissions);
        var everest = manages
            ? await Commissions.AgentShares.EverestAsync(db, rows.Select(r => r.Commission.EnrollmentId).ToList())
            : [];
        var me = user.UserId();
        var agent = await db.Agents.AsNoTracking().SingleAsync(a => a.Id == agentId);
        // With no commission of Everest's to compare with, only the deputy or the CEO approves, and never an application's.
        var reviews = user.Can(Permissions.ReviewCommissions);
        var applied = await Students.StudentViews.FromApplicationsAsync(db, rows.Select(r => r.Commission.EnrollmentId));

        var result = rows.Select(r =>
        {
            var c = r.Commission;
            var e = everest.GetValueOrDefault(c.EnrollmentId);
            var over = e is not null && e.Commission.Currency == c.Amount.Currency && c.Amount.Amount > e.Room
                ? new MoneyDto(c.Amount.Amount - e.Room, c.Amount.Currency)
                : null;
            return new StaffCommissionRow(
                c.Id,
                c.EnrollmentId,
                r.StudentId,
                r.Student,
                r.University,
                MoneyDto.From(c.Amount),
                c.Status,
                c.PaidOn,
                c.EnteredById is { } entered ? names.GetValueOrDefault(entered) : null,
                c.ApprovedById is { } approved ? names.GetValueOrDefault(approved) : null,
                manages && !cancelled.Contains(c.EnrollmentId) && c.Status == CommissionStatus.Entered && c.EnteredById != me
                    && (e is not null || (reviews && !applied.Contains(c.EnrollmentId))),
                e is null ? null : new MoneyDto(e.Room, e.Commission.Currency),
                // On a cancelled registration, what was already paid or set against the share is what there is to review.
                // On any other a share already paid shows the difference too: Everest's commission can go down after
                // the payout (R05-02).
                cancelled.Contains(c.EnrollmentId) ? (c.Settled > 0 ? new MoneyDto(c.Settled, c.Amount.Currency) : null) : over,
                e?.Commission.ReducedOn,
                e?.Commission.OpenClaim is not null,
                c.Remaining,
                c.ObligationId,
                c.AgreedAmount is { } agreed ? new MoneyDto(agreed, c.AgreedCurrency!.Value) : null,
                c.DifferenceReason,
                cancelled.Contains(c.EnrollmentId));
        }).ToList();

        return new StaffCommissions(
            result,
            Commissions.AgentShares.CanEnter(user, agent),
            manages,
            user.Can(Permissions.ApprovePayouts)
                && rows.Where(r => r.Commission.Status == CommissionStatus.PayoutRequested)
                    .All(r => user.MayDecide(Permissions.ApprovePayouts, r.Commission.PayoutRequestedById)),
            manages && rows.Any(r => r.Commission.Status == CommissionStatus.PayoutRequested));
    }

    public static async Task<AgentReport> ReportAsync(EverestDbContext db, Guid agentId, DateOnly today)
    {
        // A cancelled registration is in none of it: not as a student brought, nor by its receipts or its share.
        var enrollments = await db.Enrollments.Live().Where(e => e.Student.AgentId == agentId)
            .Select(e => e.EnrolledOn).ToListAsync();
        var receipts = await db.PaymentReceipts.Live().Where(r => r.Installment.Enrollment.Student.AgentId == agentId)
            .Select(r => r.SubmittedAt).ToListAsync();
        var commissions = await db.Commissions.Live().Where(c => c.AgentId == agentId)
            .Select(c => new { c.Enrollment.EnrolledOn, c.Amount }).ToListAsync();
        var confirmed = await db.InstallmentsOf(agentId)
            .CountAsync(i => i.Receipts.Any(r => r.Status == ReceiptStatus.Confirmed));

        // Last 12 months, newest first; only months with activity.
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

        return new AgentReport(
            confirmed,
            MoneyTotals.Sum(commissions.Select(c => c.Amount)),
            await db.Students.CountAsync(s => s.AgentId == agentId),
            months);
    }
}
