using System.Linq.Expressions;
using Everest.Api.Common;
using Everest.Domain.Students;
using Everest.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Agents;

/// <summary>
/// SQL-side definitions of the receipt states shown on the agents screens. These mirror
/// <see cref="Installment.StatusOn"/> so lists can be counted in the database.
/// </summary>
internal static class AgentQueries
{
    /// <summary>
    /// Due on or before today with no pending or confirmed receipt (never uploaded, or rejected). Nothing is due on a
    /// registration that was cancelled (R01-04).
    /// </summary>
    public static Expression<Func<Installment, bool>> MissingReceipt(DateOnly today) =>
        LiveRegistrations.OnLive(i => i.DueOn <= today
            && !i.Receipts.Any(r => r.Status == ReceiptStatus.Pending || r.Status == ReceiptStatus.Confirmed));

    /// <summary>The installments of the agent's students, on registrations that stand.</summary>
    public static IQueryable<Installment> InstallmentsOf(this EverestDbContext db, Guid agentId) =>
        db.Installments.Live().Where(i => i.Enrollment.Student.AgentId == agentId);

    /// <summary>
    /// R03-04: the first confirmed payment fixes whose book the student's profit counts in — the account owner, at
    /// that moment, of the agent the registration came through (the winner of a source dispute, not always the
    /// student's agent: R03-03). Later payments, transfers and disputes don't change it.
    /// </summary>
    public static async Task CreditFirstPaymentAsync(this EverestDbContext db, Enrollment enrollment, DateTimeOffset at)
    {
        if (enrollment.CreditedAt is not null)
        {
            return;
        }

        var agentId = await Commissions.AgentShares.SourceAsync(db, enrollment.Id);
        var owner = agentId is { } id
            ? await db.Agents.Where(a => a.Id == id).Select(a => a.OwnerId).SingleOrDefaultAsync()
            : null;
        enrollment.CreditOwnerOnce(owner, at);
    }

    public static IQueryable<PaymentReceipt> PendingReceiptsOf(this EverestDbContext db, Guid agentId) =>
        db.PaymentReceipts.Where(r => r.Status == ReceiptStatus.Pending && r.Installment.Enrollment.Student.AgentId == agentId);
}
