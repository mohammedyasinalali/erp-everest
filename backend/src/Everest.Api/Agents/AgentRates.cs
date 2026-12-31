using System.Security.Claims;
using Everest.Api.Auth;
using Everest.Api.Common;
using Everest.Api.Students;
using Everest.Domain.Agents;
using Everest.Domain.Common;
using Everest.Domain.Students;
using Everest.Infrastructure.Identity;
using Everest.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Agents;

/// <summary>What decides which line of an agent's table a registration falls under.</summary>
internal sealed record ShareFacts(Guid EnrollmentId, Guid AgentId, Guid UniversityId, string? Program, DateOnly EnrolledOn);

/// <summary>
/// The line of the agent's table a registration falls under and what it gives. The amount is missing while it can't be
/// worked out: a percentage of Everest's commission before the route is chosen ("everest"), or of a tuition fee the
/// registration has none of ("fee").
/// </summary>
internal sealed record AgreedOutcome(AgentRate Rate, Money? Amount, string? Unknown)
{
    public AgreedShare ToDto() => new(Rate.Kind, Rate.Value, Amount is null ? null : MoneyDto.From(Amount), Unknown);
}

/// <summary>Each agent's own commission table against the shares entered (R05-01).</summary>
internal static class AgentRates
{
    /// <summary>The table is the agent's commercial terms: whoever manages agents, enters the share or approves it.</summary>
    public static bool CanSee(ClaimsPrincipal user, Agent agent) =>
        user.Can(Permissions.ManageAgents) || user.Can(Permissions.ManageCommissions) || Commissions.AgentShares.CanEnter(user, agent);

    public static async Task<List<AgentRateRow>> RowsAsync(EverestDbContext db, Guid agentId)
    {
        var rates = await db.AgentRates.AsNoTracking().Where(r => r.AgentId == agentId).ToListAsync();
        var universityIds = rates.Select(r => r.UniversityId).OfType<Guid>().Distinct().ToList();
        var programIds = rates.Select(r => r.ProgramId).OfType<Guid>().Distinct().ToList();
        var universities = await db.Universities.Where(u => universityIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name);
        var programs = await db.Programs.Where(p => programIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name);
        return rates
            .OrderBy(r => r.UniversityId is { } u ? universities[u] : "")
            .ThenBy(r => r.ProgramId is { } p ? programs[p] : "")
            .ThenByDescending(r => r.StartsOn)
            .Select(r => new AgentRateRow(
                r.Id,
                r.UniversityId is { } u ? new NamedRef(u, universities[u]) : null,
                r.ProgramId is { } p ? new NamedRef(p, programs[p]) : null,
                r.Kind, r.Value, r.Currency, r.StartsOn, r.EndsOn, r.Note))
            .ToList();
    }

    public static async Task<Dictionary<Guid, AgreedOutcome>> AgreedAsync(EverestDbContext db, IEnumerable<Guid> enrollmentIds)
    {
        var ids = enrollmentIds.ToList();
        var facts = await db.Enrollments.AsNoTracking().Where(e => ids.Contains(e.Id))
            .Select(e => new { e.Id, e.UniversityId, e.Program, e.EnrolledOn })
            .ToListAsync();
        // The table of the agent the share is owed to, who isn't always the student's (R03-03).
        var agents = await Commissions.AgentShares.AgentsAsync(db, ids);
        return await AgreedAsync(db, facts.Where(f => agents.GetValueOrDefault(f.Id) is not null)
            .Select(f => new ShareFacts(f.Id, agents[f.Id]!.Value, f.UniversityId, f.Program, f.EnrolledOn)).ToList());
    }

    /// <summary>
    /// For each registration, the most specific line in force on its day: the program's, then the university's, then
    /// the line for everything; among equals, the newest. Registrations no line covers are left out.
    /// </summary>
    public static async Task<Dictionary<Guid, AgreedOutcome>> AgreedAsync(EverestDbContext db, IReadOnlyCollection<ShareFacts> facts)
    {
        var agentIds = facts.Select(f => f.AgentId).Distinct().ToList();
        var rates = await db.AgentRates.AsNoTracking().Where(r => agentIds.Contains(r.AgentId)).ToListAsync();
        if (rates.Count == 0)
        {
            return [];
        }

        var ids = facts.Select(f => f.EnrollmentId).ToList();
        var applications = (await db.Applications.AsNoTracking()
                .Where(a => a.EnrollmentId != null && ids.Contains(a.EnrollmentId.Value))
                .Select(a => new { EnrollmentId = a.EnrollmentId!.Value, a.ProgramId, a.Fee })
                .ToListAsync())
            .ToDictionary(a => a.EnrollmentId);
        // A registration entered by hand names its program in words: the catalog's program of that name, if there is one.
        var programIds = rates.Select(r => r.ProgramId).OfType<Guid>().Distinct().ToList();
        var catalog = await db.Programs.AsNoTracking().Where(p => programIds.Contains(p.Id))
            .Select(p => new { p.Id, p.UniversityId, p.Name }).ToListAsync();

        var chosen = new Dictionary<Guid, AgentRate>();
        foreach (var f in facts)
        {
            // The same name can be a bachelor's and a master's program: a line for either covers a registration named so.
            List<Guid> named = applications.TryGetValue(f.EnrollmentId, out var application)
                ? [application.ProgramId]
                : catalog.Where(p => p.UniversityId == f.UniversityId
                    && string.Equals(p.Name, f.Program?.Trim(), StringComparison.OrdinalIgnoreCase)).Select(p => p.Id).ToList();
            var rate = rates
                .Where(r => r.AgentId == f.AgentId && r.Covers(f.EnrolledOn)
                    && (r.UniversityId is null || r.UniversityId == f.UniversityId)
                    && (r.ProgramId is null || named.Contains(r.ProgramId.Value)))
                .OrderByDescending(r => r.Specificity).ThenByDescending(r => r.StartsOn).ThenByDescending(r => r.CreatedAt)
                .FirstOrDefault();
            if (rate is not null)
            {
                chosen[f.EnrollmentId] = rate;
            }
        }

        var needEverest = chosen.Where(c => c.Value.Kind == AgentRateKind.PercentOfEverest).Select(c => c.Key).ToList();
        var everest = needEverest.Count > 0 ? await Commissions.AgentShares.EverestAsync(db, needEverest) : [];
        return chosen.ToDictionary(c => c.Key, c =>
        {
            var rate = c.Value;
            switch (rate.Kind)
            {
                case AgentRateKind.Fixed:
                    return new AgreedOutcome(rate, new Money(rate.Value, rate.Currency!.Value), null);
                case AgentRateKind.PercentOfEverest:
                    return everest.TryGetValue(c.Key, out var side)
                        ? new AgreedOutcome(rate, Part(side.Commission.Net, rate.Value, side.Commission.Currency), null)
                        : new AgreedOutcome(rate, null, "everest");
                default:
                    return applications.TryGetValue(c.Key, out var application)
                        ? new AgreedOutcome(rate, Part(application.Fee.Amount, rate.Value, application.Fee.Currency), null)
                        : new AgreedOutcome(rate, null, "fee");
            }
        });
    }

    private static Money Part(decimal of, decimal percent, Currency currency) =>
        new(Math.Round(of * percent / 100, 2, MidpointRounding.AwayFromZero), currency);

    /// <summary>The share entered isn't what the table gives, and nobody said why.</summary>
    public static bool NeedsReason(Money share, AgreedOutcome? agreed, string? reason) =>
        agreed?.Amount is { } amount && (amount.Amount != share.Amount || amount.Currency != share.Currency)
        && string.IsNullOrWhiteSpace(reason);

    public const string ReasonMessage = "This isn't what the agent's commission table gives. Say why.";

    /// <summary>Keeps the table's answer and the reason next to the share just entered.</summary>
    public static void Keep(Commission commission, AgreedOutcome? agreed, string? reason) =>
        commission.CompareWithAgreed(agreed?.Amount, agreed?.Rate.Kind, agreed?.Rate.Value, reason);
}
