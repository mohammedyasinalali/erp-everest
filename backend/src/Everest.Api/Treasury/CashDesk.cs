using Everest.Api.Auth;
using Everest.Api.Common;
using Everest.Domain.Common;
using Everest.Domain.Treasury;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Treasury;

/// <summary>A posted receipt or payment with money not yet set against anything.</summary>
public record FreeMovement(Guid Id, DateOnly OperationOn, decimal Amount, decimal Free, Currency Currency, string? Counterparty, string? Description);

/// <summary>
/// Posts or picks the one cash movement behind something recorded elsewhere (a commission collected, an agent paid, an
/// advance paid out), under the treasury's own rules, so the same money is entered once.
/// </summary>
internal static class CashDesk
{
    /// <summary>
    /// A receipt into, or a payment out of, a location in <paramref name="currency"/>: not on a closed day, not back-dated
    /// without the right, and never more than the location holds. Added to the context, not saved. Call it in a transaction.
    /// </summary>
    /// <param name="counterparty">Who the money is for or from. A payment always names it (R07-01).</param>
    /// <param name="actualRecipient">Who took or handed over the money, when that is someone else (R07-03).</param>
    public static async Task<(CashMovement? Movement, IResult? Problem)> PostAsync(
        EverestDbContext db, TreasuryBooks books, HttpContext http, CompanyClock clock, CashMovementKind kind, Guid locationId, string field,
        Currency currency, decimal amount, decimal? usdRate, DateOnly day, string? counterparty, string? description,
        Guid? evidenceFileId, string? exceptionReason, string? actualRecipient = null)
    {
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM cash_locations WHERE id = {locationId} FOR UPDATE");
        var location = await db.CashLocations.AsNoTracking().SingleOrDefaultAsync(l => l.Id == locationId);
        if (location is null || location.ClosedOn is not null)
        {
            return (null, Problems.Validation(field, "Choose an open safe, custody or bank account."));
        }

        if (location.Currency != currency)
        {
            return (null, Problems.Validation(field, $"Choose a location in {currency}."));
        }

        if (await TreasuryEndpoints.DateProblemAsync(http, books, clock, day) is { } dateProblem)
        {
            return (null, dateProblem);
        }

        var pays = kind == CashMovementKind.Payment;
        if (pays)
        {
            var available = (await books.StandingAsync(location)).Balance;
            if (amount > available)
            {
                return (null, Problems.Conflict("insufficient", $"{location.Name} holds {available:0.##} {location.Currency}.",
                    new Dictionary<string, object?> { ["available"] = available }));
            }
        }

        try
        {
            var movement = new CashMovement(kind, pays ? locationId : null, pays ? null : locationId, amount, currency, null, null, usdRate, day,
                clock.Now, http.User.UserId(), counterparty, actualRecipient, description, evidenceFileId, exceptionReason);
            db.CashMovements.Add(movement);
            return (movement, null);
        }
        catch (DomainException ex)
        {
            return (null, Problems.Validation("movement", ex));
        }
    }

    /// <summary>A posted movement already in the treasury with at least <paramref name="amount"/> not yet spoken for.</summary>
    public static async Task<(CashMovement? Movement, decimal Used, IResult? Problem)> PickAsync(
        EverestDbContext db, TreasuryBooks books, CashMovementKind kind, Guid movementId, string field, Currency currency, decimal amount)
    {
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM cash_movements WHERE id = {movementId} FOR UPDATE");
        var movement = await db.CashMovements.AsNoTracking().SingleOrDefaultAsync(m =>
            m.Id == movementId && m.Kind == kind && m.Status == CashMovementStatus.Posted && m.ReversedById == null && m.CostCentreId == null);
        if (movement is null || movement.Currency != currency)
        {
            return (null, 0, Problems.Validation(field, "Choose a movement in that currency that wasn't reversed."));
        }

        var used = (await books.UsedAsync([movementId])).GetValueOrDefault(movementId);
        return amount > movement.Amount - used
            ? (null, used, Problems.Conflict("exceeds", $"Only {movement.Amount - used:0.##} {currency} of it is left.",
                new Dictionary<string, object?> { ["available"] = movement.Amount - used }))
            : (movement, used, null);
    }

    /// <summary>Posted movements in a currency with money not yet set against anything, newest first. Booked spending is left out.</summary>
    public static async Task<List<FreeMovement>> FreeAsync(EverestDbContext db, TreasuryBooks books, CashMovementKind kind, Currency currency)
    {
        var movements = await db.CashMovements.AsNoTracking()
            .Where(m => m.Kind == kind && m.Status == CashMovementStatus.Posted && m.ReversedById == null && m.Currency == currency
                && m.CostCentreId == null)
            .OrderByDescending(m => m.OperationOn).ThenByDescending(m => m.RecordedAt)
            .Take(100)
            .ToListAsync();
        var used = await books.UsedAsync(movements.Select(m => m.Id).ToList());
        return movements
            .Select(m => new FreeMovement(m.Id, m.OperationOn, m.Amount, m.Amount - used.GetValueOrDefault(m.Id), m.Currency, m.Counterparty, m.Description))
            .Where(m => m.Free > 0)
            .ToList();
    }
}
