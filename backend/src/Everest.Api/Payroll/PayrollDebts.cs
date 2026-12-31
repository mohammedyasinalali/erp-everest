using Everest.Api.Common;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Payroll;

/// <summary>
/// What a closed payslip, or an approved adjustment on it, owes in the treasury (R09-02, R09-03). It's paid and offset
/// there like any debt, but it stays payroll's: it changes only by an adjustment linked to the payslip, which the CEO
/// approves, so the payslip and the treasury never say different things.
/// </summary>
internal static class PayrollDebts
{
    /// <summary>The payslip behind each of these obligations that is payroll's: the payslip's own, or an adjustment's.</summary>
    public static async Task<Dictionary<Guid, Guid>> PayslipsAsync(EverestDbContext db, IReadOnlyCollection<Guid> obligationIds)
    {
        var result = await db.Payslips.AsNoTracking()
            .Where(p => p.ObligationId != null && obligationIds.Contains(p.ObligationId.Value))
            .ToDictionaryAsync(p => p.ObligationId!.Value, p => p.Id);
        foreach (var adjustment in await db.PayAdjustments.AsNoTracking()
                     .Where(a => a.ObligationId != null && obligationIds.Contains(a.ObligationId.Value))
                     .Select(a => new { ObligationId = a.ObligationId!.Value, a.PayslipId }).ToListAsync())
        {
            result[adjustment.ObligationId] = adjustment.PayslipId;
        }

        return result;
    }

    public static async Task<bool> IsPayrollAsync(EverestDbContext db, Guid obligationId) =>
        await db.Payslips.AnyAsync(p => p.ObligationId == obligationId)
        || await db.PayAdjustments.AnyAsync(a => a.ObligationId == obligationId);

    public static ProblemHttpResult CancelProblem() =>
        Problems.Conflict("payroll_debt",
            "It's what a payslip owes: correct it in payroll, with an adjustment on the payslip that the CEO approves.");
}
