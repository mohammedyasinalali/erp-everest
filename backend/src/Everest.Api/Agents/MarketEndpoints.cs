using System.ComponentModel.DataAnnotations;
using Everest.Api.Auth;
using Everest.Api.Common;
using Everest.Domain.Agents;
using Everest.Domain.Common;
using Everest.Infrastructure.Identity;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Everest.Api.Agents;

/// <summary>A market's name in each of the app's languages.</summary>
public record MarketRef(Guid Id, string NameAr, string NameEn, string NameTr)
{
    public static MarketRef Of(Market market) => new(market.Id, market.NameAr, market.NameEn, market.NameTr);
}

public record MarketRow(
    Guid Id,
    string NameAr,
    string NameEn,
    string NameTr,
    bool IsActive,
    bool IsFounder,
    /// <summary>The signed-in user may put an agent in it.</summary>
    bool CanAddAgents,
    /// <summary>How many agents and employees it has, for the management; null for everyone else.</summary>
    int? Agents = null,
    int? Employees = null);

public record SaveMarketRequest(
    [Required, MaxLength(100)] string NameAr,
    [Required, MaxLength(100)] string NameEn,
    [Required, MaxLength(100)] string NameTr,
    bool IsActive = true);

/// <summary>The company's markets (R03-02): the management adds, renames and closes them.</summary>
internal static class MarketEndpoints
{
    public static void MapMarketEndpoints(this IEndpointRouteBuilder api)
    {
        var markets = api.MapGroup("/markets").WithTags("Agents").RequireAuthorization(Policies.Staff);
        markets.MapGet("/", ListAsync);
        markets.MapPost("/", CreateAsync).RequireAuthorization(Policies.Admin);
        markets.MapPut("/{id:guid}", UpdateAsync).RequireAuthorization(Policies.Admin);
    }

    /// <summary>Whether the user may put an agent in this market: one of theirs, and the founder's only the CEO and the deputy.</summary>
    internal static bool CanAddAgents(HttpContext http, Market market) =>
        market.IsActive
        && MarketScope.For(http.User).WorksIn(market.Id)
        && (!market.IsFounder || http.User.Can(Permissions.ApproveAgentTransfers));

    private static async Task<Ok<List<MarketRow>>> ListAsync(HttpContext http, EverestDbContext db)
    {
        var scope = MarketScope.For(http.User);
        var markets = await db.Markets.AsNoTracking().OrderBy(m => m.IsFounder).ThenBy(m => m.CreatedAt).ThenBy(m => m.Id).ToListAsync();
        if (scope.IsLimited)
        {
            return TypedResults.Ok(markets.Where(m => scope.WorksIn(m.Id)).Select(m => Row(http, m)).ToList());
        }

        var agents = await db.Agents.Where(a => a.MarketId != null).GroupBy(a => a.MarketId!.Value)
            .Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count);
        var employees = await db.UserMarkets.Where(m => db.Users.Any(u => u.Id == m.UserId && u.IsActive)).GroupBy(m => m.MarketId)
            .Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count);
        return TypedResults.Ok(markets.Select(m => Row(http, m) with
        {
            Agents = agents.GetValueOrDefault(m.Id),
            Employees = employees.GetValueOrDefault(m.Id),
        }).ToList());
    }

    private static MarketRow Row(HttpContext http, Market m) =>
        new(m.Id, m.NameAr, m.NameEn, m.NameTr, m.IsActive, m.IsFounder, CanAddAgents(http, m));

    private static async Task<Results<Created<MarketRow>, ValidationProblem, ProblemHttpResult>> CreateAsync(
        SaveMarketRequest request, HttpContext http, EverestDbContext db)
    {
        try
        {
            var market = new Market(request.NameAr, request.NameEn, request.NameTr);
            market.SetActive(request.IsActive);
            db.Markets.Add(market);
            await db.SaveChangesAsync();
            return TypedResults.Created($"/api/markets/{market.Id}", Row(http, market));
        }
        catch (DomainException ex)
        {
            return Problems.Validation("market", ex);
        }
        catch (DbUpdateException ex) when (Clash(ex) is { } clash)
        {
            return clash;
        }
    }

    private static async Task<Results<Ok<MarketRow>, NotFound, ValidationProblem, ProblemHttpResult>> UpdateAsync(
        Guid id, SaveMarketRequest request, HttpContext http, EverestDbContext db)
    {
        var market = await db.Markets.SingleOrDefaultAsync(m => m.Id == id);
        if (market is null)
        {
            return TypedResults.NotFound();
        }

        try
        {
            market.Rename(request.NameAr, request.NameEn, request.NameTr);
            market.SetActive(request.IsActive);
            await db.SaveChangesAsync();
            return TypedResults.Ok(Row(http, market));
        }
        catch (DomainException ex)
        {
            return Problems.Validation("market", ex);
        }
        catch (DbUpdateException ex) when (Clash(ex) is { } clash)
        {
            return clash;
        }
    }

    /// <summary>Another market already has one of the names; the field says which.</summary>
    private static ProblemHttpResult? Clash(DbUpdateException ex) =>
        ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: { } index }
            ? Problems.Conflict("duplicate_name", "Another market has this name.", new Dictionary<string, object?>
            {
                ["field"] = index.EndsWith("name_ar", StringComparison.Ordinal) ? "nameAr"
                    : index.EndsWith("name_en", StringComparison.Ordinal) ? "nameEn" : "nameTr",
            })
            : null;
}
