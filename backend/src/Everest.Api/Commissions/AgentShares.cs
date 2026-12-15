using System.Security.Claims;
using Everest.Api.Auth;
using Everest.Domain.Agents;
using Everest.Domain.Common;
using Everest.Domain.Partners;
using Everest.Domain.Students;
using Everest.Infrastructure.Identity;
using Everest.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Commissions;

/// <summary>The agent's share against Everest's own commission on the same registration (R05-01, R05-02).</summary>
internal static class AgentShares
{
    /// <summary>Approved and not paid yet: what the agent is owed.</summary>
    public static readonly CommissionStatus[] Owed = [CommissionStatus.Due, CommissionStatus.PayoutRequested];

    /// <summary>The agent's account owner enters the share; the deputy and the CEO may too.</summary>
    public static bool CanEnter(ClaimsPrincipal user, Agent? agent) =>
        user.Can(Permissions.ReviewCommissions) || (agent?.OwnerId is { } owner && owner == user.UserId());

    /// <summary>Everest's commission on the application that made this registration, if there is one.</summary>
    public static async Task<Dictionary<Guid, PartnerCommission>> EverestAsync(EverestDbContext db, IReadOnlyCollection<Guid> enrollmentIds)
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
        return commissions.ToDictionary(c => byApplication[c.ApplicationId]);
    }

    /// <summary>
    /// Why this share can't be entered or approved (the field "cap" or "currency", and a message), or null. It never
    /// goes above what Everest itself gets (R05-02), and is entered in the same currency so the two can be compared.
    /// </summary>
    public static (string Field, string Message)? Refusal(Money share, PartnerCommission? everest)
    {
        if (everest is null)
        {
            return null;
        }

        if (share.Currency != everest.Currency)
        {
            return ("currency", $"Enter the agent's share in {everest.Currency}, the currency of Everest's commission.");
        }

        return share.Amount > everest.Net
            ? ("cap", $"The agent's share can't be more than Everest's commission ({everest.Net:0.##} {everest.Currency}).")
            : null;
    }

    /// <summary>
    /// Why a payout waits for review: Everest's commission went below the share after it was approved, or a review
    /// claim is open on it. Shown as a difference to review; nothing is taken back automatically.
    /// </summary>
    public static bool Held(Commission share, PartnerCommission? everest) =>
        everest is not null && (everest.OpenClaim is not null || Refusal(share.Amount, everest) is not null);
}
