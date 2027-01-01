using Everest.Api.Audit;
using Everest.Api.Auth;
using Everest.Api.Common;
using Everest.Api.Files;
using Everest.Api.Notifications;
using Everest.Domain.Common;
using Everest.Domain.Notifications;
using Everest.Domain.Treasury;
using Everest.Infrastructure.Files;
using Everest.Infrastructure.Identity;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Treasury;

/// <summary>
/// The treasury and custodies (owner spec R07-01, R07-02, R07-05) and the liquidity behind the dashboard (R08-03).
/// Finance enters; whoever holds a location confirms what's sent to it and counts it; the deputy and the CEO
/// supervise; only the CEO reopens closed books.
/// </summary>
internal static class TreasuryEndpoints
{
    public static void MapTreasuryEndpoints(this IEndpointRouteBuilder api)
    {
        var treasury = api.MapGroup("/treasury").WithTags("Treasury").RequireAuthorization(Policies.Staff);
        var view = Policies.For(Permissions.ViewTreasury);
        var supervise = Policies.For(Permissions.SuperviseTreasury);
        var govern = Policies.For(Permissions.GovernTreasury);

        treasury.MapGet("/", OverviewAsync).RequireAuthorization(view).AuditView("Treasury");
        treasury.MapGet("/mine", MineAsync);
        treasury.MapGet("/holders", HoldersAsync).RequireAuthorization(supervise);
        treasury.MapPost("/locations", CreateLocationAsync).RequireAuthorization(supervise);
        treasury.MapGet("/locations/{id:guid}", LocationAsync).AuditView("CashLocation");
        treasury.MapPut("/locations/{id:guid}", UpdateLocationAsync).RequireAuthorization(supervise);
        // Open to every employee for the custody they hold, which a leaving employee closes before they go (R09-04):
        // counting it, funding it, confirming or declining what was sent to it, proof of what they entered. For
        // anything more each handler asks a permission.
        treasury.MapPost("/locations/{id:guid}/counts", CountAsync).OwnInHandover();
        treasury.MapPost("/movements", RecordAsync).DisableAntiforgery().OwnInHandover();
        treasury.MapPost("/movements/{id:guid}/confirm", ConfirmAsync).OwnInHandover();
        treasury.MapPost("/movements/{id:guid}/decline", DeclineAsync).OwnInHandover();
        treasury.MapPost("/movements/{id:guid}/approve", ApproveAsync).RequireAuthorization(supervise);
        treasury.MapPost("/movements/{id:guid}/reverse", ReverseAsync).RequireAuthorization(supervise);
        treasury.MapPost("/movements/{id:guid}/evidence", EvidenceAsync).DisableAntiforgery().OwnInHandover();
        treasury.MapPost("/counts/{id:guid}/resolve", ResolveAsync).RequireAuthorization(supervise);
        treasury.MapGet("/closes", ClosesAsync).RequireAuthorization(view);
        treasury.MapPost("/closes", CloseAsync).RequireAuthorization(supervise);
        treasury.MapPut("/spending", SaveSpendingAsync).RequireAuthorization(govern);
    }

    // ── Overview ─────────────────────────────────────────────────────────────

    private static async Task<Ok<TreasuryOverview>> OverviewAsync(EverestDbContext db, TreasuryBooks books, CompanyClock clock)
    {
        var today = clock.Today;
        var monthStart = new DateOnly(today.Year, today.Month, 1);
        var spending = await books.SpendingAsync();
        var setBy = spending is null ? null : await db.Users.Where(u => u.Id == spending.SetById).Select(u => u.FullName).SingleOrDefaultAsync();
        return TypedResults.Ok(new TreasuryOverview(
            today,
            await books.ClosedThroughAsync(),
            await books.LiquidityAsync(),
            await books.RowsAsync(db.CashLocations),
            await books.MovementRowsAsync(db.CashMovements.Where(m =>
                m.Status == CashMovementStatus.InTransit || m.Status == CashMovementStatus.AwaitingApproval)),
            await books.MovementRowsAsync(db.CashMovements.Where(m => m.EvidenceFileId == null && m.Kind != CashMovementKind.Reversal
                && m.Status != CashMovementStatus.Cancelled)),
            await books.CountRowsAsync(db.CashCounts.Where(c => c.Status == CashCountStatus.Open)),
            monthStart,
            await books.FlowsAsync(monthStart),
            spending is null ? null : new SpendingView(spending.Version, spending.Monthly, setBy, spending.SetAt),
            await db.Obligations.AsNoTracking()
                .Where(o => o.CancelledAt == null && o.Amount > o.Settled)
                .GroupBy(o => new { o.Direction, o.Kind, o.Currency })
                .Select(g => new ObligationTotal(g.Key.Direction, g.Key.Kind, g.Key.Currency, g.Sum(o => o.Amount - o.Settled), g.Count(),
                    g.Count(o => o.DueOn != null && o.DueOn < today)))
                .ToListAsync(),
            await books.OpenedOnAsync(),
            await books.FreePaymentsAsync()));
    }

    /// <summary>What an employee holds for the company, and what's on its way to them.</summary>
    private static async Task<Ok<MineView>> MineAsync(HttpContext http, EverestDbContext db, TreasuryBooks books)
    {
        var me = http.User.UserId();
        var mine = db.CashLocations.Where(l => l.HolderId == me);
        return TypedResults.Ok(new MineView(
            await books.RowsAsync(mine),
            await books.MovementRowsAsync(db.CashMovements.Where(m => m.Status == CashMovementStatus.InTransit && mine.Any(l => l.Id == m.ToId)))));
    }

    private static async Task<Ok<List<HolderOption>>> HoldersAsync(EverestDbContext db) =>
        TypedResults.Ok(await (
                from u in db.Users
                join ur in db.UserRoles on u.Id equals ur.UserId
                join r in db.Roles on ur.RoleId equals r.Id
                where u.IsActive && (r.Name == Roles.Admin || r.Name == Roles.Staff)
                orderby u.FullName
                select new HolderOption(u.Id, u.FullName))
            .Distinct()
            .ToListAsync());

    // ── Locations ────────────────────────────────────────────────────────────

    private static async Task<Results<Created<LocationRow>, ValidationProblem, ProblemHttpResult>> CreateLocationAsync(
        SaveLocationRequest request, EverestDbContext db, TreasuryBooks books, CompanyClock clock)
    {
        if (await HolderProblemAsync(db, request.HolderId) is { } holderProblem)
        {
            return holderProblem;
        }

        var name = request.Name?.Trim();
        if (name is not null && await db.CashLocations.AnyAsync(l => l.Name == name))
        {
            return Problems.Validation("name", "Another location has this name.");
        }

        var legacy = string.IsNullOrWhiteSpace(request.LegacyRef) ? null : request.LegacyRef.Trim();
        if (legacy is not null && await db.CashLocations.AnyAsync(l => l.LegacyRef == legacy))
        {
            return Problems.Validation("legacyRef", "This old balance was already brought in.");
        }

        var openedOn = request.OpenedOn ?? clock.Today;
        if (openedOn > clock.Today)
        {
            return Problems.Validation("openedOn", "It can't open in the future.");
        }

        if (await books.ClosedThroughAsync() is { } closed && openedOn <= closed)
        {
            return Problems.Conflict("period_closed", $"The books are closed through {closed:yyyy-MM-dd}.");
        }

        CashLocation location;
        try
        {
            location = new CashLocation(name!, request.Kind, request.Currency, request.HolderId, request.OpeningBalance, openedOn, legacy);
        }
        catch (DomainException ex)
        {
            return Problems.Validation("location", ex);
        }

        db.CashLocations.Add(location);
        await db.SaveChangesAsync();
        return TypedResults.Created($"/api/treasury/locations/{location.Id}", (await books.RowsAsync(db.CashLocations.Where(l => l.Id == location.Id))).Single());
    }

    private static async Task<Results<Ok<LocationView>, NotFound>> LocationAsync(
        Guid id, HttpContext http, EverestDbContext db, TreasuryBooks books, CompanyClock clock)
    {
        var location = await db.CashLocations.AsNoTracking().SingleOrDefaultAsync(l => l.Id == id);
        // 404 for someone who neither sees the treasury nor holds it, so ids can't be probed.
        if (location is null || !(http.User.Can(Permissions.ViewTreasury) || location.HolderId == http.User.UserId()))
        {
            return TypedResults.NotFound();
        }

        return TypedResults.Ok(new LocationView(
            (await books.RowsAsync(db.CashLocations.Where(l => l.Id == id))).Single(),
            await books.MovementRowsAsync(db.CashMovements.Where(m => m.FromId == id || m.ToId == id), 300),
            await books.CountRowsAsync(db.CashCounts.Where(c => c.LocationId == id)),
            clock.Today,
            await books.ClosedThroughAsync()));
    }

    private static async Task<Results<Ok<LocationRow>, NotFound, ValidationProblem, ProblemHttpResult>> UpdateLocationAsync(
        Guid id, UpdateLocationRequest request, EverestDbContext db, TreasuryBooks books, CompanyClock clock)
    {
        var location = await db.CashLocations.SingleOrDefaultAsync(l => l.Id == id);
        if (location is null)
        {
            return TypedResults.NotFound();
        }

        if (await HolderProblemAsync(db, request.HolderId) is { } holderProblem)
        {
            return holderProblem;
        }

        var name = request.Name?.Trim();
        if (name is not null && await db.CashLocations.AnyAsync(l => l.Name == name && l.Id != id))
        {
            return Problems.Validation("name", "Another location has this name.");
        }

        try
        {
            location.Update(name!, request.HolderId);
            if (request.Close && location.ClosedOn is null)
            {
                var standing = await books.StandingAsync(location);
                if (standing.Balance != 0 || standing.Incoming != 0 || standing.Sending != 0)
                {
                    return Problems.Conflict("not_empty", "Only an empty location with nothing on its way can be closed.");
                }

                location.Close(clock.Today);
            }
        }
        catch (DomainException ex)
        {
            return Problems.Validation("location", ex);
        }

        await db.SaveChangesAsync();
        return TypedResults.Ok((await books.RowsAsync(db.CashLocations.Where(l => l.Id == id))).Single());
    }

    private static async Task<ValidationProblem?> HolderProblemAsync(EverestDbContext db, Guid holderId)
    {
        var staff = await (
                from u in db.Users
                join ur in db.UserRoles on u.Id equals ur.UserId
                join r in db.Roles on ur.RoleId equals r.Id
                where u.Id == holderId && u.IsActive && (r.Name == Roles.Admin || r.Name == Roles.Staff)
                select u.Id)
            .AnyAsync();
        return staff ? null : Problems.Validation("holderId", "Choose an active company account to hold it.");
    }

    // ── Movements ────────────────────────────────────────────────────────────

    /// <summary>
    /// Enters a movement (R07-01). Only finance and the management enter, except an employee putting their own money
    /// into their custody. Nothing goes on a closed day; an earlier day needs the deputy or the CEO; a location can't
    /// pay out more than it holds: a shortfall is never covered by money that isn't there (R07-02).
    /// </summary>
    private static async Task<IResult> RecordAsync(
        [FromForm] CashMovementKind kind,
        [FromForm] Guid? fromId,
        [FromForm] Guid? toId,
        [FromForm] decimal amount,
        [FromForm] decimal? toAmount,
        [FromForm] decimal? usdRate,
        [FromForm] DateOnly? operationOn,
        [FromForm] string? counterparty,
        [FromForm] string? actualRecipient,
        [FromForm] string? description,
        [FromForm] string? exceptionReason,
        [FromForm] Guid? costCentreId,
        [FromForm] SpendingClass? spendingClass,
        [FromForm] string? registration,
        [FromForm] Guid? settlesId,
        [FromForm] PartyKind? advanceTo,
        [FromForm] Guid? advancePartyId,
        [FromForm] string? advancePartyName,
        [FromForm] DateOnly? advanceDueOn,
        IFormFile? file,
        HttpContext http,
        EverestDbContext db,
        TreasuryBooks books,
        IFileStorage storage,
        CompanyClock clock,
        Notifier notifier)
    {
        var me = http.User.UserId();
        await using var tx = await db.Database.BeginTransactionAsync();
        // Lock the paying location, so two payments at once can't both spend the same money.
        if (fromId is not null)
        {
            await db.Database.ExecuteSqlAsync($"SELECT 1 FROM cash_locations WHERE id = {fromId} FOR UPDATE");
        }

        var from = fromId is null ? null : await db.CashLocations.SingleOrDefaultAsync(l => l.Id == fromId);
        var to = toId is null ? null : await db.CashLocations.SingleOrDefaultAsync(l => l.Id == toId);
        if ((fromId is not null && from is null) || (toId is not null && to is null))
        {
            return Problems.Validation(from is null && fromId is not null ? "fromId" : "toId", "That location doesn't exist.");
        }

        if (kind == CashMovementKind.PersonalFunding)
        {
            if (to is null || to.Kind != CashLocationKind.Custody || to.HolderId != me)
            {
                return Problems.Forbidden("own_custody_only", "Only the holder puts their own money into their custody.");
            }
        }
        else if (!http.User.Can(Permissions.RecordCash))
        {
            return Problems.Forbidden("finance_only", "Movements are entered by finance.");
        }

        if (advanceTo == PartyKind.Agent && !http.User.Can(Permissions.ApprovePayouts))
        {
            return Commissions.AgentDebts.AdvanceProblem();
        }

        if (from?.ClosedOn is not null || to?.ClosedOn is not null)
        {
            return Problems.Conflict("location_closed", "That location is closed.");
        }

        var day = operationOn ?? clock.Today;
        if (await DateProblemAsync(http, books, clock, day) is { } dateProblem)
        {
            return dateProblem;
        }

        // Every payment says what it's for (R08-02): a cost centre, a debt it pays, or an advance it opens. The last two
        // aren't spending of their own: the debt already is, and the advance is set against something later.
        var purposes = new[] { costCentreId is not null, settlesId is not null, advanceTo is not null }.Count(x => x);
        if (kind == CashMovementKind.Payment ? purposes != 1 : settlesId is not null || advanceTo is not null)
        {
            return Problems.Validation("costCentreId", kind == CashMovementKind.Payment
                ? "Choose what it's for: a cost centre, a debt the company owes, or an advance."
                : "Only a payment pays a debt or opens an advance.");
        }

        // A payment is booked to a cost centre, against its budget for the month (R08-02).
        var booking = await BookingAsync(db, kind == CashMovementKind.Payment, costCentreId, spendingClass, registration);
        if (booking.Problem is { } bookingProblem)
        {
            return bookingProblem;
        }

        if (costCentreId is { } centre && from is not null
            && await BudgetLedger.CheckAsync(db, centre, day, from.Currency, amount) is { } overBudget)
        {
            return overBudget;
        }

        if (from is not null && amount > 0)
        {
            var available = (await books.StandingAsync(from)).Balance;
            if (amount > available)
            {
                return Problems.Conflict("insufficient", $"{from.Name} holds {available:0.##} {from.Currency}.",
                    new Dictionary<string, object?> { ["available"] = available });
            }
        }

        // R07-01: money that goes out names who it is to. A payment that pays a debt or opens an advance is to that
        // party, unless it says otherwise.
        if (kind == CashMovementKind.Payment && string.IsNullOrWhiteSpace(counterparty))
        {
            var (party, nobody) = await BeneficiaryAsync(db, settlesId, advanceTo, advancePartyId, advancePartyName);
            if (nobody is not null)
            {
                return nobody;
            }

            counterparty = party;
        }

        Domain.Files.StoredFile? evidence = null;
        if (file is not null)
        {
            var stored = await FileUploads.SaveAsync(file, "treasury", storage);
            if (stored.Error is { } error)
            {
                return Problems.Validation("file", error);
            }

            evidence = stored.File!;
            db.StoredFiles.Add(evidence);
        }

        CashMovement movement;
        try
        {
            movement = new CashMovement(
                kind, fromId, toId, amount, from?.Currency ?? to!.Currency, toAmount, from is null ? null : to?.Currency, usdRate, day, clock.Now, me,
                counterparty, actualRecipient, description, evidence?.Id, exceptionReason);
            if (costCentreId is not null)
            {
                movement.BookTo(costCentreId, spendingClass, booking.EnrollmentId);
            }
        }
        catch (DomainException ex)
        {
            return Problems.Validation("movement", ex);
        }

        db.CashMovements.Add(movement);
        if (settlesId is { } debtId && await SettleAsync(db, movement, debtId, me, clock.Now) is { } settleProblem)
        {
            return settleProblem;
        }

        if (advanceTo is { } partyKind
            && await AdvanceAsync(db, movement, partyKind, advancePartyId, advancePartyName, advanceDueOn, me) is { } advanceProblem)
        {
            return advanceProblem;
        }

        await db.SaveChangesAsync();
        await tx.CommitAsync();

        var data = new Dictionary<string, string>
        {
            ["amount"] = Notifier.Amount(movement.ToAmount ?? movement.Amount),
            ["currency"] = (movement.ToCurrency ?? movement.Currency).ToString(),
            ["to"] = to?.Name ?? "",
        };
        if (from is not null)
        {
            data["from"] = from.Name;
        }

        if (movement.Status == CashMovementStatus.InTransit && to!.HolderId != me)
        {
            await notifier.ToUsersAsync([to.HolderId], NotificationType.CashTransferIncoming, data, $"/treasury/locations/{to.Id}");
        }
        else if (movement.Status == CashMovementStatus.AwaitingApproval)
        {
            data["by"] = http.User.FindFirst(EverestClaims.FullName)?.Value ?? "";
            await notifier.ToHoldersAsync(
                Permissions.SuperviseTreasury, NotificationType.PersonalFundingRequested, data,
                $"/treasury/locations/{to!.Id}", except: me);
        }

        return TypedResults.Created($"/api/treasury/movements/{movement.Id}", await RowAsync(db, movement));
    }

    /// <summary>
    /// Who a payment that names nobody is to (R07-01): whoever is owed the debt it pays, or whoever owes back the advance
    /// it opens. Spending has nobody of its own, so it says who is paid.
    /// </summary>
    private static async Task<(string? Name, ValidationProblem? Problem)> BeneficiaryAsync(
        EverestDbContext db, Guid? settlesId, PartyKind? advanceTo, Guid? advancePartyId, string? advancePartyName)
    {
        if (settlesId is { } debtId)
        {
            var owed = await db.Obligations.Where(o => o.Id == debtId).Select(o => o.PartyName).SingleOrDefaultAsync();
            return owed is null ? (null, Problems.Validation("settlesId", "Choose the debt it pays.")) : (owed, null);
        }

        if (advanceTo is { } partyKind)
        {
            var name = await AdvancePartyAsync(db, partyKind, advancePartyId, advancePartyName);
            return string.IsNullOrWhiteSpace(name) ? (null, NoAdvanceParty(partyKind)) : (name, null);
        }

        return (null, Problems.Validation("counterparty", "Say who the payment is to."));
    }

    private static async Task<string?> AdvancePartyAsync(EverestDbContext db, PartyKind partyKind, Guid? partyId, string? partyName) =>
        partyKind == PartyKind.Other
            ? partyName
            : partyId is { } pid ? await ObligationEndpoints.PartyNameAsync(db, partyKind, pid) : null;

    private static ValidationProblem NoAdvanceParty(PartyKind partyKind) =>
        Problems.Validation(partyKind == PartyKind.Other ? "advancePartyName" : "advancePartyId", "Choose who the advance is to.");

    /// <summary>The whole payment settles a debt the company owes, in the same step.</summary>
    private static async Task<IResult?> SettleAsync(EverestDbContext db, CashMovement movement, Guid debtId, Guid me, DateTimeOffset at)
    {
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM obligations WHERE id = {debtId} FOR UPDATE");
        var debt = await db.Obligations.SingleOrDefaultAsync(o => o.Id == debtId);
        if (debt is null)
        {
            return Problems.Validation("settlesId", "Choose the debt it pays.");
        }

        if (await Commissions.AgentDebts.IsCommissionAsync(db, debtId))
        {
            return Problems.Conflict("commission_payout", "An agent's commission is paid from the agent's page, once the CEO approves the payout.");
        }

        try
        {
            db.Allocations.Add(Allocation.FromCash(movement, 0, debt, movement.Amount, movement.OperationOn, me, at, null));
            return null;
        }
        catch (AllocationExceedsBalance ex)
        {
            return Problems.Conflict("exceeds", ex.Message, new Dictionary<string, object?> { ["available"] = ex.Available });
        }
        catch (DomainException ex)
        {
            return Problems.Validation("settlesId", ex);
        }
    }

    /// <summary>The whole payment is an advance (R07-04): it stays open on whoever took it until it's set against something.</summary>
    private static async Task<IResult?> AdvanceAsync(
        EverestDbContext db, CashMovement movement, PartyKind partyKind, Guid? partyId, string? partyName, DateOnly? dueOn, Guid me)
    {
        var name = await AdvancePartyAsync(db, partyKind, partyId, partyName);
        if (string.IsNullOrWhiteSpace(name))
        {
            return NoAdvanceParty(partyKind);
        }

        try
        {
            db.Obligations.Add(new Obligation(ObligationKind.Advance, ObligationDirection.OwedToUs, partyKind,
                partyKind == PartyKind.Other ? null : partyId, name, movement.Amount, movement.Currency, movement.OperationOn, dueOn,
                movement.Description ?? "Advance", me, null, movement));
            return null;
        }
        catch (DomainException ex)
        {
            return Problems.Validation("advanceDueOn", ex.Message);
        }
    }

    /// <summary>
    /// Checks what spending is booked to (R08-02): an active cost centre, and the registration of the student it's for,
    /// found by the application's code (EVR-00123-1), when it's a service for one student.
    /// </summary>
    internal static async Task<(Guid? EnrollmentId, ValidationProblem? Problem)> BookingAsync(
        EverestDbContext db, bool canBook, Guid? costCentreId, SpendingClass? spendingClass, string? registration)
    {
        var code = string.IsNullOrWhiteSpace(registration) ? null : registration.Trim().ToUpperInvariant();
        if (costCentreId is null)
        {
            return spendingClass is null && code is null
                ? (null, null)
                : (null, Problems.Validation("costCentreId", "Choose the cost centre it's booked to."));
        }

        if (!canBook)
        {
            return (null, Problems.Validation("costCentreId", "Only spending is booked to a cost centre."));
        }

        if (!await db.CostCentres.AnyAsync(c => c.Id == costCentreId && c.IsActive))
        {
            return (null, Problems.Validation("costCentreId", "That cost centre doesn't exist or is closed."));
        }

        if (spendingClass is not { } c || !Enum.IsDefined(c))
        {
            return (null, Problems.Validation("spendingClass", "Say whether it's fixed, variable, seasonal or exceptional."));
        }

        if (code is null)
        {
            return (null, null);
        }

        var enrollmentId = await db.Applications.Where(a => a.Code == code).Select(a => a.EnrollmentId).SingleOrDefaultAsync();
        return enrollmentId is null
            ? (null, Problems.Validation("registration", "No registration has that application code."))
            : (enrollmentId, null);
    }

    /// <summary>
    /// R07-01: nothing on a closed day; nothing in the future; an earlier day than today only by the deputy or the CEO.
    /// </summary>
    internal static async Task<ProblemHttpResult?> DateProblemAsync(HttpContext http, TreasuryBooks books, CompanyClock clock, DateOnly day)
    {
        if (day > clock.Today)
        {
            return Problems.Conflict("future_date", "A movement can't be dated in the future.");
        }

        if (await books.ClosedThroughAsync() is { } closed && day <= closed)
        {
            return Problems.Conflict("period_closed", $"The books are closed through {closed:yyyy-MM-dd}.");
        }

        return day < clock.Today && !http.User.Can(Permissions.SuperviseTreasury)
            ? Problems.Forbidden("backdate_not_allowed", "Only the deputy or the CEO enters a movement on an earlier day.")
            : null;
    }

    /// <summary>Whoever holds the receiving location confirms the money arrived (R07-02); the deputy or the CEO can too.</summary>
    private static async Task<Results<Ok<MovementRow>, NotFound, ProblemHttpResult>> ConfirmAsync(
        Guid id, HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        var movement = await db.CashMovements.SingleOrDefaultAsync(m => m.Id == id);
        var to = movement?.ToId is { } toId ? await db.CashLocations.AsNoTracking().SingleAsync(l => l.Id == toId) : null;
        if (movement is null || to is null || !CanSee(http, to))
        {
            return TypedResults.NotFound();
        }

        if (to.HolderId != http.User.UserId() && !http.User.Can(Permissions.SuperviseTreasury))
        {
            return Problems.Forbidden("receiver_only", $"Only whoever holds {to.Name} confirms what arrives there.");
        }

        try
        {
            movement.Confirm(http.User.UserId(), clock.Now);
        }
        catch (DomainException ex)
        {
            return Problems.Conflict("not_in_transit", ex.Message);
        }

        await db.SaveChangesAsync();
        return TypedResults.Ok(await RowAsync(db, movement));
    }

    /// <summary>
    /// Refuses money on its way (the receiver, the sender or a supervisor) or personal funding (a supervisor): it goes
    /// back to where it was.
    /// </summary>
    private static async Task<Results<Ok<MovementRow>, NotFound, ValidationProblem, ProblemHttpResult>> DeclineAsync(
        Guid id, ReasonRequest request, HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        var movement = await db.CashMovements.SingleOrDefaultAsync(m => m.Id == id);
        var to = movement?.ToId is { } toId ? await db.CashLocations.AsNoTracking().SingleAsync(l => l.Id == toId) : null;
        if (movement is null || to is null || !CanSee(http, to))
        {
            return TypedResults.NotFound();
        }

        var me = http.User.UserId();
        var supervisor = http.User.Can(Permissions.SuperviseTreasury);
        var allowed = movement.Status == CashMovementStatus.AwaitingApproval
            ? supervisor
            : supervisor || to.HolderId == me || movement.RecordedById == me;
        if (!allowed)
        {
            return Problems.Forbidden("not_yours", "You can't refuse this one.");
        }

        if (string.IsNullOrWhiteSpace(request.Reason))
        {
            return Problems.Validation("reason", "Say why it's refused.");
        }

        try
        {
            movement.Decline(me, clock.Now, request.Reason);
        }
        catch (DomainException ex)
        {
            return Problems.Conflict("not_pending", ex.Message);
        }

        await db.SaveChangesAsync();
        return TypedResults.Ok(await RowAsync(db, movement));
    }

    private static async Task<Results<Ok<MovementRow>, NotFound, ProblemHttpResult>> ApproveAsync(
        Guid id, HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        var movement = await db.CashMovements.SingleOrDefaultAsync(m => m.Id == id);
        if (movement is null)
        {
            return TypedResults.NotFound();
        }

        if (movement.RecordedById == http.User.UserId())
        {
            return Problems.Forbidden("own_funding", "Someone else approves your own money.");
        }

        try
        {
            movement.Approve(http.User.UserId(), clock.Now);
        }
        catch (DomainException ex)
        {
            return Problems.Conflict("not_awaiting", ex.Message);
        }

        // The employee's own money is now owed back to them, until a payment is allocated to it (R07-02).
        var employee = await db.Users.Where(u => u.Id == movement.RecordedById).Select(u => u.FullName).SingleAsync();
        db.Obligations.Add(new Obligation(
            ObligationKind.Debt, ObligationDirection.OwedByUs, PartyKind.Employee, movement.RecordedById, employee, movement.Amount, movement.Currency,
            movement.OperationOn, null, movement.Description ?? "Personal funding", http.User.UserId(), origin: movement));
        await db.SaveChangesAsync();
        return TypedResults.Ok(await RowAsync(db, movement));
    }

    /// <summary>Corrects a mistake with the opposite movement, dated today (R07-05). The original stays, marked reversed.</summary>
    private static async Task<Results<Ok<MovementRow>, NotFound, ValidationProblem, ProblemHttpResult>> ReverseAsync(
        Guid id, ReasonRequest request, HttpContext http, EverestDbContext db, TreasuryBooks books, CompanyClock clock)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        var movement = await db.CashMovements.SingleOrDefaultAsync(m => m.Id == id);
        if (movement is null)
        {
            return TypedResults.NotFound();
        }

        if (string.IsNullOrWhiteSpace(request.Reason))
        {
            return Problems.Validation("reason", "Say why it's reversed.");
        }

        if (await DateProblemAsync(http, books, clock, clock.Today) is { } dateProblem)
        {
            return dateProblem;
        }

        // A commission collected with it is taken back in the same step: that amount is outstanding again.
        var collectedFor = await db.PartnerCommissions.Include(c => c.Collections).Include(c => c.Claims).AsSplitQuery()
            .Where(c => c.Collections.Any(x => x.MovementId == id && x.ReversedAt == null))
            .ToListAsync();
        var collections = collectedFor.SelectMany(c => c.Collections.Where(x => x.MovementId == id && x.ReversedAt is null)
            .Select(x => (Commission: c, Collection: x))).ToList();
        // The founder's entry behind it stops counting with it.
        var founder = await db.FounderEntries.Where(e => e.MovementId == id).SumAsync(e => e.Amount);
        // What it settled or opened has to be undone first, or the same money would count twice.
        if ((await books.UsedAsync([movement.Id])).GetValueOrDefault(movement.Id) > collections.Sum(c => c.Collection.Amount) + founder)
        {
            return Problems.Conflict("allocated", "Reverse its allocations, and cancel what it opened, first.");
        }

        CashMovement reversal;
        try
        {
            reversal = movement.Reverse(http.User.UserId(), clock.Now, clock.Today, request.Reason);
            foreach (var (commission, collection) in collections)
            {
                commission.TakeBack(collection, http.User.UserId(), clock.Now);
            }
        }
        catch (DomainException ex)
        {
            return Problems.Conflict("cannot_reverse", ex.Message);
        }

        // Undoing money that came in takes it back out: the location must still hold it.
        if (reversal.FromId is { } payer)
        {
            await db.Database.ExecuteSqlAsync($"SELECT 1 FROM cash_locations WHERE id = {payer} FOR UPDATE");
            var location = await db.CashLocations.AsNoTracking().SingleAsync(l => l.Id == payer);
            var available = (await books.StandingAsync(location)).Balance;
            if (reversal.Amount > available)
            {
                return Problems.Conflict("insufficient", $"{location.Name} holds {available:0.##} {location.Currency}.",
                    new Dictionary<string, object?> { ["available"] = available });
            }
        }

        db.CashMovements.Add(reversal);
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return TypedResults.Ok(await RowAsync(db, reversal));
    }

    /// <summary>Attaches the proof a movement was entered without (R07-01): it leaves the follow-up list.</summary>
    private static async Task<Results<Ok<MovementRow>, NotFound, ValidationProblem, ProblemHttpResult>> EvidenceAsync(
        Guid id, IFormFile? file, HttpContext http, EverestDbContext db, IFileStorage storage)
    {
        var movement = await db.CashMovements.SingleOrDefaultAsync(m => m.Id == id);
        if (movement is null)
        {
            return TypedResults.NotFound();
        }

        if (!http.User.Can(Permissions.RecordCash) && movement.RecordedById != http.User.UserId())
        {
            return Problems.Forbidden("finance_only", "Proof is attached by finance or whoever entered it.");
        }

        // Proof is never replaced (R10-02): a wrong movement is reversed, and its proof stays with it.
        if (movement.EvidenceFileId is not null)
        {
            return Problems.Conflict("evidence_kept", "This movement already has its proof.");
        }

        var stored = await FileUploads.SaveAsync(file, "treasury", storage);
        if (stored.Error is { } error)
        {
            return Problems.Validation("file", error);
        }

        try
        {
            movement.AttachEvidence(stored.File!.Id);
        }
        catch (DomainException ex)
        {
            return Problems.Conflict("no_evidence", ex.Message);
        }

        db.StoredFiles.Add(stored.File);
        await db.SaveChangesAsync();
        return TypedResults.Ok(await RowAsync(db, movement));
    }

    private static async Task<MovementRow> RowAsync(EverestDbContext db, CashMovement m)
    {
        var ids = new[] { m.FromId, m.ToId }.OfType<Guid>().ToList();
        var names = await db.CashLocations.AsNoTracking().Where(l => ids.Contains(l.Id)).ToDictionaryAsync(l => l.Id, l => l.Name);
        var users = await db.Users.AsNoTracking().Where(u => u.Id == m.RecordedById).ToDictionaryAsync(u => u.Id, u => u.FullName);
        return TreasuryBooks.Row(m, names, users);
    }

    private static bool CanSee(HttpContext http, CashLocation location) =>
        http.User.Can(Permissions.ViewTreasury) || location.HolderId == http.User.UserId();

    // ── Counts ───────────────────────────────────────────────────────────────

    /// <summary>
    /// Counts a location against its books (R07-05): its holder, finance or a supervisor. A difference stays open
    /// for investigation and changes no balance.
    /// </summary>
    private static async Task<Results<Created<CountRow>, NotFound, ValidationProblem, ProblemHttpResult>> CountAsync(
        Guid id, CountRequest request, HttpContext http, EverestDbContext db, TreasuryBooks books, CompanyClock clock)
    {
        var location = await db.CashLocations.SingleOrDefaultAsync(l => l.Id == id);
        if (location is null || !CanSee(http, location))
        {
            return TypedResults.NotFound();
        }

        if (location.HolderId != http.User.UserId() && !http.User.Can(Permissions.RecordCash))
        {
            return Problems.Forbidden("holder_only", "Its holder or finance counts it.");
        }

        if (location.ClosedOn is not null)
        {
            return Problems.Conflict("location_closed", "That location is closed.");
        }

        CashCount count;
        try
        {
            count = new CashCount(id, clock.Today, clock.Now, http.User.UserId(), (await books.StandingAsync(location)).Balance, request.Counted);
        }
        catch (DomainException ex)
        {
            return Problems.Validation("counted", ex);
        }

        db.CashCounts.Add(count);
        await db.SaveChangesAsync();
        return TypedResults.Created($"/api/treasury/locations/{id}", (await books.CountRowsAsync(db.CashCounts.Where(c => c.Id == count.Id))).Single());
    }

    private static async Task<Results<Ok<CountRow>, NotFound, ValidationProblem, ProblemHttpResult>> ResolveAsync(
        Guid id, ReasonRequest request, HttpContext http, EverestDbContext db, TreasuryBooks books, CompanyClock clock)
    {
        var count = await db.CashCounts.SingleOrDefaultAsync(c => c.Id == id);
        if (count is null)
        {
            return TypedResults.NotFound();
        }

        if (string.IsNullOrWhiteSpace(request.Reason))
        {
            return Problems.Validation("reason", "Say what was found.");
        }

        try
        {
            count.Resolve(http.User.UserId(), clock.Now, request.Reason);
        }
        catch (DomainException ex)
        {
            return Problems.Conflict("not_open", ex.Message);
        }

        await db.SaveChangesAsync();
        return TypedResults.Ok((await books.CountRowsAsync(db.CashCounts.Where(c => c.Id == id))).Single());
    }

    // ── Closing the books, spending ──────────────────────────────────────────

    private static async Task<Ok<List<CloseRow>>> ClosesAsync(EverestDbContext db) =>
        TypedResults.Ok(await db.TreasuryCloses.AsNoTracking()
            .OrderByDescending(c => c.At)
            .Take(50)
            .Select(c => new CloseRow(c.Through, db.Users.Where(u => u.Id == c.ById).Select(u => u.FullName).FirstOrDefault(), c.At, c.Note))
            .ToListAsync());

    /// <summary>
    /// Closes the books through a day (the deputy or the CEO), or moves the date back, which reopens closed days:
    /// the CEO alone (R07-01). Nothing still on its way or waiting for approval may be left inside the closed days.
    /// </summary>
    private static async Task<Results<Ok<CloseRow>, ValidationProblem, ProblemHttpResult>> CloseAsync(
        CloseRequest request, HttpContext http, EverestDbContext db, TreasuryBooks books, CompanyClock clock)
    {
        if (request.Through > clock.Today)
        {
            return Problems.Validation("through", "Only days already over can be closed.");
        }

        var current = await books.ClosedThroughAsync();
        if (current == request.Through)
        {
            return Problems.Conflict("unchanged", "The books are already closed through that day.");
        }

        if (current is { } c && request.Through < c && !http.User.Can(Permissions.GovernTreasury))
        {
            return Problems.Forbidden("reopen_ceo_only", "Only the CEO reopens closed days.");
        }

        if (request.Through > current || current is null)
        {
            var pending = await db.CashMovements.AnyAsync(m => m.OperationOn <= request.Through
                && (m.Status == CashMovementStatus.InTransit || m.Status == CashMovementStatus.AwaitingApproval));
            if (pending)
            {
                return Problems.Conflict("pending_inside", "Money is still on its way or waiting for approval in those days.");
            }
        }

        TreasuryClose close;
        try
        {
            close = new TreasuryClose(request.Through, http.User.UserId(), clock.Now, request.Note);
        }
        catch (DomainException ex)
        {
            return Problems.Validation("note", ex);
        }

        db.TreasuryCloses.Add(close);
        await db.SaveChangesAsync();
        return TypedResults.Ok(new CloseRow(close.Through, http.User.FindFirst(EverestClaims.FullName)?.Value, close.At, close.Note));
    }

    private static async Task<Results<Ok<SpendingView>, ValidationProblem>> SaveSpendingAsync(
        SaveSpendingRequest request, HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        var version = (await db.SpendingPolicies.MaxAsync(p => (int?)p.Version) ?? 0) + 1;
        SpendingPolicy policy;
        try
        {
            policy = new SpendingPolicy(version, request.Monthly ?? [], http.User.UserId(), clock.Now);
        }
        catch (DomainException ex)
        {
            return Problems.Validation("monthly", ex);
        }

        db.SpendingPolicies.Add(policy);
        await db.SaveChangesAsync();
        return TypedResults.Ok(new SpendingView(policy.Version, policy.Monthly, http.User.FindFirst(EverestClaims.FullName)?.Value, policy.SetAt));
    }
}
