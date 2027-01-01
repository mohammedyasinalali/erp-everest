using Everest.Api.Agents;
using Everest.Api.Audit;
using Everest.Api.Auth;
using Everest.Api.Common;
using Everest.Api.Files;
using Everest.Domain.Common;
using Everest.Domain.Treasury;
using Everest.Infrastructure.Files;
using Everest.Infrastructure.Identity;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Treasury;

/// <summary>
/// What people owe the company and what it owes them, open advances both ways, and the allocations that settle them
/// (owner spec R07-03, R07-04). Finance enters and allocates; the deputy and the CEO reverse and cancel.
/// </summary>
internal static class ObligationEndpoints
{
    private const int PageSize = 300;

    public static void MapObligationEndpoints(this IEndpointRouteBuilder api)
    {
        var treasury = api.MapGroup("/treasury").WithTags("Treasury").RequireAuthorization(Policies.Staff);
        var view = Policies.For(Permissions.ViewTreasury);
        var record = Policies.For(Permissions.RecordCash);
        var supervise = Policies.For(Permissions.SuperviseTreasury);

        treasury.MapGet("/obligations", ListAsync).RequireAuthorization(view);
        treasury.MapGet("/parties", PartiesAsync).RequireAuthorization(record);
        treasury.MapPost("/obligations", CreateAsync).RequireAuthorization(record);
        treasury.MapGet("/obligations/{id:guid}", OneAsync).RequireAuthorization(view).AuditView("Obligation");
        treasury.MapPost("/obligations/{id:guid}/cancel", CancelAsync).RequireAuthorization(supervise);
        treasury.MapPost("/allocations", AllocateAsync).RequireAuthorization(record).DisableAntiforgery();
        treasury.MapPost("/allocations/{id:guid}/reverse", ReverseAsync).RequireAuthorization(supervise);
    }

    // ── Reading ──────────────────────────────────────────────────────────────

    private static async Task<Ok<ObligationsView>> ListAsync(
        EverestDbContext db, CompanyClock clock, ObligationDirection? direction, ObligationKind? kind, PartyKind? partyKind, Guid? partyId,
        bool all = false)
    {
        var query = db.Obligations.AsNoTracking().Where(o => o.CancelledAt == null);
        if (direction is not null)
        {
            query = query.Where(o => o.Direction == direction);
        }

        if (kind is not null)
        {
            query = query.Where(o => o.Kind == kind);
        }

        if (partyKind is not null)
        {
            query = query.Where(o => o.PartyKind == partyKind);
        }

        if (partyId is not null)
        {
            query = query.Where(o => o.PartyId == partyId);
        }

        var open = query.Where(o => o.Amount > o.Settled);
        var today = clock.Today;
        var totals = await open
            .GroupBy(o => new { o.Direction, o.Kind, o.Currency })
            .Select(g => new ObligationTotal(g.Key.Direction, g.Key.Kind, g.Key.Currency, g.Sum(o => o.Amount - o.Settled), g.Count(),
                g.Count(o => o.DueOn != null && o.DueOn < today)))
            .ToListAsync();
        var items = await RowsAsync(db, clock, (all ? query : open)
            .OrderBy(o => o.DueOn == null).ThenBy(o => o.DueOn).ThenByDescending(o => o.OpenedOn).Take(PageSize));
        return TypedResults.Ok(new ObligationsView(
            totals.OrderBy(t => t.Direction).ThenBy(t => t.Kind).ThenBy(t => t.Currency).ToList(), items));
    }

    /// <summary>The agents, partners, students or employees an obligation can be with, by name.</summary>
    private static async Task<Ok<List<PartyOption>>> PartiesAsync(EverestDbContext db, PartyKind kind, string? q)
    {
        var term = q?.Trim() ?? "";
        var options = kind switch
        {
            PartyKind.Agent => await db.Agents.AsNoTracking().Where(a => term == "" || a.FullName.Contains(term))
                .OrderBy(a => a.FullName).Take(30).Select(a => new PartyOption(a.Id, a.FullName)).ToListAsync(),
            PartyKind.Partner => await db.Partners.AsNoTracking().Where(p => term == "" || p.Name.Contains(term))
                .OrderBy(p => p.Name).Take(30).Select(p => new PartyOption(p.Id, p.Name)).ToListAsync(),
            PartyKind.Student => await db.Students.AsNoTracking().Where(s => term == "" || s.FullName.Contains(term) || s.Code.Contains(term))
                .OrderBy(s => s.FullName).Take(30).Select(s => new PartyOption(s.Id, s.FullName + " · " + s.Code)).ToListAsync(),
            PartyKind.Employee => await (
                    from u in db.Users
                    join ur in db.UserRoles on u.Id equals ur.UserId
                    join r in db.Roles on ur.RoleId equals r.Id
                    where (r.Name == Roles.Admin || r.Name == Roles.Staff) && (term == "" || u.FullName.Contains(term))
                    orderby u.FullName
                    select new PartyOption(u.Id, u.FullName))
                .Distinct().Take(30).ToListAsync(),
            _ => [],
        };
        return TypedResults.Ok(options);
    }

    private static async Task<Results<Ok<ObligationView>, NotFound>> OneAsync(
        Guid id, HttpContext http, EverestDbContext db, TreasuryBooks books, CompanyClock clock)
    {
        var obligation = await db.Obligations.AsNoTracking().SingleOrDefaultAsync(o => o.Id == id);
        if (obligation is null)
        {
            return TypedResults.NotFound();
        }

        var allocations = await db.Allocations.AsNoTracking()
            .Where(a => a.TargetId == id || a.SourceId == id)
            .OrderByDescending(a => a.At)
            .ToListAsync();
        var movementIds = allocations.Select(a => a.MovementId).OfType<Guid>().ToList();
        var movements = await db.CashMovements.AsNoTracking().Where(m => movementIds.Contains(m.Id)).ToDictionaryAsync(m => m.Id);
        var otherIds = allocations.Select(a => a.TargetId == id ? a.SourceId : a.TargetId).OfType<Guid>().ToList();
        var others = await db.Obligations.AsNoTracking().Where(o => otherIds.Contains(o.Id)).ToDictionaryAsync(o => o.Id, o => o.PartyName);
        var locationIds = movements.Values.Select(m => m.FromId ?? m.ToId).OfType<Guid>().ToList();
        var locations = await db.CashLocations.AsNoTracking().Where(l => locationIds.Contains(l.Id)).ToDictionaryAsync(l => l.Id, l => l.Name);
        var userIds = allocations.Select(a => a.ById).ToList();
        var users = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName);

        var rows = allocations.Select(a =>
        {
            var movement = a.MovementId is { } mid ? movements[mid] : null;
            var otherId = a.TargetId == id ? a.SourceId : a.TargetId;
            return new AllocationRow(
                a.Id, a.Kind, a.MovementId, movement?.Kind,
                (movement?.FromId ?? movement?.ToId) is { } lid ? locations.GetValueOrDefault(lid) : null,
                otherId, otherId is { } oid ? others.GetValueOrDefault(oid) : null,
                a.Amount, a.Currency, a.On, users.GetValueOrDefault(a.ById), a.At, a.Note, a.AuthorizationFileId, a.ReversedAt, a.ReverseReason);
        }).ToList();

        var sources = new List<CashSource>();
        var counterparts = new List<ObligationRow>();
        var withheld = false;
        if (obligation.Status == ObligationStatus.Open)
        {
            // Money in settles what's owed to the company; money out what it owes.
            // Booked spending can't pay a debt that is booked too, and an agent's commission is paid by its own payout.
            var kind = obligation.Direction == ObligationDirection.OwedToUs ? CashMovementKind.Receipt : CashMovementKind.Payment;
            var payout = await Commissions.AgentDebts.IsCommissionAsync(db, id);
            var booked = obligation.CostCentreId != null;
            var candidates = await db.CashMovements.AsNoTracking()
                .Where(m => !payout && m.Kind == kind && m.Status == CashMovementStatus.Posted && m.Currency == obligation.Currency
                    && m.ReversedById == null && (!booked || m.CostCentreId == null)
                    && m.OperationOn >= obligation.OpenedOn.AddDays(-366))
                .OrderByDescending(m => m.OperationOn).Take(100)
                .ToListAsync();
            var used = await books.UsedAsync(candidates.Select(m => m.Id).ToList());
            var names = await db.CashLocations.AsNoTracking().ToDictionaryAsync(l => l.Id, l => l.Name);
            sources = candidates
                .Select(m => new CashSource(m.Id, m.Kind, m.OperationOn, names.GetValueOrDefault((m.FromId ?? m.ToId)!.Value), m.Counterparty, m.Amount,
                    m.Amount - used.GetValueOrDefault(m.Id)))
                .Where(s => s.Left > 0)
                .ToList();

            var opposite = obligation.Direction == ObligationDirection.OwedToUs ? ObligationDirection.OwedByUs : ObligationDirection.OwedToUs;
            counterparts = await RowsAsync(db, clock, db.Obligations.AsNoTracking()
                .Where(o => o.Direction == opposite && o.Currency == obligation.Currency && o.CancelledAt == null && o.Amount > o.Settled)
                // The same party first: that's an offset; anyone else needs an authorization.
                .OrderByDescending(o => o.PartyKind == obligation.PartyKind && o.PartyId == obligation.PartyId)
                .ThenBy(o => o.PartyName)
                .Take(100));
            // Nobody is offered what they'd be refused: an agent's commission against an advance or another debt is the CEO's.
            if (!http.User.Can(Permissions.ApprovePayouts))
            {
                var inKind = await Commissions.AgentDebts.InKindAsync(db, [id, .. counterparts.Select(c => c.Id)]);
                var offered = counterparts.Where(c => payout ? inKind.Contains(c.Id) : !c.IsCommission || inKind.Contains(id)).ToList();
                // Said only where it is expected: on what is open with the same party, an advance to the agent above all.
                withheld = counterparts.Except(offered).Any(c => c.PartyKind == obligation.PartyKind && c.PartyId == obligation.PartyId);
                counterparts = offered;
            }
        }

        return TypedResults.Ok(new ObligationView(
            (await RowsAsync(db, clock, db.Obligations.AsNoTracking().Where(o => o.Id == id))).Single(),
            rows, sources, counterparts, clock.Today, await books.ClosedThroughAsync(),
            obligation is { PartyKind: PartyKind.Agent, PartyId: { } agentId } && await MarketScope.OfAgent(db, MarketScope.For(http.User), agentId),
            withheld));
    }

    internal static async Task<List<ObligationRow>> RowsAsync(EverestDbContext db, CompanyClock clock, IQueryable<Obligation> query)
    {
        var list = await query.ToListAsync();
        var userIds = list.Select(o => o.CreatedById).Distinct().ToList();
        var users = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName);
        var originIds = list.Select(o => o.OriginMovementId).OfType<Guid>().ToList();
        var origins = await db.CashMovements.AsNoTracking().Where(m => originIds.Contains(m.Id)).ToDictionaryAsync(m => m.Id, m => m.Kind);
        var ids = list.Select(o => o.Id).ToList();
        var commissions = (await db.Commissions.AsNoTracking().Where(c => c.ObligationId != null && ids.Contains(c.ObligationId.Value))
            .Select(c => c.ObligationId!.Value).ToListAsync()).ToHashSet();
        var payslips = await Payroll.PayrollDebts.PayslipsAsync(db, ids);
        var today = clock.Today;
        return list.Select(o => new ObligationRow(
            o.Id, o.Kind, o.Direction, o.PartyKind, o.PartyId, o.PartyName, o.Amount, o.Currency, o.Settled, o.Balance, o.Status, o.OpenedOn,
            o.DueOn, o.DaysOverdue(today), o.Reason, o.LegacyRef, o.OriginMovementId,
            o.OriginMovementId is { } m ? origins.GetValueOrDefault(m) : null,
            users.GetValueOrDefault(o.CreatedById), o.CancelReason, o.CostCentreId, o.SpendingClass, o.EnrollmentId,
            commissions.Contains(o.Id), payslips.ContainsKey(o.Id), payslips.TryGetValue(o.Id, out var payslip) ? payslip : null)).ToList();
    }

    // ── Entering ─────────────────────────────────────────────────────────────

    private static async Task<Results<Created<ObligationRow>, ValidationProblem, ProblemHttpResult>> CreateAsync(
        SaveObligationRequest request, HttpContext http, EverestDbContext db, TreasuryBooks books, CompanyClock clock)
    {
        if (request is { Direction: ObligationDirection.OwedToUs, PartyKind: PartyKind.Agent } && !http.User.Can(Permissions.ApprovePayouts))
        {
            return Commissions.AgentDebts.AdvanceProblem();
        }

        var day = request.OpenedOn ?? clock.Today;
        if (await TreasuryEndpoints.DateProblemAsync(http, books, clock, day) is { } dateProblem)
        {
            return dateProblem;
        }

        string? name = request.PartyName;
        if (request.PartyKind != PartyKind.Other)
        {
            name = request.PartyId is { } pid ? await PartyNameAsync(db, request.PartyKind, pid) : null;
            if (name is null)
            {
                return Problems.Validation("partyId", "Choose who it is with.");
            }
        }

        var legacy = string.IsNullOrWhiteSpace(request.LegacyRef) ? null : request.LegacyRef.Trim();
        if (legacy is not null && await db.Obligations.AnyAsync(o => o.LegacyRef == legacy))
        {
            return Problems.Validation("legacyRef", "This old balance was already brought in.");
        }

        await using var tx = await db.Database.BeginTransactionAsync();
        CashMovement? origin = null;
        decimal used = 0;
        if (request.OriginMovementId is { } originId)
        {
            await db.Database.ExecuteSqlAsync($"SELECT 1 FROM cash_movements WHERE id = {originId} FOR UPDATE");
            origin = await db.CashMovements.AsNoTracking().SingleOrDefaultAsync(m => m.Id == originId && m.ReversedById == null);
            if (origin is null)
            {
                return Problems.Validation("originMovementId", "That movement doesn't exist or was reversed.");
            }

            if (origin.CostCentreId is not null)
            {
                return Problems.Validation("originMovementId", "That payment is already booked as spending: it can't be an advance too.");
            }

            used = (await books.UsedAsync([originId])).GetValueOrDefault(originId);
        }

        // A debt the company owes is booked to a cost centre, against its budget for the month it opens (R08-02).
        var booking = await TreasuryEndpoints.BookingAsync(db,
            request.Direction == ObligationDirection.OwedByUs && request.Kind == ObligationKind.Debt,
            request.CostCentreId, request.SpendingClass, request.Registration);
        if (booking.Problem is { } bookingProblem)
        {
            return bookingProblem;
        }

        // Money taken in ahead isn't spending, and neither is an opening balance (R08-01): it has its reference in the old
        // records and a day before the books opened. A reference alone doesn't make a debt old: without that day it's
        // this period's spending, and paying it would pass every budget.
        if (request.CostCentreId is null && request.Direction == ObligationDirection.OwedByUs && request.Kind == ObligationKind.Debt
            && origin is null)
        {
            if (legacy is null)
            {
                return Problems.Validation("costCentreId", "Choose the cost centre it's booked to.");
            }

            if (await books.OpenedOnAsync() is { } opened && day >= opened)
            {
                return Problems.Validation("costCentreId",
                    $"Choose the cost centre it's booked to: only a balance from before the books opened on {opened:yyyy-MM-dd} comes in without one.");
            }
        }

        if (request.CostCentreId is { } centre && request.Amount > 0
            && await BudgetLedger.CheckAsync(db, centre, day, request.Currency, request.Amount) is { } overBudget)
        {
            return overBudget;
        }

        Obligation obligation;
        try
        {
            obligation = new Obligation(request.Kind, request.Direction, request.PartyKind,
                request.PartyKind == PartyKind.Other ? null : request.PartyId, name, request.Amount, request.Currency, day, request.DueOn,
                request.Reason, http.User.UserId(), legacy, origin, used);
            obligation.BookTo(request.CostCentreId, request.SpendingClass, booking.EnrollmentId);
        }
        catch (AllocationExceedsBalance ex)
        {
            return Exceeds(ex);
        }
        catch (DomainException ex)
        {
            return Problems.Validation("obligation", ex);
        }

        db.Obligations.Add(obligation);
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return TypedResults.Created($"/api/treasury/obligations/{obligation.Id}",
            (await RowsAsync(db, clock, db.Obligations.AsNoTracking().Where(o => o.Id == obligation.Id))).Single());
    }

    internal static async Task<string?> PartyNameAsync(EverestDbContext db, PartyKind kind, Guid id) => kind switch
    {
        PartyKind.Agent => await db.Agents.Where(a => a.Id == id).Select(a => a.FullName).SingleOrDefaultAsync(),
        PartyKind.Partner => await db.Partners.Where(p => p.Id == id).Select(p => p.Name).SingleOrDefaultAsync(),
        PartyKind.Student => await db.Students.Where(s => s.Id == id).Select(s => s.FullName).SingleOrDefaultAsync(),
        PartyKind.Employee => await db.Users.Where(u => u.Id == id).Select(u => u.FullName).SingleOrDefaultAsync(),
        _ => null,
    };

    private static async Task<Results<Ok<ObligationRow>, NotFound, ValidationProblem, ProblemHttpResult>> CancelAsync(
        Guid id, ReasonRequest request, HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        var obligation = await db.Obligations.SingleOrDefaultAsync(o => o.Id == id);
        if (obligation is null)
        {
            return TypedResults.NotFound();
        }

        if (string.IsNullOrWhiteSpace(request.Reason))
        {
            return Problems.Validation("reason", "Say why it's cancelled.");
        }

        if (await Commissions.AgentDebts.IsCommissionAsync(db, id))
        {
            return Problems.Conflict("commission_debt", "It's an agent's commission: change or remove the share on the registration instead.");
        }

        // A payslip's debt is payroll's (R09-03): cancelled here, the payslip would go on showing it as left, with no
        // adjustment linked to it and nothing asked of the CEO.
        if (await Payroll.PayrollDebts.IsPayrollAsync(db, id))
        {
            return Payroll.PayrollDebts.CancelProblem();
        }

        try
        {
            obligation.Cancel(http.User.UserId(), clock.Now, request.Reason);
        }
        catch (DomainException ex)
        {
            return Problems.Conflict("cannot_cancel", ex.Message);
        }

        await db.SaveChangesAsync();
        return TypedResults.Ok((await RowsAsync(db, clock, db.Obligations.AsNoTracking().Where(o => o.Id == id))).Single());
    }

    // ── Allocating ───────────────────────────────────────────────────────────

    /// <summary>
    /// Settles part of <paramref name="targetId"/> from a posted receipt or payment (<paramref name="movementId"/>), or against
    /// an obligation owed the other way (<paramref name="sourceId"/>): an offset with the same party, or a settlement with
    /// another one, which needs their signed authorization (R07-03). Never past what's left on any side (R07-04).
    /// </summary>
    private static async Task<Results<Created<AllocationRow>, NotFound, ValidationProblem, ProblemHttpResult>> AllocateAsync(
        [FromForm] Guid targetId,
        [FromForm] Guid? movementId,
        [FromForm] Guid? sourceId,
        [FromForm] decimal amount,
        [FromForm] DateOnly? on,
        [FromForm] string? note,
        IFormFile? file,
        HttpContext http,
        EverestDbContext db,
        TreasuryBooks books,
        IFileStorage storage,
        CompanyClock clock)
    {
        if ((movementId is null) == (sourceId is null))
        {
            return Problems.Validation("sourceId", "Allocate from a movement or from an obligation the other way.");
        }

        var day = on ?? clock.Today;
        if (await TreasuryEndpoints.DateProblemAsync(http, books, clock, day) is { } dateProblem)
        {
            return dateProblem;
        }

        await using var tx = await db.Database.BeginTransactionAsync();
        // Lock every side, so two allocations at once can't both take what's left.
        var lockIds = new[] { targetId, sourceId ?? targetId };
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM obligations WHERE id = ANY({lockIds}) ORDER BY id FOR UPDATE");
        if (movementId is { } mid)
        {
            await db.Database.ExecuteSqlAsync($"SELECT 1 FROM cash_movements WHERE id = {mid} FOR UPDATE");
        }

        var target = await db.Obligations.SingleOrDefaultAsync(o => o.Id == targetId);
        var source = sourceId is { } sid ? await db.Obligations.SingleOrDefaultAsync(o => o.Id == sid) : null;
        var movement = movementId is { } m2 ? await db.CashMovements.AsNoTracking().SingleOrDefaultAsync(m => m.Id == m2) : null;
        if (target is null || (sourceId is not null && source is null) || (movementId is not null && movement is null))
        {
            return TypedResults.NotFound();
        }

        if (movement?.ReversedById is not null)
        {
            return Problems.Conflict("reversed", "That movement was reversed.");
        }

        // An agent's commission is paid only by the payout the CEO approves (R05-01); an offset waits while it's held.
        if (movement is not null && await Commissions.AgentDebts.IsCommissionAsync(db, targetId))
        {
            return Problems.Conflict("commission_payout", "An agent's commission is paid from the agent's page, once the CEO approves the payout.");
        }

        if (movement is null && (await Commissions.AgentDebts.HeldAsync(db, targetId) || await Commissions.AgentDebts.HeldAsync(db, sourceId!.Value)))
        {
            return Commissions.AgentDebts.HeldProblem();
        }

        // Set against an advance already paid to the agent, or any other debt, the commission is paid with no payout
        // asked for: that is the CEO's too. A grant's price and a loss taken back stay with finance (R05-01, R06-02).
        if (movement is null && !http.User.Can(Permissions.ApprovePayouts)
            && await Commissions.AgentDebts.NeedsPayoutApprovalAsync(db, targetId, sourceId!.Value))
        {
            return Commissions.AgentDebts.PayoutApprovalProblem();
        }

        Domain.Files.StoredFile? authorization = null;
        if (file is not null)
        {
            var stored = await FileUploads.SaveAsync(file, "treasury", storage);
            if (stored.Error is { } error)
            {
                return Problems.Validation("file", error);
            }

            authorization = stored.File!;
        }

        Allocation allocation;
        try
        {
            allocation = movement is not null
                ? Allocation.FromCash(movement, (await books.UsedAsync([movement.Id])).GetValueOrDefault(movement.Id), target, amount, day,
                    http.User.UserId(), clock.Now, note)
                : Allocation.Between(source!, target, amount, day, http.User.UserId(), clock.Now, note, authorization?.Id);
        }
        catch (AllocationExceedsBalance ex)
        {
            return Exceeds(ex);
        }
        catch (AuthorizationRequired ex)
        {
            return Problems.Validation("file", ex);
        }
        catch (DomainException ex)
        {
            return Problems.Validation(movement is null ? "sourceId" : "movementId", ex);
        }

        // Only kept when it's what the allocation rests on.
        if (authorization is not null && allocation.AuthorizationFileId == authorization.Id)
        {
            db.StoredFiles.Add(authorization);
        }

        db.Allocations.Add(allocation);
        await Commissions.AgentDebts.FollowAsync(db, day, target, source);
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return TypedResults.Created($"/api/treasury/allocations/{allocation.Id}", await RowAsync(db, allocation, target.Id));
    }

    private static async Task<Results<Ok<AllocationRow>, NotFound, ValidationProblem, ProblemHttpResult>> ReverseAsync(
        Guid id, ReasonRequest request, HttpContext http, EverestDbContext db, TreasuryBooks books, CompanyClock clock)
    {
        if (string.IsNullOrWhiteSpace(request.Reason))
        {
            return Problems.Validation("reason", "Say why it's reversed.");
        }

        await using var tx = await db.Database.BeginTransactionAsync();
        var allocation = await db.Allocations.SingleOrDefaultAsync(a => a.Id == id);
        if (allocation is null)
        {
            return TypedResults.NotFound();
        }

        // Undoing what a closed day settled would change closed books.
        if (await books.ClosedThroughAsync() is { } closed && allocation.On <= closed)
        {
            return Problems.Conflict("period_closed", $"The books are closed through {closed:yyyy-MM-dd}.");
        }

        var lockIds = new[] { allocation.TargetId, allocation.SourceId ?? allocation.TargetId };
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM obligations WHERE id = ANY({lockIds}) ORDER BY id FOR UPDATE");
        var target = await db.Obligations.SingleAsync(o => o.Id == allocation.TargetId);
        var source = allocation.SourceId is { } sid ? await db.Obligations.SingleAsync(o => o.Id == sid) : null;
        try
        {
            allocation.Reverse(target, source, http.User.UserId(), clock.Now, request.Reason);
        }
        catch (DomainException ex)
        {
            return Problems.Conflict("cannot_reverse", ex.Message);
        }

        await Commissions.AgentDebts.FollowAsync(db, clock.Today, target, source);
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return TypedResults.Ok(await RowAsync(db, allocation, target.Id));
    }

    private static async Task<AllocationRow> RowAsync(EverestDbContext db, Allocation a, Guid from)
    {
        var otherId = a.TargetId == from ? a.SourceId : a.TargetId;
        var other = otherId is { } oid ? await db.Obligations.AsNoTracking().Where(o => o.Id == oid).Select(o => o.PartyName).SingleAsync() : null;
        var movement = a.MovementId is { } mid ? await db.CashMovements.AsNoTracking().SingleAsync(m => m.Id == mid) : null;
        var location = (movement?.FromId ?? movement?.ToId) is { } lid
            ? await db.CashLocations.AsNoTracking().Where(l => l.Id == lid).Select(l => l.Name).SingleAsync()
            : null;
        var by = await db.Users.AsNoTracking().Where(u => u.Id == a.ById).Select(u => u.FullName).SingleOrDefaultAsync();
        return new AllocationRow(a.Id, a.Kind, a.MovementId, movement?.Kind, location, otherId, other, a.Amount, a.Currency, a.On, by, a.At, a.Note,
            a.AuthorizationFileId, a.ReversedAt, a.ReverseReason);
    }

    private static ProblemHttpResult Exceeds(AllocationExceedsBalance ex) =>
        Problems.Conflict("exceeds", ex.Message, new Dictionary<string, object?> { ["available"] = ex.Available });
}
