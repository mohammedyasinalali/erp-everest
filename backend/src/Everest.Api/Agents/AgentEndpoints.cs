using Everest.Api.Audit;
using Everest.Api.Auth;
using Everest.Api.Common;
using Everest.Domain.Agents;
using Everest.Domain.Common;
using Everest.Domain.Students;
using Everest.Infrastructure.Identity;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using Everest.Api.Students;

namespace Everest.Api.Agents;

/// <summary>Agents screens for company staff (list, summary cards, profile, add/edit, suspend).</summary>
internal static class AgentEndpoints
{
    public static RouteGroupBuilder MapAgentEndpoints(this IEndpointRouteBuilder api)
    {
        var agents = api.MapGroup("/agents").WithTags("Agents").RequireAuthorization(Policies.Staff)
            .AddEndpointFilter(MarketScope.Filter(MarketScope.OfAgent));

        agents.MapGet("/", ListAsync);
        agents.MapGet("/summary", SummaryAsync);
        agents.MapGet("/{id:guid}", GetAsync).AuditView("Agent");
        agents.MapPost("/", CreateAsync).RequireAuthorization(Policies.For(Permissions.CreateAgents));
        agents.MapPut("/{id:guid}", UpdateAsync).RequireAuthorization(Policies.For(Permissions.ManageAgents));
        agents.MapPost("/{id:guid}/suspend", (Guid id, EverestDbContext db, UserManager<ApplicationUser> users) =>
            SetStatusAsync(id, AgentStatus.Suspended, db, users)).RequireAuthorization(Policies.For(Permissions.ManageAgents));
        agents.MapPost("/{id:guid}/activate", (Guid id, EverestDbContext db, UserManager<ApplicationUser> users) =>
            SetStatusAsync(id, AgentStatus.Active, db, users)).RequireAuthorization(Policies.For(Permissions.ManageAgents));

        return agents;
    }

    private static async Task<Ok<List<AgentListItem>>> ListAsync(
        HttpContext http, EverestDbContext db, CompanyClock clock, AgentListFilter filter = AgentListFilter.All, string? search = null) =>
        TypedResults.Ok(await RowsAsync(db, MarketScope.For(http.User), clock.Today, filter, search));

    /// <summary>The agents this user sees, filtered: the list on screen and its export.</summary>
    public static async Task<List<AgentListItem>> RowsAsync(
        EverestDbContext db, MarketScope scope, DateOnly today, AgentListFilter filter, string? search)
    {
        var missing = AgentQueries.MissingReceipt(today);
        var query = scope.Listed(db.Agents);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = $"%{search.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_")}%";
            query = query.Where(a =>
                EF.Functions.ILike(a.FullName, pattern)
                || EF.Functions.ILike(a.City, pattern)
                || EF.Functions.ILike(a.Country, pattern)
                || EF.Functions.ILike(a.Phone, pattern));
        }

        query = filter switch
        {
            AgentListFilter.Active => query.Where(a => a.Status == AgentStatus.Active),
            AgentListFilter.Suspended => query.Where(a => a.Status == AgentStatus.Suspended),
            AgentListFilter.MissingReceipts => query.Where(a =>
                db.Installments.Where(i => i.Enrollment.Student.AgentId == a.Id).Any(missing)),
            _ => query,
        };

        var rows = await query
            .OrderBy(a => a.FullName)
            .Select(a => new
            {
                a.Id,
                a.FullName,
                a.City,
                a.Country,
                a.Phone,
                a.Status,
                a.Market,
                a.OwnerId,
                Students = db.Students.Count(s => s.AgentId == a.Id),
                Missing = db.Installments.Where(i => i.Enrollment.Student.AgentId == a.Id).Count(missing),
                Pending = db.PaymentReceipts.Count(r =>
                    r.Status == ReceiptStatus.Pending && r.Installment.Enrollment.Student.AgentId == a.Id),
            })
            .ToListAsync();

        var ids = rows.Select(r => r.Id).ToList();
        var due = await DueCommissionsByAgentAsync(db, ids);
        var owners = await OwnerNamesAsync(db, rows.Select(r => r.OwnerId));

        return rows.Select(r =>
        {
            var owner = r.OwnerId is { } o && owners.TryGetValue(o, out var name) ? new NamedRef(o, name) : null;

            var market = r.Market is null ? null : MarketRef.Of(r.Market);

            // Another market: name and owner only (R03-02).
            return scope.SeesFully(r.Market?.Id, r.OwnerId)
                ? new AgentListItem(
                    r.Id, r.FullName, r.City, r.Country, r.Phone, r.Status, r.Students, r.Missing, r.Pending,
                    due.GetValueOrDefault(r.Id) ?? [], market, owner)
                : new AgentListItem(r.Id, r.FullName, "", "", "", r.Status, 0, 0, 0, [], market, owner, Limited: true);
        }).ToList();
    }

    private static async Task<Ok<AgentsSummary>> SummaryAsync(HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        var today = clock.Today;
        var scope = MarketScope.For(http.User);
        var byStatus = await scope.Agents(db.Agents).GroupBy(a => a.Status).Select(g => new { g.Key, Count = g.Count() }).ToListAsync();
        var missing = await scope.Installments(db.Installments, db)
            .Where(i => i.Enrollment.Student.AgentId != null)
            .Where(AgentQueries.MissingReceipt(today))
            .GroupBy(i => i.Enrollment.Student.AgentId)
            .Select(g => g.Count())
            .ToListAsync();
        var pending = await scope.Receipts(db.PaymentReceipts, db).CountAsync(r =>
            r.Status == ReceiptStatus.Pending && r.Installment.Enrollment.Student.AgentId != null);
        var due = await scope.Commissions(db.Commissions, db).Where(c => Commissions.AgentShares.Owed.Contains(c.Status))
            .Select(c => new { c.Amount.Currency, Left = c.Amount.Amount - c.Settled }).ToListAsync();

        return TypedResults.Ok(new AgentsSummary(
            byStatus.FirstOrDefault(s => s.Key == AgentStatus.Active)?.Count ?? 0,
            byStatus.FirstOrDefault(s => s.Key == AgentStatus.Suspended)?.Count ?? 0,
            pending,
            missing.Sum(),
            missing.Count,
            MoneyTotals.Sum(due.Select(c => new Money(c.Left, c.Currency)))));
    }

    private static async Task<Results<Ok<AgentProfile>, NotFound>> GetAsync(
        Guid id, HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        var agent = await db.Agents.AsNoTracking().Include(a => a.Owners).Include(a => a.Market).SingleOrDefaultAsync(a => a.Id == id);
        if (agent is null)
        {
            return TypedResults.NotFound();
        }

        return TypedResults.Ok(await StaffProfileAsync(agent, db, clock.Today, http.User));
    }

    /// <summary>The profile with the account's owner, its history and any transfer waiting (staff only).</summary>
    internal static async Task<AgentProfile> StaffProfileAsync(Agent agent, EverestDbContext db, DateOnly today, ClaimsPrincipal user)
    {
        var profile = await BuildProfileAsync(agent, db, today);
        var pending = await db.AgentTransfers.AsNoTracking()
            .Where(t => t.AgentId == agent.Id && t.Status == AgentTransferStatus.Pending)
            .ToListAsync();
        var ids = agent.Owners.SelectMany(o => new[] { (Guid?)o.OwnerId, o.ApprovedById })
            .Concat(pending.SelectMany(t => new[] { t.FromOwnerId, (Guid?)t.ToOwnerId, t.RequestedById }))
            .Append(agent.OwnerId);
        var names = await OwnerNamesAsync(db, ids);
        NamedRef? Ref(Guid? id) => id is { } x && names.TryGetValue(x, out var n) ? new NamedRef(x, n) : null;

        var scope = MarketScope.For(user);
        return profile with
        {
            Market = agent.Market is null ? null : MarketRef.Of(agent.Market),
            Owner = Ref(agent.OwnerId),
            Owners = agent.Owners.OrderByDescending(o => o.StartedAt)
                .Select(o => new AgentOwnerRow(
                    Ref(o.OwnerId)!, o.StartedAt, o.EndedAt, o.Reason, o.AppliesFromYear, Ref(o.ApprovedById)?.Name))
                .ToList(),
            PendingTransfer = pending.Select(t => ToRow(t, agent.FullName, names)).FirstOrDefault(),
            CanTransfer = user.Can(Permissions.TransferAgents) && scope.SeesFully(agent.MarketId, agent.OwnerId),
            CanApproveTransfer = user.Can(Permissions.ApproveAgentTransfers),
            CanChangeMarket = user.Can(Permissions.ApproveAgentTransfers),
        };
    }

    internal static AgentTransferRow ToRow(AgentTransfer t, string agentName, Dictionary<Guid, string> names)
    {
        NamedRef? Ref(Guid? id) => id is { } x && names.TryGetValue(x, out var n) ? new NamedRef(x, n) : null;
        return new AgentTransferRow(
            t.Id, t.AgentId, agentName, Ref(t.FromOwnerId), Ref(t.ToOwnerId)!, t.Reason, t.AppliesFromYear,
            Ref(t.RequestedById)?.Name ?? "", t.RequestedAt, t.Status, Ref(t.ReviewedById)?.Name, t.ReviewedAt, t.ReviewNote);
    }

    internal static async Task<Dictionary<Guid, string>> OwnerNamesAsync(EverestDbContext db, IEnumerable<Guid?> ids)
    {
        var wanted = ids.OfType<Guid>().Distinct().ToList();
        return wanted.Count == 0
            ? []
            : await db.Users.Where(u => wanted.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName);
    }

    internal static async Task<AgentProfile> BuildProfileAsync(Agent agent, EverestDbContext db, DateOnly today)
    {
        var monthStart = new DateOnly(today.Year, today.Month, 1);
        var installments = db.InstallmentsOf(agent.Id);
        var commissions = await db.Commissions.Where(c => c.AgentId == agent.Id)
            .Select(c => new { c.Status, c.Amount, c.Settled }).ToListAsync();
        var due = commissions.Where(c => Commissions.AgentShares.Owed.Contains(c.Status))
            .Select(c => new Money(c.Amount.Amount - c.Settled, c.Amount.Currency)).ToList();

        return new AgentProfile(
            agent.Id,
            agent.FullName,
            agent.Country,
            agent.City,
            agent.Phone,
            agent.Email,
            agent.Status,
            agent.ContractStartsOn,
            agent.ContractEndsOn,
            agent.Notes,
            await db.Users.Where(u => u.AgentId == agent.Id).Select(u => u.Email).SingleOrDefaultAsync(),
            await db.Students.CountAsync(s => s.AgentId == agent.Id),
            await db.Enrollments.CountAsync(e => e.Student.AgentId == agent.Id && e.EnrolledOn >= monthStart),
            await installments.CountAsync(AgentQueries.MissingReceipt(today)),
            await db.PendingReceiptsOf(agent.Id).CountAsync(),
            due.Count,
            MoneyTotals.Sum(due),
            await installments.CountAsync(),
            await db.AgentDocuments.CountAsync(d => d.AgentId == agent.Id),
            commissions.Count,
            agent.LogoFileId is not null);
    }

    private static async Task<Results<Created<AgentProfile>, ValidationProblem>> CreateAsync(
        SaveAgentRequest request, HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        // Agents are added to one's own markets; only the CEO and deputy touch the founder's (R03-01, R03-02).
        var allowed = (await db.Markets.ToListAsync()).Where(m => MarketEndpoints.CanAddAgents(http, m)).ToList();
        var market = request.MarketId is { } marketId
            ? allowed.SingleOrDefault(m => m.Id == marketId)
            : allowed is [var only] ? only : null;
        if (market is null)
        {
            return Problems.Validation("marketId", "Choose one of your markets.");
        }

        var ownerId = request.OwnerId ?? http.User.UserId();
        if (!await IsOwnerCandidateAsync(db, ownerId))
        {
            return Problems.Validation("ownerId", "Pick an active company employee.");
        }

        try
        {
            var agent = new Agent(request.FullName, request.Country, request.City, request.Phone, request.Email);
            Apply(agent, request);
            agent.MoveTo(market);
            agent.SetFirstOwner(ownerId, http.User.UserId(), clock.Now);
            db.Agents.Add(agent);
            await db.SaveChangesAsync();
            return TypedResults.Created($"/api/agents/{agent.Id}", await StaffProfileAsync(agent, db, clock.Today, http.User));
        }
        catch (DomainException ex)
        {
            return Problems.Validation("agent", ex);
        }
    }

    /// <summary>Who can own an agent's account: an active company account (not an agent's login).</summary>
    internal static Task<bool> IsOwnerCandidateAsync(EverestDbContext db, Guid userId) =>
        db.Users.AnyAsync(u => u.Id == userId && u.IsActive && u.AgentId == null && u.Position != null);

    private static async Task<Results<Ok<AgentProfile>, NotFound, ValidationProblem>> UpdateAsync(
        Guid id, SaveAgentRequest request, HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        var agent = await db.Agents.Include(a => a.Owners).Include(a => a.Market).SingleOrDefaultAsync(a => a.Id == id);
        if (agent is null)
        {
            return TypedResults.NotFound();
        }

        try
        {
            agent.UpdateContact(request.FullName, request.Country, request.City, request.Phone, request.Email);
            Apply(agent, request);
        }
        catch (DomainException ex)
        {
            return Problems.Validation("agent", ex);
        }

        // Moving an agent to another market is for the CEO and deputy. Left out (null), the market stays as it is.
        if (request.MarketId is { } marketId && marketId != agent.MarketId)
        {
            if (!http.User.Can(Permissions.ApproveAgentTransfers))
            {
                return Problems.Validation("marketId", "Only the CEO and the deputy move an agent to another market.");
            }

            if (await db.Markets.SingleOrDefaultAsync(m => m.Id == marketId && m.IsActive) is not { } market)
            {
                return Problems.Validation("marketId", "Choose a market that is open.");
            }

            agent.MoveTo(market);
        }

        await db.SaveChangesAsync();
        return TypedResults.Ok(await StaffProfileAsync(agent, db, clock.Today, http.User));
    }

    private static void Apply(Agent agent, SaveAgentRequest request)
    {
        agent.SetContract(request.ContractStartsOn, request.ContractEndsOn);
        agent.Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim();
    }

    private static async Task<Results<NoContent, NotFound>> SetStatusAsync(
        Guid id, AgentStatus status, EverestDbContext db, UserManager<ApplicationUser> users)
    {
        var agent = await db.Agents.SingleOrDefaultAsync(a => a.Id == id);
        if (agent is null)
        {
            return TypedResults.NotFound();
        }

        if (status == AgentStatus.Suspended)
        {
            agent.Suspend();
        }
        else
        {
            agent.Activate();
        }

        await db.SaveChangesAsync();

        // A suspended agent's open sessions must end too, not just future sign-ins.
        if (status == AgentStatus.Suspended
            && await db.Users.SingleOrDefaultAsync(u => u.AgentId == id) is { } login)
        {
            await users.UpdateSecurityStampAsync(login);
        }

        return TypedResults.NoContent();
    }

    private static async Task<Dictionary<Guid, List<MoneyDto>>> DueCommissionsByAgentAsync(EverestDbContext db, List<Guid> agentIds)
    {
        var rows = await db.Commissions
            .Where(c => Commissions.AgentShares.Owed.Contains(c.Status) && agentIds.Contains(c.AgentId))
            .Select(c => new { c.AgentId, c.Amount.Currency, Left = c.Amount.Amount - c.Settled })
            .ToListAsync();
        return rows.GroupBy(r => r.AgentId).ToDictionary(g => g.Key, g => MoneyTotals.Sum(g.Select(r => new Money(r.Left, r.Currency))));
    }
}
