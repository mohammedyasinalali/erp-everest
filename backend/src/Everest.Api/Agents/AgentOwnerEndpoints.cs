using System.Globalization;
using Everest.Api.Auth;
using Everest.Api.Common;
using Everest.Api.Notifications;
using Everest.Domain.Agents;
using Everest.Domain.Common;
using Everest.Domain.Notifications;
using Everest.Infrastructure.Identity;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Everest.Api.Agents;

/// <summary>
/// Who is responsible for an agent's account, and moving it to someone else (R03-04): the department
/// manager asks, the deputy (or the CEO) reviews. Each owner's period is kept.
/// </summary>
internal static class AgentOwnerEndpoints
{
    public static void MapAgentOwnerEndpoints(this RouteGroupBuilder agents, IEndpointRouteBuilder api)
    {
        agents.MapGet("/owners", OwnersAsync);
        agents.MapPost("/{id:guid}/transfers", RequestAsync).RequireAuthorization(Policies.For(Permissions.TransferAgents));

        var transfers = api.MapGroup("/agent-transfers").WithTags("Agents")
            .RequireAuthorization(Policies.For(Permissions.ApproveAgentTransfers));
        transfers.MapGet("/", PendingAsync);
        transfers.MapPost("/{id:guid}/approve", ApproveAsync);
        transfers.MapPost("/{id:guid}/reject", RejectAsync);
    }

    /// <summary>Employees who can own an agent's account.</summary>
    private static async Task<Ok<List<OwnerOption>>> OwnersAsync(EverestDbContext db) =>
        TypedResults.Ok(await db.Users.AsNoTracking()
            .Where(u => u.IsActive && u.AgentId == null && u.Position != null)
            .OrderBy(u => u.FullName)
            .Select(u => new OwnerOption(u.Id, u.FullName, u.Position))
            .ToListAsync());

    private static async Task<Results<Ok<AgentProfile>, NotFound, ValidationProblem, ProblemHttpResult>> RequestAsync(
        Guid id, RequestTransferRequest request, HttpContext http, EverestDbContext db, CompanyClock clock, Notifier notifier)
    {
        var agent = await db.Agents.Include(a => a.Owners).Include(a => a.Market).SingleOrDefaultAsync(a => a.Id == id);
        if (agent is null)
        {
            return TypedResults.NotFound();
        }

        if (!await AgentEndpoints.IsOwnerCandidateAsync(db, request.ToOwnerId))
        {
            return Problems.Validation("toOwnerId", "Pick an active company employee.");
        }

        AgentTransfer transfer;
        try
        {
            transfer = agent.RequestTransfer(request.ToOwnerId, request.Reason, request.AppliesFromYear, http.User.UserId(), clock.Now);

            // The deputy and the CEO are the reviewers: what they ask for takes effect at once.
            if (http.User.Can(Permissions.ApproveAgentTransfers))
            {
                agent.ApproveTransfer(transfer, http.User.UserId(), clock.Now);
            }
        }
        catch (DomainException ex)
        {
            return Problems.Validation("transfer", ex);
        }

        db.AgentTransfers.Add(transfer);
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { ConstraintName: "ux_agent_transfers_one_pending" })
        {
            return Problems.Conflict("transfer_pending", "A transfer of this account is already waiting for review.");
        }

        var data = await DataAsync(db, agent, transfer);
        if (transfer.Status == AgentTransferStatus.Pending)
        {
            await notifier.ToPositionsAsync([Positions.Deputy], NotificationType.AgentTransferRequested, data, Link(agent.Id), http.User.UserId());
        }
        else
        {
            await notifier.ToUsersAsync(Others(transfer, http.User.UserId()), NotificationType.AgentTransferReviewed, data, Link(agent.Id));
        }

        return TypedResults.Ok(await AgentEndpoints.StaffProfileAsync(agent, db, clock.Today, http.User));
    }

    private static async Task<Ok<List<AgentTransferRow>>> PendingAsync(EverestDbContext db)
    {
        var pending = await db.AgentTransfers.AsNoTracking().Include(t => t.Agent)
            .Where(t => t.Status == AgentTransferStatus.Pending)
            .OrderBy(t => t.RequestedAt)
            .ToListAsync();
        var names = await AgentEndpoints.OwnerNamesAsync(
            db, pending.SelectMany(t => new[] { t.FromOwnerId, (Guid?)t.ToOwnerId, t.RequestedById }));
        return TypedResults.Ok(pending.Select(t => AgentEndpoints.ToRow(t, t.Agent.FullName, names)).ToList());
    }

    private static Task<Results<Ok<AgentProfile>, NotFound, ValidationProblem, ProblemHttpResult>> ApproveAsync(
        Guid id, ReviewTransferRequest? request, HttpContext http, EverestDbContext db, CompanyClock clock, Notifier notifier) =>
        ReviewAsync(id, http, db, clock, notifier, (agent, transfer, reviewer) => agent.ApproveTransfer(transfer, reviewer, clock.Now, request?.Note));

    private static Task<Results<Ok<AgentProfile>, NotFound, ValidationProblem, ProblemHttpResult>> RejectAsync(
        Guid id, ReviewTransferRequest? request, HttpContext http, EverestDbContext db, CompanyClock clock, Notifier notifier) =>
        ReviewAsync(id, http, db, clock, notifier, (_, transfer, reviewer) => Agent.RejectTransfer(transfer, reviewer, clock.Now, request?.Note));

    private static async Task<Results<Ok<AgentProfile>, NotFound, ValidationProblem, ProblemHttpResult>> ReviewAsync(
        Guid id, HttpContext http, EverestDbContext db, CompanyClock clock, Notifier notifier, Action<Agent, AgentTransfer, Guid> review)
    {
        var transfer = await db.AgentTransfers.Include(t => t.Agent).ThenInclude(a => a.Owners)
            .Include(t => t.Agent).ThenInclude(a => a.Market).SingleOrDefaultAsync(t => t.Id == id);
        if (transfer is null)
        {
            return TypedResults.NotFound();
        }

        if (transfer.Status != AgentTransferStatus.Pending)
        {
            return Problems.Conflict("already_reviewed", "This transfer was already reviewed.");
        }

        try
        {
            review(transfer.Agent, transfer, http.User.UserId());
            await db.SaveChangesAsync();
        }
        catch (DomainException ex)
        {
            return Problems.Validation("transfer", ex);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Problems.Conflict("already_reviewed", "This transfer was already reviewed.");
        }

        await notifier.ToUsersAsync(
            Others(transfer, http.User.UserId()),
            NotificationType.AgentTransferReviewed,
            await DataAsync(db, transfer.Agent, transfer),
            Link(transfer.AgentId));
        return TypedResults.Ok(await AgentEndpoints.StaffProfileAsync(transfer.Agent, db, clock.Today, http.User));
    }

    /// <summary>The one who asked and the old and new owners, minus whoever just acted.</summary>
    private static List<Guid> Others(AgentTransfer t, Guid actor) =>
        new[] { (Guid?)t.RequestedById, t.FromOwnerId, t.ToOwnerId }.OfType<Guid>().Where(x => x != actor).Distinct().ToList();

    private static string Link(Guid agentId) => $"/agents/{agentId}";

    private static async Task<Dictionary<string, string>> DataAsync(EverestDbContext db, Agent agent, AgentTransfer t)
    {
        var names = await AgentEndpoints.OwnerNamesAsync(db, [t.FromOwnerId, t.ToOwnerId]);
        return new()
        {
            ["agent"] = agent.FullName,
            ["from"] = t.FromOwnerId is { } f ? names.GetValueOrDefault(f, "") : "",
            ["to"] = names.GetValueOrDefault(t.ToOwnerId, ""),
            ["status"] = t.Status.ToString(),
            ["year"] = t.AppliesFromYear.ToString(CultureInfo.InvariantCulture),
        };
    }
}
