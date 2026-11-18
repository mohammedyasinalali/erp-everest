using System.Linq.Expressions;
using Everest.Domain.Students;
using Everest.Infrastructure.Persistence;

namespace Everest.Api.Agents;

/// <summary>
/// SQL-side definitions of the receipt states shown on the agents screens. These mirror
/// <see cref="Installment.StatusOn"/> so lists can be counted in the database.
/// </summary>
internal static class AgentQueries
{
    /// <summary>Due on or before today with no pending or confirmed receipt (never uploaded, or rejected).</summary>
    public static Expression<Func<Installment, bool>> MissingReceipt(DateOnly today) =>
        i => i.DueOn <= today
             && !i.Receipts.Any(r => r.Status == ReceiptStatus.Pending || r.Status == ReceiptStatus.Confirmed);

    public static IQueryable<Installment> InstallmentsOf(this EverestDbContext db, Guid agentId) =>
        db.Installments.Where(i => i.Enrollment.Student.AgentId == agentId);

    public static IQueryable<PaymentReceipt> PendingReceiptsOf(this EverestDbContext db, Guid agentId) =>
        db.PaymentReceipts.Where(r => r.Status == ReceiptStatus.Pending && r.Installment.Enrollment.Student.AgentId == agentId);
}
