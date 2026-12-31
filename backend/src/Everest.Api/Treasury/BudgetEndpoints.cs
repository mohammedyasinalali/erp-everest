using System.Globalization;
using System.Security.Claims;
using Everest.Api.Auth;
using Everest.Api.Common;
using Everest.Api.Notifications;
using Everest.Domain.Common;
using Everest.Domain.Notifications;
using Everest.Domain.Treasury;
using Everest.Infrastructure.Identity;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Treasury;

/// <summary>
/// Department budgets and cost centres (owner spec R08-02): spending is classed and booked to a cost centre; each centre
/// has a budget per month and currency; going past it needs the CEO's leave. The deputy proposes budgets and the CEO
/// approves them; finance asks for overruns; the CEO alone decides.
/// </summary>
internal static class BudgetEndpoints
{
    public static void MapBudgetEndpoints(this IEndpointRouteBuilder api)
    {
        var budgets = api.MapGroup("/treasury/budgets").WithTags("Budgets").RequireAuthorization(Policies.Staff);
        var view = Policies.For(Permissions.ViewTreasury);
        var record = Policies.For(Permissions.RecordCash);
        var supervise = Policies.For(Permissions.SuperviseTreasury);
        var govern = Policies.For(Permissions.GovernTreasury);

        budgets.MapGet("/", MonthAsync).RequireAuthorization(view);
        budgets.MapGet("/items", ItemsAsync).RequireAuthorization(view);
        budgets.MapGet("/allocation", AllocationAsync).RequireAuthorization(view);
        budgets.MapGet("/cost-centres", CentresAsync).RequireAuthorization(record);
        budgets.MapPost("/cost-centres", CreateCentreAsync).RequireAuthorization(govern);
        budgets.MapPut("/cost-centres/{id:guid}", UpdateCentreAsync).RequireAuthorization(govern);
        budgets.MapPost("/", ProposeAsync).RequireAuthorization(supervise);
        budgets.MapPost("/{id:guid}/decide", DecideAsync).RequireAuthorization(govern);
        budgets.MapPost("/overruns", RequestOverrunAsync).RequireAuthorization(record);
        budgets.MapPost("/overruns/{id:guid}/decide", DecideOverrunAsync).RequireAuthorization(govern);
    }

    // ── The month ────────────────────────────────────────────────────────────

    private static async Task<Ok<BudgetMonthView>> MonthAsync(DateOnly? month, HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        var m = Budgets.MonthOf(month ?? clock.Today);
        var centres = await db.CostCentres.AsNoTracking().OrderBy(c => c.Department != null).ThenBy(c => c.Code).ToListAsync();
        var use = await BudgetLedger.UseAsync(db, m);
        var inForce = await BudgetLedger.BudgetsAsync(db, m);
        var pending = await db.Budgets.AsNoTracking().Where(b => b.Month == m && b.Status == BudgetStatus.Proposed).ToListAsync();
        var items = await BudgetLedger.ItemsAsync(db, m, m.AddMonths(1));
        var overruns = await db.BudgetOverruns.AsNoTracking().Where(o => o.Month == m).OrderByDescending(o => o.RequestedAt).ToListAsync();
        var users = await UsersAsync(db, inForce.Values.Select(b => b.DecidedById ?? b.ProposedById)
            .Concat(pending.Select(b => b.ProposedById))
            .Concat(overruns.SelectMany(o => new[] { o.RequestedById, o.DecidedById ?? Guid.Empty })));

        var keys = use.Keys.Concat(pending.Select(b => (b.CostCentreId, b.Currency))).Distinct();
        var byId = centres.ToDictionary(c => c.Id);
        var rows = keys
            .Select(k =>
            {
                var (centreId, currency) = k;
                var centre = byId[centreId];
                var u = use.GetValueOrDefault(k);
                var budget = inForce.GetValueOrDefault(k);
                var proposal = pending.FirstOrDefault(b => b.CostCentreId == centreId && b.Currency == currency);
                return new BudgetRow(
                    centre.Id, centre.Code, centre.Name, centre.Department, currency, budget?.Id, u.Budget,
                    budget is null ? null : users.GetValueOrDefault(budget.DecidedById ?? budget.ProposedById),
                    u.Overruns, u.Spent, u.Committed, u.Limit, u.Remaining, u.Consumption, u.Over, u.Budget is null && u.Used > 0,
                    items.Where(i => i.CostCentreId == centreId && i.Currency == currency)
                        .GroupBy(i => i.Class).ToDictionary(g => g.Key, g => g.Sum(i => i.Total)),
                    proposal is null ? null : new PendingBudget(proposal.Id, proposal.Amount, proposal.Note, users.GetValueOrDefault(proposal.ProposedById), proposal.ProposedAt,
                        http.User.MayDecide(Permissions.GovernTreasury, proposal.ProposedById)));
            })
            .OrderBy(r => byId[r.CostCentreId].Department != null).ThenBy(r => r.Code).ThenBy(r => r.Currency)
            .ToList();

        return TypedResults.Ok(new BudgetMonthView(m, clock.Today, rows, overruns.Select(o => OverrunRowOf(o, byId[o.CostCentreId], users, http.User)).ToList(),
            centres.Select(RowOf).ToList()));
    }

    /// <summary>What a cost centre spent and still owes in a month and currency, item by item.</summary>
    private static async Task<Ok<List<SpendingItemRow>>> ItemsAsync(DateOnly month, Guid costCentreId, Currency currency, EverestDbContext db)
    {
        var m = Budgets.MonthOf(month);
        var items = await BudgetLedger.ItemsAsync(db, m, m.AddMonths(1), currency, costCentreId);
        var codes = await CodesAsync(db, items.Select(i => i.EnrollmentId));
        return TypedResults.Ok(items.Select(i => new SpendingItemRow(
            i.Id, i.IsPayment, i.Class, i.On, i.Spent, i.Committed, i.Label, i.EnrollmentId is { } e ? codes.GetValueOrDefault(e) : null)).ToList());
    }

    // ── Spreading the spending over registrations ───────────────────────────

    /// <summary>
    /// R08-02: a student's service counts once, on that registration; a department's spending is spread over the
    /// registrations its rule covers; the general spending over every registration of the period. Shares are to the cent
    /// and add back exactly to what was spent. What can't be spread is shown apart, never guessed.
    /// </summary>
    private static async Task<Results<Ok<AllocationView>, ValidationProblem>> AllocationAsync(
        DateOnly? from, DateOnly? to, Currency? currency, EverestDbContext db, CompanyClock clock)
    {
        var start = Budgets.MonthOf(from ?? clock.Today);
        var last = Budgets.MonthOf(to ?? start);
        if (last < start)
        {
            return Problems.Validation("to", "The period ends before it starts.");
        }

        if (last > start.AddMonths(23))
        {
            return Problems.Validation("to", "Choose at most two years.");
        }

        var cur = currency ?? Currency.USD;
        var end = last.AddMonths(1);
        var items = await BudgetLedger.ItemsAsync(db, start, end, cur);
        var centres = await db.CostCentres.AsNoTracking().ToDictionaryAsync(c => c.Id);

        // The period's registrations, and any outside it that a student's service was booked to.
        var directIds = items.Select(i => i.EnrollmentId).OfType<Guid>().Distinct().ToList();
        var registrations = await db.Enrollments.AsNoTracking()
            .Where(e => (e.EnrolledOn >= start && e.EnrolledOn < end) || directIds.Contains(e.Id))
            .OrderBy(e => e.EnrolledOn).ThenBy(e => e.Id)
            .Select(e => new { e.Id, Student = e.Student.FullName, University = e.University.Name, e.EnrolledOn, ViaAgent = e.Student.AgentId != null })
            .ToListAsync();
        // A cancelled registration keeps what was spent on it and takes no part of what is shared out.
        var cancelled = await LiveRegistrations.CancelledAsync(db, registrations.Select(r => r.Id));
        var inPeriod = registrations.Where(r => !cancelled.Contains(r.Id) && r.EnrolledOn >= start && r.EnrolledOn < end).ToList();
        var codes = await CodesAsync(db, registrations.Select(r => r.Id).Cast<Guid?>());

        var direct = new Dictionary<Guid, decimal>();
        var departments = new Dictionary<Guid, decimal>();
        var general = new Dictionary<Guid, decimal>();
        var centreRows = new List<CentreAllocation>();
        foreach (var group in items.GroupBy(i => i.CostCentreId))
        {
            var centre = centres[group.Key];
            var own = group.Where(i => i.EnrollmentId is not null).ToList();
            foreach (var item in own)
            {
                Add(direct, item.EnrollmentId!.Value, item.Total);
            }

            var shared = group.Where(i => i.EnrollmentId is null).Sum(i => i.Total);
            var over = centre.AllocationBase switch
            {
                AllocationBase.AllRegistrations => inPeriod,
                AllocationBase.AgentRegistrations => inPeriod.Where(r => r.ViaAgent).ToList(),
                AllocationBase.DirectRegistrations => inPeriod.Where(r => !r.ViaAgent).ToList(),
                _ => [],
            };
            var spread = shared != 0 && over.Count > 0 ? shared : 0;
            if (spread != 0)
            {
                var shares = Budgets.Split(spread, over.Count);
                for (var i = 0; i < over.Count; i++)
                {
                    Add(centre.IsGeneral ? general : departments, over[i].Id, shares[i]);
                }
            }

            centreRows.Add(new CentreAllocation(centre.Id, centre.Code, centre.Name, centre.IsGeneral, centre.AllocationBase, group.Sum(i => i.Total),
                own.Sum(i => i.Total), spread, shared - spread, spread != 0 ? over.Count : 0));
        }

        var rows = registrations
            .Where(r => (!cancelled.Contains(r.Id) && r.EnrolledOn >= start && r.EnrolledOn < end) || direct.ContainsKey(r.Id))
            .Select(r => new RegistrationCost(r.Id, codes.GetValueOrDefault(r.Id), r.Student, r.University, r.EnrolledOn, r.ViaAgent,
                direct.GetValueOrDefault(r.Id), departments.GetValueOrDefault(r.Id), general.GetValueOrDefault(r.Id)))
            .ToList();
        var total = items.Sum(i => i.Total);
        var unallocated = centreRows.Sum(c => c.Unallocated);
        return TypedResults.Ok(new AllocationView(
            start, last, cur, total, direct.Values.Sum(), centreRows.Sum(c => c.Spread), unallocated,
            rows.Sum(r => r.Total) + unallocated == total,
            centreRows.OrderBy(c => !c.IsGeneral).ThenBy(c => c.Code).ToList(), rows));

        static void Add(Dictionary<Guid, decimal> into, Guid id, decimal amount) => into[id] = into.GetValueOrDefault(id) + amount;
    }

    // ── Cost centres ─────────────────────────────────────────────────────────

    private static async Task<Ok<List<CostCentreRow>>> CentresAsync(EverestDbContext db) =>
        TypedResults.Ok((await db.CostCentres.AsNoTracking().OrderBy(c => c.Department != null).ThenBy(c => c.Code).ToListAsync())
            .Select(RowOf).ToList());

    private static async Task<Results<Created<CostCentreRow>, ValidationProblem>> CreateCentreAsync(SaveCostCentreRequest request, EverestDbContext db)
    {
        var code = request.Code?.Trim().ToUpperInvariant();
        if (code is not null && await db.CostCentres.AnyAsync(c => c.Code == code))
        {
            return Problems.Validation("code", "Another cost centre has this code.");
        }

        if (request.Department is { } d && !Enum.IsDefined(d))
        {
            return Problems.Validation("department", "Choose a department.");
        }

        CostCentre centre;
        try
        {
            centre = new CostCentre(code, request.Name, request.Department, request.AllocationBase);
        }
        catch (DomainException ex)
        {
            return Problems.Validation("costCentre", ex);
        }

        db.CostCentres.Add(centre);
        await db.SaveChangesAsync();
        return TypedResults.Created($"/api/treasury/budgets/cost-centres/{centre.Id}", RowOf(centre));
    }

    /// <summary>Renames a centre, sets the rule its spending is spread by, or closes it. Its code and department stay.</summary>
    private static async Task<Results<Ok<CostCentreRow>, NotFound, ValidationProblem>> UpdateCentreAsync(
        Guid id, SaveCostCentreRequest request, EverestDbContext db)
    {
        var centre = await db.CostCentres.SingleOrDefaultAsync(c => c.Id == id);
        if (centre is null)
        {
            return TypedResults.NotFound();
        }

        try
        {
            centre.Update(request.Name, request.AllocationBase, request.IsActive);
        }
        catch (DomainException ex)
        {
            return Problems.Validation("costCentre", ex);
        }

        await db.SaveChangesAsync();
        return TypedResults.Ok(RowOf(centre));
    }

    // ── Budgets ──────────────────────────────────────────────────────────────

    /// <summary>The deputy proposes a budget for the CEO; the CEO's own is in force at once. One proposal waits at a time.</summary>
    private static async Task<Results<Created<BudgetRow>, ValidationProblem, ProblemHttpResult>> ProposeAsync(
        SaveBudgetRequest request, HttpContext http, EverestDbContext db, CompanyClock clock, Notifier notifier)
    {
        var centre = await db.CostCentres.AsNoTracking().SingleOrDefaultAsync(c => c.Id == request.CostCentreId && c.IsActive);
        if (centre is null)
        {
            return Problems.Validation("costCentreId", "That cost centre doesn't exist or is closed.");
        }

        var month = Budgets.MonthOf(request.Month);
        if (await db.Budgets.AnyAsync(b => b.CostCentreId == centre.Id && b.Month == month && b.Currency == request.Currency
                && b.Status == BudgetStatus.Proposed))
        {
            return Problems.Conflict("pending_exists", "A budget for this already waits for the CEO.");
        }

        var me = http.User.UserId();
        var ceo = http.User.ApprovesOwn(Permissions.GovernTreasury);
        Budget budget;
        try
        {
            budget = new Budget(centre.Id, month, request.Currency, request.Amount, request.Note, me, clock.Now, approved: ceo);
        }
        catch (DomainException ex)
        {
            return Problems.Validation("budget", ex);
        }

        db.Budgets.Add(budget);
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            return Problems.Conflict("pending_exists", "A budget for this already waits for the CEO.");
        }

        if (!ceo)
        {
            await notifier.ToHoldersAsync(Permissions.GovernTreasury, NotificationType.BudgetApprovalNeeded,
                Data(centre, month, budget.Amount, budget.Currency, http), Link(month), except: me);
        }

        var view = await MonthAsync(month, http, db, clock);
        return TypedResults.Created($"/api/treasury/budgets/{budget.Id}",
            view.Value!.Rows.Single(r => r.CostCentreId == centre.Id && r.Currency == budget.Currency));
    }

    private static async Task<Results<Ok, NotFound, ValidationProblem, ProblemHttpResult>> DecideAsync(
        Guid id, BudgetDecision request, HttpContext http, EverestDbContext db, CompanyClock clock, Notifier notifier)
    {
        var budget = await db.Budgets.SingleOrDefaultAsync(b => b.Id == id);
        if (budget is null)
        {
            return TypedResults.NotFound();
        }

        if (!http.User.MayDecide(Permissions.GovernTreasury, budget.ProposedById))
        {
            return Problems.Forbidden("own_request", "Someone else decides on what you asked for.");
        }

        try
        {
            if (request.Approve)
            {
                budget.Approve(http.User.UserId(), clock.Now);
            }
            else
            {
                budget.Reject(http.User.UserId(), clock.Now, request.Note);
            }
        }
        catch (DomainException ex) when (budget.Status == BudgetStatus.Proposed)
        {
            return Problems.Validation("note", ex);
        }
        catch (DomainException ex)
        {
            return Problems.Conflict("decided", ex.Message);
        }

        await db.SaveChangesAsync();
        var centre = await db.CostCentres.AsNoTracking().SingleAsync(c => c.Id == budget.CostCentreId);
        var data = Data(centre, budget.Month, budget.Amount, budget.Currency, http);
        data["approved"] = request.Approve ? "true" : "false";
        await notifier.ToUsersAsync([budget.ProposedById], NotificationType.BudgetDecided, data, Link(budget.Month));
        return TypedResults.Ok();
    }

    // ── Overruns ─────────────────────────────────────────────────────────────

    /// <summary>Asks the CEO to let a centre spend past its budget for a month (R08-02). The CEO's own ask is leave already.</summary>
    private static async Task<Results<Created<OverrunRow>, ValidationProblem>> RequestOverrunAsync(
        OverrunRequest request, HttpContext http, EverestDbContext db, CompanyClock clock, Notifier notifier)
    {
        var centre = await db.CostCentres.AsNoTracking().SingleOrDefaultAsync(c => c.Id == request.CostCentreId && c.IsActive);
        if (centre is null)
        {
            return Problems.Validation("costCentreId", "That cost centre doesn't exist or is closed.");
        }

        var me = http.User.UserId();
        var ceo = http.User.ApprovesOwn(Permissions.GovernTreasury);
        BudgetOverrun overrun;
        try
        {
            overrun = new BudgetOverrun(centre.Id, Budgets.MonthOf(request.Month), request.Currency, request.Amount, request.Reason, me, clock.Now);
            if (ceo)
            {
                overrun.Approve(me, clock.Now, null);
            }
        }
        catch (DomainException ex)
        {
            return Problems.Validation("overrun", ex);
        }

        db.BudgetOverruns.Add(overrun);
        await db.SaveChangesAsync();
        if (!ceo)
        {
            await notifier.ToHoldersAsync(Permissions.GovernTreasury, NotificationType.OverrunRequested,
                Data(centre, overrun.Month, overrun.Amount, overrun.Currency, http), Link(overrun.Month), except: me);
        }

        var users = await UsersAsync(db, [me]);
        return TypedResults.Created($"/api/treasury/budgets/overruns/{overrun.Id}", OverrunRowOf(overrun, centre, users, http.User));
    }

    private static async Task<Results<Ok<OverrunRow>, NotFound, ValidationProblem, ProblemHttpResult>> DecideOverrunAsync(
        Guid id, BudgetDecision request, HttpContext http, EverestDbContext db, CompanyClock clock, Notifier notifier)
    {
        var overrun = await db.BudgetOverruns.SingleOrDefaultAsync(o => o.Id == id);
        if (overrun is null)
        {
            return TypedResults.NotFound();
        }

        if (!http.User.MayDecide(Permissions.GovernTreasury, overrun.RequestedById))
        {
            return Problems.Forbidden("own_request", "Someone else decides on what you asked for.");
        }

        try
        {
            if (request.Approve)
            {
                overrun.Approve(http.User.UserId(), clock.Now, request.Note);
            }
            else
            {
                overrun.Reject(http.User.UserId(), clock.Now, request.Note);
            }
        }
        catch (DomainException ex) when (overrun.Status == OverrunStatus.Pending)
        {
            return Problems.Validation("note", ex);
        }
        catch (DomainException ex)
        {
            return Problems.Conflict("decided", ex.Message);
        }

        await db.SaveChangesAsync();
        var centre = await db.CostCentres.AsNoTracking().SingleAsync(c => c.Id == overrun.CostCentreId);
        var data = Data(centre, overrun.Month, overrun.Amount, overrun.Currency, http);
        data["approved"] = request.Approve ? "true" : "false";
        await notifier.ToUsersAsync([overrun.RequestedById], NotificationType.OverrunDecided, data, Link(overrun.Month));
        var users = await UsersAsync(db, [overrun.RequestedById, overrun.DecidedById ?? Guid.Empty]);
        return TypedResults.Ok(OverrunRowOf(overrun, centre, users, http.User));
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    private static CostCentreRow RowOf(CostCentre c) => new(c.Id, c.Code, c.Name, c.Department, c.AllocationBase, c.IsActive, c.IsGeneral);

    private static OverrunRow OverrunRowOf(
        BudgetOverrun o, CostCentre centre, IReadOnlyDictionary<Guid, string> users, ClaimsPrincipal user) =>
        new(o.Id, o.CostCentreId, centre.Name, o.Month, o.Currency, o.Amount, o.Reason, o.Status, users.GetValueOrDefault(o.RequestedById),
            o.RequestedAt, o.DecidedById is { } d ? users.GetValueOrDefault(d) : null, o.DecidedAt, o.DecisionNote,
            o.Status == OverrunStatus.Pending && user.MayDecide(Permissions.GovernTreasury, o.RequestedById));

    private static async Task<Dictionary<Guid, string>> UsersAsync(EverestDbContext db, IEnumerable<Guid> ids)
    {
        var list = ids.Where(i => i != Guid.Empty).Distinct().ToList();
        return await db.Users.AsNoTracking().Where(u => list.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName);
    }

    /// <summary>The application code (EVR-00123-1) of each registration.</summary>
    private static async Task<Dictionary<Guid, string>> CodesAsync(EverestDbContext db, IEnumerable<Guid?> enrollmentIds)
    {
        var ids = enrollmentIds.OfType<Guid>().Distinct().ToList();
        return (await db.Applications.AsNoTracking()
                .Where(a => a.EnrollmentId != null && ids.Contains(a.EnrollmentId.Value))
                .Select(a => new { Id = a.EnrollmentId!.Value, a.Code })
                .ToListAsync())
            .GroupBy(a => a.Id)
            .ToDictionary(g => g.Key, g => g.First().Code);
    }

    private static Dictionary<string, string> Data(CostCentre centre, DateOnly month, decimal amount, Currency currency, HttpContext http) => new()
    {
        ["centre"] = centre.Name,
        ["month"] = month.ToString("yyyy-MM", CultureInfo.InvariantCulture),
        ["amount"] = Notifier.Amount(amount),
        ["currency"] = currency.ToString(),
        ["by"] = http.User.FindFirst(EverestClaims.FullName)?.Value ?? "",
    };

    private static string Link(DateOnly month) => $"/treasury/budgets?month={month.ToString("yyyy-MM", CultureInfo.InvariantCulture)}";
}
