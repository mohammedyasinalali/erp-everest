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

namespace Everest.Api.Agents;

/// <summary>Agents screens for company staff (list, summary cards, profile, add/edit, suspend).</summary>
internal static class AgentEndpoints
{
    public static RouteGroupBuilder MapAgentEndpoints(this IEndpointRouteBuilder api)
    {
        var agents = api.MapGroup("/agents").WithTags("Agents").RequireAuthorization(Policies.Staff);

        agents.MapGet("/", ListAsync);
        agents.MapGet("/summary", SummaryAsync);
        agents.MapGet("/{id:guid}", GetAsync).AuditView("Agent");
        agents.MapPost("/", CreateAsync).RequireAuthorization(Policies.For(Permissions.CreateAgents));
        agents.MapPut("/{id:guid}", UpdateAsync);
        agents.MapPost("/{id:guid}/suspend", (Guid id, EverestDbContext db, UserManager<ApplicationUser> users) =>
            SetStatusAsync(id, AgentStatus.Suspended, db, users));
        agents.MapPost("/{id:guid}/activate", (Guid id, EverestDbContext db, UserManager<ApplicationUser> users) =>
            SetStatusAsync(id, AgentStatus.Active, db, users));

        return agents;
    }

    private static async Task<Ok<List<AgentListItem>>> ListAsync(
        EverestDbContext db, CompanyClock clock, AgentListFilter filter = AgentListFilter.All, string? search = null)
    {
        var today = clock.Today;
        var missing = AgentQueries.MissingReceipt(today);

        var query = db.Agents.AsQueryable();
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
                Students = db.Students.Count(s => s.AgentId == a.Id),
                Missing = db.Installments.Where(i => i.Enrollment.Student.AgentId == a.Id).Count(missing),
                Pending = db.PaymentReceipts.Count(r =>
                    r.Status == ReceiptStatus.Pending && r.Installment.Enrollment.Student.AgentId == a.Id),
            })
            .ToListAsync();

        var ids = rows.Select(r => r.Id).ToList();
        var due = await DueCommissionsByAgentAsync(db, ids);

        return TypedResults.Ok(rows.Select(r => new AgentListItem(
            r.Id, r.FullName, r.City, r.Country, r.Phone, r.Status, r.Students, r.Missing, r.Pending,
            due.GetValueOrDefault(r.Id) ?? [])).ToList());
    }

    private static async Task<Ok<AgentsSummary>> SummaryAsync(EverestDbContext db, CompanyClock clock)
    {
        var today = clock.Today;
        var byStatus = await db.Agents.GroupBy(a => a.Status).Select(g => new { g.Key, Count = g.Count() }).ToListAsync();
        var missing = await db.Installments
            .Where(i => i.Enrollment.Student.AgentId != null)
            .Where(AgentQueries.MissingReceipt(today))
            .GroupBy(i => i.Enrollment.Student.AgentId)
            .Select(g => g.Count())
            .ToListAsync();
        var pending = await db.PaymentReceipts.CountAsync(r =>
            r.Status == ReceiptStatus.Pending && r.Installment.Enrollment.Student.AgentId != null);
        var due = await db.Commissions.Where(c => c.Status == CommissionStatus.Due).Select(c => c.Amount).ToListAsync();

        return TypedResults.Ok(new AgentsSummary(
            byStatus.FirstOrDefault(s => s.Key == AgentStatus.Active)?.Count ?? 0,
            byStatus.FirstOrDefault(s => s.Key == AgentStatus.Suspended)?.Count ?? 0,
            pending,
            missing.Sum(),
            missing.Count,
            MoneyTotals.Sum(due)));
    }

    private static async Task<Results<Ok<AgentProfile>, NotFound>> GetAsync(Guid id, EverestDbContext db, CompanyClock clock)
    {
        var agent = await db.Agents.AsNoTracking().SingleOrDefaultAsync(a => a.Id == id);
        if (agent is null)
        {
            return TypedResults.NotFound();
        }

        return TypedResults.Ok(await BuildProfileAsync(agent, db, clock.Today));
    }

    internal static async Task<AgentProfile> BuildProfileAsync(Agent agent, EverestDbContext db, DateOnly today)
    {
        var monthStart = new DateOnly(today.Year, today.Month, 1);
        var installments = db.InstallmentsOf(agent.Id);
        var commissions = await db.Commissions.Where(c => c.AgentId == agent.Id)
            .Select(c => new { c.Status, c.Amount }).ToListAsync();
        var due = commissions.Where(c => c.Status == CommissionStatus.Due).Select(c => c.Amount).ToList();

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
        SaveAgentRequest request, EverestDbContext db, CompanyClock clock)
    {
        try
        {
            var agent = new Agent(request.FullName, request.Country, request.City, request.Phone, request.Email);
            Apply(agent, request);
            db.Agents.Add(agent);
            await db.SaveChangesAsync();
            return TypedResults.Created($"/api/agents/{agent.Id}", await BuildProfileAsync(agent, db, clock.Today));
        }
        catch (DomainException ex)
        {
            return Problems.Validation("agent", ex.Message);
        }
    }

    private static async Task<Results<Ok<AgentProfile>, NotFound, ValidationProblem>> UpdateAsync(
        Guid id, SaveAgentRequest request, EverestDbContext db, CompanyClock clock)
    {
        var agent = await db.Agents.SingleOrDefaultAsync(a => a.Id == id);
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
            return Problems.Validation("agent", ex.Message);
        }

        await db.SaveChangesAsync();
        return TypedResults.Ok(await BuildProfileAsync(agent, db, clock.Today));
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
            .Where(c => c.Status == CommissionStatus.Due && agentIds.Contains(c.AgentId))
            .Select(c => new { c.AgentId, c.Amount })
            .ToListAsync();
        return rows.GroupBy(r => r.AgentId).ToDictionary(g => g.Key, g => MoneyTotals.Sum(g.Select(r => r.Amount)));
    }
}
