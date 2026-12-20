using System.Security.Claims;
using Everest.Api.Auth;
using Everest.Domain.Agents;
using Everest.Domain.Applications;
using Everest.Domain.Students;
using Everest.Infrastructure.Identity;
using Everest.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Agents;

/// <summary>
/// What a market manager may see (R03-02, R11-04). Each market manager works only with their own
/// market: its agents, those agents' students and applications. Of the other market they see the
/// agents' names and owners only, and the founder's agents not at all. Everyone else is unaffected
/// (admissions and finance need the whole picture for their work).
/// </summary>
internal sealed class MarketScope
{
    private MarketScope(AgentPortfolio? market) => Market = market;

    /// <summary>The market manager's own market; null when the user isn't limited.</summary>
    public AgentPortfolio? Market { get; }

    public bool IsLimited => Market is not null;

    /// <summary>The other market, whose agents a market manager sees by name and owner only.</summary>
    public AgentPortfolio? OtherMarket => Market switch
    {
        AgentPortfolio.Arab => AgentPortfolio.Iranian,
        AgentPortfolio.Iranian => AgentPortfolio.Arab,
        _ => null,
    };

    public static MarketScope For(ClaimsPrincipal user) => new(user.Position() switch
    {
        Positions.ArabMarketManager => AgentPortfolio.Arab,
        Positions.IranianMarketManager => AgentPortfolio.Iranian,
        _ => null,
    });

    public bool SeesFully(AgentPortfolio? portfolio) => !IsLimited || portfolio == Market;

    /// <summary>Agents shown in full.</summary>
    public IQueryable<Agent> Agents(IQueryable<Agent> agents)
    {
        var market = Market;
        return market is null ? agents : agents.Where(a => a.Portfolio == market);
    }

    /// <summary>Agents listed at all: in full, or (the other market) by name and owner only.</summary>
    public IQueryable<Agent> Listed(IQueryable<Agent> agents)
    {
        var (market, other) = (Market, OtherMarket);
        return market is null ? agents : agents.Where(a => a.Portfolio == market || a.Portfolio == other);
    }

    /// <summary>Students of agents in the user's market; direct students belong to no market.</summary>
    public IQueryable<Student> Students(IQueryable<Student> students)
    {
        var market = Market;
        return market is null ? students : students.Where(s => s.Agent != null && s.Agent.Portfolio == market);
    }

    public IQueryable<StudentApplication> Applications(IQueryable<StudentApplication> applications, EverestDbContext db)
    {
        var market = Market;
        return market is null
            ? applications
            : applications.Where(a => db.Agents.Any(g => g.Id == a.AgentId && g.Portfolio == market));
    }

    public IQueryable<Installment> Installments(IQueryable<Installment> installments)
    {
        var market = Market;
        return market is null
            ? installments
            : installments.Where(i => i.Enrollment.Student.Agent != null && i.Enrollment.Student.Agent.Portfolio == market);
    }

    public IQueryable<PaymentReceipt> Receipts(IQueryable<PaymentReceipt> receipts)
    {
        var market = Market;
        return market is null
            ? receipts
            : receipts.Where(r => r.Installment.Enrollment.Student.Agent != null
                                  && r.Installment.Enrollment.Student.Agent.Portfolio == market);
    }

    public IQueryable<Commission> Commissions(IQueryable<Commission> commissions)
    {
        var market = Market;
        return market is null ? commissions : commissions.Where(c => c.Agent.Portfolio == market);
    }

    /// <summary>
    /// Whether a stored file may be opened: a file that belongs to a student, an application, an agent's paper or a
    /// payment receipt goes with that record's market, as the record itself does (R11-02). Files of nothing in a market
    /// (treasury proofs, company documents) are left to their own rules.
    /// </summary>
    public async Task<bool> MayOpenFileAsync(EverestDbContext db, Guid fileId)
    {
        var market = Market;
        if (market is null)
        {
            return true;
        }

        // Each query finds a record holding the file that sits outside the market; one is enough to refuse.
        return !await db.StudentFiles.AnyAsync(f => f.FileId == fileId
                                                    && (f.Student.Agent == null || f.Student.Agent.Portfolio != market))
               && !await db.ApplicationFiles.AnyAsync(f => f.FileId == fileId
                                                           && !db.Applications.Any(a => a.Id == f.ApplicationId
                                                               && db.Agents.Any(g => g.Id == a.AgentId && g.Portfolio == market)))
               && !await db.AgentDocuments.AnyAsync(d => d.FileId == fileId && d.Agent.Portfolio != market)
               && !await db.PaymentReceipts.AnyAsync(r => r.FileId == fileId
                                                          && (r.Installment.Enrollment.Student.Agent == null
                                                              || r.Installment.Enrollment.Student.Agent.Portfolio != market));
    }

    /// <summary>
    /// Refuses a request about one record outside the user's market as if it didn't exist. Added to a
    /// route group; <paramref name="portfolioOf"/> finds the portfolio behind the route's <c>id</c>
    /// (<c>Missing</c> when there is no such record, which the endpoint then answers itself).
    /// </summary>
    public static Func<EndpointFilterInvocationContext, EndpointFilterDelegate, ValueTask<object?>> Filter(
        Func<EverestDbContext, Guid, Task<Lookup>> portfolioOf) =>
        async (context, next) =>
        {
            var scope = For(context.HttpContext.User);
            if (scope.IsLimited
                && context.HttpContext.Request.RouteValues.TryGetValue("id", out var raw)
                && Guid.TryParse(raw?.ToString(), out var id))
            {
                var db = context.HttpContext.RequestServices.GetRequiredService<EverestDbContext>();
                var found = await portfolioOf(db, id);
                if (found.Exists && !scope.SeesFully(found.Portfolio))
                {
                    return TypedResults.NotFound();
                }
            }

            return await next(context);
        };

    internal readonly record struct Lookup(bool Exists, AgentPortfolio? Portfolio)
    {
        public static Lookup Of<T>(List<T> rows, Func<T, AgentPortfolio?> portfolio) =>
            rows.Count == 0 ? new(false, null) : new(true, portfolio(rows[0]));
    }

    // ---- Lookups for the route groups ----

    public static async Task<Lookup> OfAgent(EverestDbContext db, Guid id) =>
        Lookup.Of(await db.Agents.Where(a => a.Id == id).Select(a => new { a.Portfolio }).ToListAsync(), r => r.Portfolio);

    public static async Task<Lookup> OfStudent(EverestDbContext db, Guid id) =>
        Lookup.Of(
            await db.Students.Where(s => s.Id == id).Select(s => new { Portfolio = s.Agent == null ? null : s.Agent.Portfolio }).ToListAsync(),
            r => r.Portfolio);

    public static async Task<Lookup> OfEnrollment(EverestDbContext db, Guid id) =>
        Lookup.Of(
            await db.Enrollments.Where(e => e.Id == id)
                .Select(e => new { Portfolio = e.Student.Agent == null ? null : e.Student.Agent.Portfolio }).ToListAsync(),
            r => r.Portfolio);

    public static async Task<Lookup> OfInstallment(EverestDbContext db, Guid id) =>
        Lookup.Of(
            await db.Installments.Where(i => i.Id == id)
                .Select(i => new { Portfolio = i.Enrollment.Student.Agent == null ? null : i.Enrollment.Student.Agent.Portfolio })
                .ToListAsync(),
            r => r.Portfolio);

    public static async Task<Lookup> OfReceipt(EverestDbContext db, Guid id) =>
        Lookup.Of(
            await db.PaymentReceipts.Where(r => r.Id == id)
                .Select(r => new
                {
                    Portfolio = r.Installment.Enrollment.Student.Agent == null ? null : r.Installment.Enrollment.Student.Agent.Portfolio,
                })
                .ToListAsync(),
            r => r.Portfolio);

    public static async Task<Lookup> OfApplication(EverestDbContext db, Guid id) =>
        Lookup.Of(
            await db.Applications.Where(a => a.Id == id)
                .Select(a => new { Portfolio = db.Agents.Where(g => g.Id == a.AgentId).Select(g => g.Portfolio).FirstOrDefault() })
                .ToListAsync(),
            r => r.Portfolio);
}
