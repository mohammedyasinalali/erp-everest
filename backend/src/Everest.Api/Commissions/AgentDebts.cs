using Everest.Api.Common;
using Everest.Domain.Common;
using Everest.Domain.Students;
using Everest.Domain.Treasury;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Commissions;

/// <summary>
/// The agent's commission as a debt in the treasury (R06-02, R07-04): opened when it's owed, so a grant or an advance
/// can be set against it, and the payout pays only what's left. Nothing is saved here.
/// </summary>
internal static class AgentDebts
{
    /// <summary>Opens what the company owes for each commission that is owed and has nothing open yet.</summary>
    public static async Task OpenAsync(EverestDbContext db, IEnumerable<Commission> commissions, DateOnly day, Guid byUserId)
    {
        foreach (var commission in commissions.Where(c =>
                     c.ObligationId is null && c.Status is CommissionStatus.Due or CommissionStatus.PayoutRequested).ToList())
        {
            if (commission.ObligationId is not null || commission.Amount.Amount == 0)
            {
                continue;
            }

            var about = await db.Enrollments.Where(e => e.Id == commission.EnrollmentId)
                .Select(e => new { Student = e.Student.FullName, University = e.University.Name }).SingleAsync();
            var agent = await db.Agents.Where(a => a.Id == commission.AgentId).Select(a => a.FullName).SingleAsync();
            var debt = new Obligation(ObligationKind.Debt, ObligationDirection.OwedByUs, PartyKind.Agent, commission.AgentId, agent,
                commission.Amount.Amount, commission.Amount.Currency, day, null, $"Commission: {about.Student} · {about.University}", byUserId);
            db.Obligations.Add(debt);
            commission.Owe(debt.Id);
        }
    }

    /// <summary>Withdraws the debt of a commission about to change or go. Refused by the commission itself once part was settled.</summary>
    public static async Task WithdrawAsync(EverestDbContext db, Commission? commission, Guid byUserId, DateTimeOffset at)
    {
        if (commission?.ObligationId is not { } id || commission.Settled > 0)
        {
            return;
        }

        var debt = await db.Obligations.SingleAsync(o => o.Id == id);
        if (debt.CancelledAt is null)
        {
            debt.Cancel(byUserId, at, "Commission changed or removed");
        }
    }

    /// <summary>After an allocation or its reversal: each commission follows its debt.</summary>
    public static async Task FollowAsync(EverestDbContext db, DateOnly on, params Obligation?[] debts)
    {
        var byId = debts.OfType<Obligation>().ToDictionary(o => o.Id);
        var ids = byId.Keys.ToList();
        foreach (var commission in await db.Commissions.Where(c => c.ObligationId != null && ids.Contains(c.ObligationId.Value)).ToListAsync())
        {
            commission.Follow(byId[commission.ObligationId!.Value].Settled, on);
        }
    }

    public static Task<bool> IsCommissionAsync(EverestDbContext db, Guid obligationId) =>
        db.Commissions.AnyAsync(c => c.ObligationId == obligationId);

    /// <summary>
    /// Of these obligations, the ones an agent's commission is set against with no money going to the agent, so finance
    /// does it without the CEO: the price of a grant the agent bought (R06-02), and a loss the management decided to
    /// take back from the agent (R05-04). Set against anything else — an advance already paid to them, a debt entered
    /// by hand, somebody else's debt — the commission is paid by another name, and that is the CEO's to approve (R05-01).
    /// </summary>
    public static async Task<HashSet<Guid>> InKindAsync(EverestDbContext db, IReadOnlyCollection<Guid> obligationIds)
    {
        var grants = await db.GrantSales.Where(s => s.ObligationId != null && obligationIds.Contains(s.ObligationId.Value))
            .Select(s => s.ObligationId!.Value).ToListAsync();
        var recoveries = await db.CommissionClaims.Where(c => c.RecoveryId != null && obligationIds.Contains(c.RecoveryId.Value))
            .Select(c => c.RecoveryId!.Value).ToListAsync();
        return grants.Concat(recoveries).ToHashSet();
    }

    /// <summary>
    /// Whether setting these two against each other pays an agent's commission the way only the CEO approves: one of
    /// them is a commission, and the other isn't one of <see cref="InKindAsync"/>.
    /// </summary>
    public static async Task<bool> NeedsPayoutApprovalAsync(EverestDbContext db, Guid oneId, Guid otherId)
    {
        var against = await IsCommissionAsync(db, oneId) ? otherId : await IsCommissionAsync(db, otherId) ? oneId : (Guid?)null;
        return against is { } id && !(await InKindAsync(db, [id])).Contains(id);
    }

    public static ProblemHttpResult PayoutApprovalProblem() =>
        Problems.Forbidden("payout_approval",
            "Setting an agent's commission against an advance or another debt pays it: the CEO does it, as with a payout.");

    /// <summary>
    /// What an agent will owe is an advance on their commission whatever it is called: money paid ahead, or a debt
    /// entered by hand that a commission is later set against. No budget stands over it, so opening it is the CEO's,
    /// like the payout it stands for (R05-01). What the system opens itself, a grant's price or a loss taken back,
    /// doesn't pass here.
    /// </summary>
    public static ProblemHttpResult AdvanceProblem() =>
        Problems.Forbidden("agent_advance",
            "An advance to an agent, or a debt they will owe, stands for a payout: the CEO opens it.");

    /// <summary>
    /// Whether nothing may be paid or set against this debt for now: another source claims the registration (R03-03),
    /// Everest's own commission is under review or fell below the share (R05-02). False for any other debt.
    /// </summary>
    public static async Task<bool> HeldAsync(EverestDbContext db, Guid obligationId)
    {
        var commission = await db.Commissions.AsNoTracking().SingleOrDefaultAsync(c => c.ObligationId == obligationId);
        return commission is not null && (await AgentShares.HeldAsync(db, [commission])).Count > 0;
    }

    public static ProblemHttpResult HeldProblem() =>
        Problems.Conflict("commission_held", "This commission is held for review: nothing is paid or set against it until that's settled.");
}
