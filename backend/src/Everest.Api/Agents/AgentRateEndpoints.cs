using System.ComponentModel.DataAnnotations;
using Everest.Api.Auth;
using Everest.Api.Common;
using Everest.Api.Students;
using Everest.Domain.Agents;
using Everest.Domain.Common;
using Everest.Infrastructure.Identity;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Agents;

public record AgentRateRow(
    Guid Id, NamedRef? University, NamedRef? Program, AgentRateKind Kind, decimal Value, Currency? Currency,
    DateOnly StartsOn, DateOnly? EndsOn, string? Note);

public record SaveAgentRateRequest(
    Guid? UniversityId,
    Guid? ProgramId,
    AgentRateKind Kind,
    decimal Value,
    Currency? Currency,
    DateOnly StartsOn,
    DateOnly? EndsOn,
    [MaxLength(AgentRate.MaxNoteLength)] string? Note);

/// <summary>What the agent's table gives for a registration: the line's kind and value, and the amount when it can be worked out.</summary>
public record AgreedShare(AgentRateKind Kind, decimal Rate, MoneyDto? Amount, string? Unknown);

/// <summary>Each agent's own commission table. The market scope of the agents group applies to every route here.</summary>
internal static class AgentRateEndpoints
{
    public static void MapAgentRateEndpoints(this RouteGroupBuilder agents)
    {
        var manage = Policies.For(Permissions.ManageAgents);
        agents.MapGet("/{id:guid}/rates", ListAsync);
        agents.MapGet("/{id:guid}/rates/match", MatchAsync);
        agents.MapPost("/{id:guid}/rates", AddAsync).RequireAuthorization(manage);
        agents.MapPut("/{id:guid}/rates/{rateId:guid}", ChangeAsync).RequireAuthorization(manage);
        agents.MapDelete("/{id:guid}/rates/{rateId:guid}", RemoveAsync).RequireAuthorization(manage);
    }

    private static async Task<Results<Ok<List<AgentRateRow>>, NotFound, ForbidHttpResult>> ListAsync(Guid id, HttpContext http, EverestDbContext db)
    {
        if (await db.Agents.AsNoTracking().SingleOrDefaultAsync(a => a.Id == id) is not { } agent)
        {
            return TypedResults.NotFound();
        }

        return AgentRates.CanSee(http.User, agent) ? TypedResults.Ok(await AgentRates.RowsAsync(db, id)) : TypedResults.Forbid();
    }

    /// <summary>What the table would give for a registration that isn't made yet, for the registration form.</summary>
    private static async Task<Results<Ok<AgreedShare>, NoContent, NotFound, ForbidHttpResult>> MatchAsync(
        Guid id, Guid universityId, string? program, DateOnly on, HttpContext http, EverestDbContext db)
    {
        if (await db.Agents.AsNoTracking().SingleOrDefaultAsync(a => a.Id == id) is not { } agent)
        {
            return TypedResults.NotFound();
        }

        if (!AgentRates.CanSee(http.User, agent))
        {
            return TypedResults.Forbid();
        }

        var facts = new ShareFacts(Guid.Empty, id, universityId, program, on);
        return (await AgentRates.AgreedAsync(db, [facts])).GetValueOrDefault(Guid.Empty) is { } agreed
            ? TypedResults.Ok(agreed.ToDto())
            : TypedResults.NoContent();
    }

    private static async Task<Results<Ok<List<AgentRateRow>>, NotFound, ValidationProblem>> AddAsync(
        Guid id, SaveAgentRateRequest request, EverestDbContext db)
    {
        if (!await db.Agents.AnyAsync(a => a.Id == id))
        {
            return TypedResults.NotFound();
        }

        if (await ProblemAsync(request, db) is { } problem)
        {
            return problem;
        }

        try
        {
            db.AgentRates.Add(new AgentRate(
                id, request.UniversityId, request.ProgramId, request.Kind, request.Value, request.Currency,
                request.StartsOn, request.EndsOn, request.Note));
        }
        catch (DomainException ex)
        {
            return Problems.Validation("value", ex);
        }

        await db.SaveChangesAsync();
        return TypedResults.Ok(await AgentRates.RowsAsync(db, id));
    }

    private static async Task<Results<Ok<List<AgentRateRow>>, NotFound, ValidationProblem>> ChangeAsync(
        Guid id, Guid rateId, SaveAgentRateRequest request, EverestDbContext db)
    {
        if (await db.AgentRates.SingleOrDefaultAsync(r => r.Id == rateId && r.AgentId == id) is not { } rate)
        {
            return TypedResults.NotFound();
        }

        if (await ProblemAsync(request, db) is { } problem)
        {
            return problem;
        }

        try
        {
            rate.Update(
                request.UniversityId, request.ProgramId, request.Kind, request.Value, request.Currency,
                request.StartsOn, request.EndsOn, request.Note);
        }
        catch (DomainException ex)
        {
            return Problems.Validation("value", ex);
        }

        await db.SaveChangesAsync();
        return TypedResults.Ok(await AgentRates.RowsAsync(db, id));
    }

    /// <summary>Shares already entered keep what the table gave them: removing a line changes only what comes after.</summary>
    private static async Task<Results<Ok<List<AgentRateRow>>, NotFound>> RemoveAsync(Guid id, Guid rateId, EverestDbContext db)
    {
        if (await db.AgentRates.SingleOrDefaultAsync(r => r.Id == rateId && r.AgentId == id) is not { } rate)
        {
            return TypedResults.NotFound();
        }

        db.AgentRates.Remove(rate);
        await db.SaveChangesAsync();
        return TypedResults.Ok(await AgentRates.RowsAsync(db, id));
    }

    /// <summary>Each mistake under its own field, so the form shows it there.</summary>
    private static async Task<ValidationProblem?> ProblemAsync(SaveAgentRateRequest request, EverestDbContext db)
    {
        if (request.Value <= 0)
        {
            return Problems.Validation("value", "The commission must be more than zero.");
        }

        if (request.Kind == AgentRateKind.Fixed && request.Currency is null)
        {
            return Problems.Validation("currency", "A set amount needs its currency.");
        }

        if (request.Kind != AgentRateKind.Fixed && request.Value > 100)
        {
            return Problems.Validation("value", "A percentage can't be more than 100.");
        }

        if (request.EndsOn < request.StartsOn)
        {
            return Problems.Validation("endsOn", "The last day can't be before the first.");
        }

        if (request.UniversityId is { } universityId && !await db.Universities.AnyAsync(u => u.Id == universityId))
        {
            return Problems.Validation("universityId", "Choose a university from the list.");
        }

        if (request.ProgramId is { } programId
            && !await db.Programs.AnyAsync(p => p.Id == programId && p.UniversityId == request.UniversityId))
        {
            return Problems.Validation("programId", "Choose one of this university's programs.");
        }

        return null;
    }
}
