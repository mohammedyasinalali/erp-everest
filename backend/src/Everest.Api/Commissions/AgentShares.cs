using System.Security.Claims;
using Everest.Api.Auth;
using Everest.Domain.Agents;
using Everest.Domain.Applications;
using Everest.Domain.Common;
using Everest.Domain.Partners;
using Everest.Domain.Sales;
using Everest.Domain.Students;
using Everest.Infrastructure.Identity;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Commissions;

/// <summary>The agent's share against Everest's own commission on the same registration (R05-01, R05-02).</summary>
internal static class AgentShares
{
    /// <summary>Approved and not paid yet: what the agent is owed.</summary>
    public static readonly CommissionStatus[] Owed = [CommissionStatus.Due, CommissionStatus.PayoutRequested];

    /// <summary>
    /// The agent's account owner enters the share; the deputy and the CEO may too. An owner whose account is kept for a
    /// handover goes on only while looking after agents was named for it (R09-04).
    /// </summary>
    public static bool CanEnter(ClaimsPrincipal user, Agent? agent) =>
        user.Can(Permissions.ReviewCommissions)
        || (agent?.OwnerId is { } owner && owner == user.UserId() && (!user.InHandover() || user.Can(Permissions.ManageAgents)));

    /// <summary>
    /// The agent each registration came through, who alone is owed a share on it (R03-03): the agent on the application
    /// that made it, which a settled source dispute may have given to another agent or to nobody. An application with
    /// no agent on record and no dispute settled on it, and a registration entered by hand, go by the student's agent.
    /// </summary>
    public static async Task<Dictionary<Guid, Guid?>> SourcesAsync(EverestDbContext db, IReadOnlyCollection<Guid> enrollmentIds)
    {
        var ofStudent = await db.Enrollments.AsNoTracking().Where(e => enrollmentIds.Contains(e.Id))
            .Select(e => new { e.Id, e.Student.AgentId })
            .ToListAsync();
        var applications = await db.Applications.AsNoTracking()
            .Where(a => a.EnrollmentId != null && enrollmentIds.Contains(a.EnrollmentId.Value))
            .Select(a => new
            {
                EnrollmentId = a.EnrollmentId!.Value,
                a.AgentId,
                Settled = db.SourceDisputes.Any(d => d.ApplicationId == a.Id && d.Status == DisputeStatus.Resolved),
            })
            .ToDictionaryAsync(a => a.EnrollmentId);
        return ofStudent.ToDictionary(
            e => e.Id,
            e => applications.TryGetValue(e.Id, out var made) ? made.AgentId ?? (made.Settled ? null : e.AgentId) : e.AgentId);
    }

    public static async Task<Guid?> SourceAsync(EverestDbContext db, Guid enrollmentId) =>
        (await SourcesAsync(db, [enrollmentId])).GetValueOrDefault(enrollmentId);

    /// <summary>
    /// Whose share each registration carries: a share already recorded stays with the agent it was recorded for; a new
    /// one is for the agent the registration came through. Null when nobody is owed one.
    /// </summary>
    public static async Task<Dictionary<Guid, Guid?>> AgentsAsync(EverestDbContext db, IReadOnlyCollection<Guid> enrollmentIds)
    {
        var recorded = await db.Commissions.AsNoTracking().Where(c => enrollmentIds.Contains(c.EnrollmentId))
            .ToDictionaryAsync(c => c.EnrollmentId, c => c.AgentId);
        var sources = await SourcesAsync(db, enrollmentIds);
        return sources.ToDictionary(s => s.Key, s => recorded.TryGetValue(s.Key, out var agent) ? agent : s.Value);
    }

    /// <summary>
    /// Everest's commission on the application that made this registration, if there is one, with the cashback the
    /// student was promised on it: the agent's share fits in what is left (R05-02, they never stack).
    /// </summary>
    public static async Task<Dictionary<Guid, EverestSide>> EverestAsync(EverestDbContext db, IReadOnlyCollection<Guid> enrollmentIds)
    {
        var applications = await db.Applications.AsNoTracking()
            .Where(a => a.EnrollmentId != null && enrollmentIds.Contains(a.EnrollmentId.Value))
            .Select(a => new { a.Id, EnrollmentId = a.EnrollmentId!.Value })
            .ToListAsync();
        var byApplication = applications.ToDictionary(a => a.Id, a => a.EnrollmentId);
        var ids = byApplication.Keys.ToList();
        var commissions = await db.PartnerCommissions.AsNoTracking()
            .Include(c => c.Claims).Include(c => c.Collections)
            .AsSplitQuery()
            .Where(c => ids.Contains(c.ApplicationId))
            .ToListAsync();
        var cashback = await db.Offers.AsNoTracking()
            .Where(o => o.ApplicationId != null && ids.Contains(o.ApplicationId.Value) && o.Status == OfferStatus.Approved && o.Cashback > 0)
            .Select(o => new { ApplicationId = o.ApplicationId!.Value, o.Currency, o.Cashback })
            .ToListAsync();
        return commissions.ToDictionary(
            c => byApplication[c.ApplicationId],
            c => new EverestSide(c, cashback.Where(o => o.ApplicationId == c.ApplicationId && o.Currency == c.Currency).Sum(o => o.Cashback)));
    }

    /// <summary>
    /// Why this share can't be entered or approved (the field "cap" or "currency", and a message), or null. It never
    /// goes above what Everest itself gets less the student's cashback (R05-02), and is entered in the same currency so
    /// the two can be compared. With no commission of Everest's yet there's nothing to compare: see <see cref="NoCapProblemAsync"/>.
    /// </summary>
    public static (string Field, string Message)? Refusal(Money share, EverestSide? everest)
    {
        if (everest is null)
        {
            return null;
        }

        if (share.Currency != everest.Commission.Currency)
        {
            return ("currency", $"Enter the agent's share in {everest.Commission.Currency}, the currency of Everest's commission.");
        }

        return share.Amount > everest.Room
            ? ("cap", everest.Cashback > 0
                ? $"The agent's share can't be more than Everest's commission less the student's cashback ({everest.Room:0.##} {everest.Commission.Currency})."
                : $"The agent's share can't be more than Everest's commission ({everest.Room:0.##} {everest.Commission.Currency}).")
            : null;
    }

    /// <summary>
    /// Why this user can't approve a share Everest has no commission of its own to cap it by (R05-02), or null. An
    /// application waits for its route. A registration entered directly has none, so the deputy or the CEO approves it.
    /// </summary>
    public static async Task<ProblemHttpResult?> NoCapProblemAsync(EverestDbContext db, ClaimsPrincipal user, Guid enrollmentId)
    {
        if (await db.Applications.AnyAsync(a => a.EnrollmentId == enrollmentId))
        {
            return Common.Problems.Conflict("everest_commission_missing",
                "Everest's own commission on this registration isn't known yet. Choose its route first: the agent's share can't go above it.");
        }

        return user.Can(Permissions.ReviewCommissions)
            ? null
            : Common.Problems.Forbidden("deputy_only",
                "This registration has no commission of Everest's to compare with: the deputy or the CEO approves the agent's share.");
    }

    /// <summary>
    /// The registrations whose share waits for review, so nothing is paid or set against it: another source claims it
    /// (R03-03), Everest's commission went below the share or isn't known yet, or a review claim is open on it (R05-02).
    /// Shown as a difference to review; nothing is taken back automatically.
    /// </summary>
    public static async Task<HashSet<Guid>> HeldAsync(EverestDbContext db, IReadOnlyCollection<Commission> shares)
    {
        var ids = shares.Select(c => c.EnrollmentId).ToList();
        var everest = await EverestAsync(db, ids);
        var disputed = await Disputes.DisputeEndpoints.DisputedEnrollments(db).Where(e => ids.Contains(e)).ToListAsync();
        var applied = await db.Applications.Where(a => a.EnrollmentId != null && ids.Contains(a.EnrollmentId.Value))
            .Select(a => a.EnrollmentId!.Value).ToListAsync();
        return shares
            .Where(c => disputed.Contains(c.EnrollmentId)
                        || (everest.GetValueOrDefault(c.EnrollmentId) is { } side
                            ? side.Commission.OpenClaim is not null || Refusal(c.Amount, side) is not null
                            : applied.Contains(c.EnrollmentId)))
            .Select(c => c.EnrollmentId)
            .ToHashSet();
    }
}

/// <summary>Everest's commission on a registration and the cashback promised on it.</summary>
internal sealed record EverestSide(PartnerCommission Commission, decimal Cashback)
{
    /// <summary>What is left for the agent's share.</summary>
    public decimal Room => Commission.Net - Cashback;
}
