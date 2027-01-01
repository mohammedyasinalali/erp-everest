using Everest.Api.Common;
using Everest.Domain.Common;
using Everest.Domain.Partners;
using Everest.Domain.Treasury;
using Everest.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Treasury;

/// <summary>Where a location stands: its own balance, what's on its way to it, and what it sent that hasn't arrived.</summary>
public readonly record struct Standing(decimal Balance, decimal Incoming, decimal Sending);

/// <summary>
/// The treasury's figures, worked out from the movements (nothing is stored twice): a location's balance is its
/// opening balance plus what was posted in, less what it sent. Money leaves as soon as it's sent and only arrives once
/// the receiver confirms it, so the company's total never changes on the way (R07-02).
/// </summary>
public sealed class TreasuryBooks(EverestDbContext db, CompanyClock clock)
{
    public static readonly CashMovementStatus[] Out = [CashMovementStatus.InTransit, CashMovementStatus.Posted];

    public async Task<Dictionary<Guid, Standing>> StandingsAsync(IReadOnlyCollection<CashLocation> locations)
    {
        var ids = locations.Select(l => l.Id).ToList();
        var sent = await db.CashMovements.AsNoTracking()
            .Where(m => m.FromId != null && ids.Contains(m.FromId.Value) && Out.Contains(m.Status))
            .GroupBy(m => new { Id = m.FromId!.Value, m.Status })
            .Select(g => new { g.Key.Id, g.Key.Status, Sum = g.Sum(m => m.Amount) })
            .ToListAsync();
        var received = await db.CashMovements.AsNoTracking()
            .Where(m => m.ToId != null && ids.Contains(m.ToId.Value) && Out.Contains(m.Status))
            .GroupBy(m => new { Id = m.ToId!.Value, m.Status })
            .Select(g => new { g.Key.Id, g.Key.Status, Sum = g.Sum(m => m.ToAmount ?? m.Amount) })
            .ToListAsync();

        decimal Sum<T>(IEnumerable<T> rows, Func<T, bool> match, Func<T, decimal> value) => rows.Where(match).Sum(value);
        return locations.ToDictionary(l => l.Id, l =>
        {
            var outAll = Sum(sent, s => s.Id == l.Id, s => s.Sum);
            var sending = Sum(sent, s => s.Id == l.Id && s.Status == CashMovementStatus.InTransit, s => s.Sum);
            var inPosted = Sum(received, r => r.Id == l.Id && r.Status == CashMovementStatus.Posted, r => r.Sum);
            var incoming = Sum(received, r => r.Id == l.Id && r.Status == CashMovementStatus.InTransit, r => r.Sum);
            return new Standing(l.OpeningBalance + inPosted - outAll, incoming, sending);
        });
    }

    public async Task<Standing> StandingAsync(CashLocation location) => (await StandingsAsync([location]))[location.Id];

    /// <summary>
    /// How much of each movement is already spoken for: allocated to an obligation, or the amount of an obligation it
    /// opened (an advance paid out, money taken in ahead, an employee's own money), or the partner's commission it
    /// collected, or the founder's account. Reversed and cancelled ones don't count.
    /// </summary>
    public async Task<Dictionary<Guid, decimal>> UsedAsync(IReadOnlyCollection<Guid> movementIds)
    {
        var allocated = await db.Allocations.AsNoTracking()
            .Where(a => a.MovementId != null && movementIds.Contains(a.MovementId.Value) && a.ReversedAt == null)
            .GroupBy(a => a.MovementId!.Value)
            .Select(g => new { Id = g.Key, Sum = g.Sum(a => a.Amount) })
            .ToListAsync();
        var opened = await db.Obligations.AsNoTracking()
            .Where(o => o.OriginMovementId != null && movementIds.Contains(o.OriginMovementId.Value) && o.CancelledAt == null)
            .GroupBy(o => o.OriginMovementId!.Value)
            .Select(g => new { Id = g.Key, Sum = g.Sum(o => o.Amount) })
            .ToListAsync();
        var collected = await db.Set<CommissionCollection>().AsNoTracking()
            .Where(c => c.MovementId != null && movementIds.Contains(c.MovementId.Value) && c.ReversedAt == null)
            .GroupBy(c => c.MovementId!.Value)
            .Select(g => new { Id = g.Key, Sum = g.Sum(c => c.Amount) })
            .ToListAsync();
        var founder = await db.FounderEntries.AsNoTracking()
            .Where(e => e.MovementId != null && movementIds.Contains(e.MovementId.Value))
            .Select(e => new { Id = e.MovementId!.Value, Sum = e.Amount })
            .ToListAsync();
        return allocated.Concat(opened).Concat(collected).Concat(founder).GroupBy(x => x.Id).ToDictionary(g => g.Key, g => g.Sum(x => x.Sum));
    }

    /// <summary>
    /// Posted payments that no longer say what they're for (R08-02): not booked to a cost centre, and with money not set
    /// against any debt, advance or account. It happens when the advance a payment opened is cancelled, or what it paid
    /// is taken back. Each with what's left of it, newest first.
    /// </summary>
    public async Task<List<MovementRow>> FreePaymentsAsync()
    {
        var unbooked = await db.CashMovements.AsNoTracking()
            .Where(m => m.Kind == CashMovementKind.Payment && m.Status == CashMovementStatus.Posted && m.ReversedById == null
                && m.CostCentreId == null)
            .Select(m => new { m.Id, m.Amount })
            .ToListAsync();
        var used = await UsedAsync(unbooked.Select(m => m.Id).ToList());
        var free = unbooked.Where(m => m.Amount > used.GetValueOrDefault(m.Id))
            .ToDictionary(m => m.Id, m => m.Amount - used.GetValueOrDefault(m.Id));
        var ids = free.Keys.ToList();
        return (await MovementRowsAsync(db.CashMovements.Where(m => ids.Contains(m.Id))))
            .Select(m => m with { Free = free[m.Id] })
            .ToList();
    }

    public async Task<DateOnly?> ClosedThroughAsync() =>
        await db.TreasuryCloses.AsNoTracking().OrderByDescending(c => c.At).Select(c => (DateOnly?)c.Through).FirstOrDefaultAsync();

    /// <summary>
    /// The day the books opened: the opening day of the first safe or account, which came in with its opening balance.
    /// Null while none was opened. What's dated before it is an opening balance from the old records (R08-01).
    /// </summary>
    public Task<DateOnly?> OpenedOnAsync() => OpenedOnAsync(db);

    /// <inheritdoc cref="OpenedOnAsync()"/>
    public static async Task<DateOnly?> OpenedOnAsync(EverestDbContext db) =>
        await db.CashLocations.AsNoTracking().MinAsync(l => (DateOnly?)l.OpenedOn);

    public async Task<SpendingPolicy?> SpendingAsync() =>
        await db.SpendingPolicies.AsNoTracking().OrderByDescending(p => p.Version).FirstOrDefaultAsync();

    /// <summary>
    /// Liquidity per currency (R08-03): open safes, custodies and banks. In-transit money is out of the sender and not
    /// yet in the receiver, so it's never available; money held for others is shown apart.
    /// </summary>
    public async Task<List<LiquidityLine>> LiquidityAsync()
    {
        var locations = await db.CashLocations.AsNoTracking().Where(l => l.ClosedOn == null).ToListAsync();
        var standings = await StandingsAsync(locations);
        var spending = await BudgetLedger.MonthlySpendingAsync(db, clock.Today, (await SpendingAsync())?.Monthly ?? []);
        // A currency has its line when the company holds it or planned spending in it. What was only booked in a
        // currency nothing is held in doesn't open a line of its own.
        return locations
            .Select(l => l.Currency)
            .Concat(spending.Where(s => s.Value.Planned).Select(s => s.Key))
            .Distinct()
            .Order()
            .Select(currency =>
            {
                var own = locations.Where(l => l.Currency == currency && l.CountsAsLiquidity).ToList();
                var available = own.Sum(l => standings[l.Id].Balance);
                var inTransit = own.Sum(l => standings[l.Id].Incoming);
                var heldForOthers = locations.Where(l => l.Currency == currency && !l.CountsAsLiquidity).Sum(l => standings[l.Id].Balance);
                var found = spending.TryGetValue(currency, out var monthly);
                var cover = new LiquidityCover(available, found ? monthly.Amount : null);
                return new LiquidityLine(
                    currency, available, inTransit, heldForOthers, cover.MonthlySpending, cover.Months, cover.Warning, found && monthly.FromCentres);
            })
            .ToList();
    }

    public async Task<List<LocationRow>> RowsAsync(IQueryable<CashLocation> query)
    {
        var locations = await query.AsNoTracking().OrderBy(l => l.ClosedOn != null).ThenBy(l => l.Name).ToListAsync();
        var standings = await StandingsAsync(locations);
        var ids = locations.Select(l => l.Id).ToList();
        var holderIds = locations.Select(l => l.HolderId).Distinct().ToList();
        var holders = await db.Users.AsNoTracking().Where(u => holderIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName);
        var lastCounts = (await db.CashCounts.AsNoTracking()
                .Where(c => ids.Contains(c.LocationId))
                .GroupBy(c => c.LocationId)
                .Select(g => g.OrderByDescending(c => c.CountedAt).First())
                .ToListAsync())
            .ToDictionary(c => c.LocationId);
        var today = clock.Today;
        return locations.Select(l =>
        {
            var s = standings[l.Id];
            var last = lastCounts.GetValueOrDefault(l.Id);
            return new LocationRow(
                l.Id, l.Name, l.Kind, l.Currency, l.HolderId, holders.GetValueOrDefault(l.HolderId, "—"), l.OpeningBalance, l.OpenedOn,
                l.LegacyRef, l.ClosedOn, s.Balance, s.Incoming, s.Sending,
                last is null ? null : new CountSummary(last.Id, last.CountedOn, last.Expected, last.Counted, last.Difference, last.Status),
                last?.CountedOn == today);
        }).ToList();
    }

    public async Task<List<MovementRow>> MovementRowsAsync(IQueryable<CashMovement> query, int take = 200)
    {
        var movements = await query.AsNoTracking().OrderByDescending(m => m.OperationOn).ThenByDescending(m => m.RecordedAt).Take(take).ToListAsync();
        var locationIds = movements.SelectMany(m => new[] { m.FromId, m.ToId }).OfType<Guid>().Distinct().ToList();
        var names = await db.CashLocations.AsNoTracking().Where(l => locationIds.Contains(l.Id)).ToDictionaryAsync(l => l.Id, l => l.Name);
        var userIds = movements.Select(m => m.RecordedById).Distinct().ToList();
        var users = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName);
        return movements.Select(m => Row(m, names, users)).ToList();
    }

    public static MovementRow Row(CashMovement m, IReadOnlyDictionary<Guid, string> names, IReadOnlyDictionary<Guid, string> users) =>
        new(m.Id, m.Kind, m.Status, m.FromId, m.FromId is { } f ? names.GetValueOrDefault(f) : null, m.ToId,
            m.ToId is { } t ? names.GetValueOrDefault(t) : null, m.Amount, m.Currency, m.ToAmount, m.ToCurrency, m.UsdRate,
            m.UsdEquivalent, m.OperationOn, m.RecordedAt, users.GetValueOrDefault(m.RecordedById), m.Counterparty, m.ActualRecipient,
            m.Description, m.EvidenceFileId, m.ExceptionReason, m.NeedsEvidence, m.DeclineReason, m.ReversalOfId, m.ReversedById,
            m.CostCentreId, m.SpendingClass, m.EnrollmentId, m.RecordedById);

    public async Task<List<CountRow>> CountRowsAsync(IQueryable<CashCount> query, int take = 60)
    {
        var counts = await query.AsNoTracking().OrderByDescending(c => c.CountedAt).Take(take).ToListAsync();
        var locationIds = counts.Select(c => c.LocationId).Distinct().ToList();
        var locations = await db.CashLocations.AsNoTracking().Where(l => locationIds.Contains(l.Id)).ToDictionaryAsync(l => l.Id);
        var userIds = counts.Select(c => c.ById).Distinct().ToList();
        var users = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName);
        return counts.Select(c => new CountRow(
            c.Id, c.LocationId, locations[c.LocationId].Name, locations[c.LocationId].Currency, c.CountedOn, c.CountedAt,
            users.GetValueOrDefault(c.ById), c.Expected, c.Counted, c.Difference, c.Status, c.Resolution)).ToList();
    }

    /// <summary>
    /// Company money in and out from <paramref name="from"/> to today, by currency. A movement with both ends is
    /// between two company locations (a transfer, an exchange, or the reversal of one), so it's left out.
    /// </summary>
    public async Task<List<FlowLine>> FlowsAsync(DateOnly from) =>
        (await db.CashMovements.AsNoTracking()
            .Where(m => m.OperationOn >= from && m.Status == CashMovementStatus.Posted && (m.FromId == null || m.ToId == null))
            .GroupBy(m => new { m.Currency, In = m.ToId != null })
            .Select(g => new { g.Key.Currency, g.Key.In, Sum = g.Sum(m => m.Amount) })
            .ToListAsync())
        .GroupBy(r => r.Currency)
        .OrderBy(g => g.Key)
        .Select(g => new FlowLine(g.Key, g.Where(r => r.In).Sum(r => r.Sum), g.Where(r => !r.In).Sum(r => r.Sum)))
        .ToList();
}
