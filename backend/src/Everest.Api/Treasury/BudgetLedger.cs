using Everest.Domain.Common;
using Everest.Domain.Treasury;
using Everest.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Treasury;

/// <summary>One piece of booked spending: a payment, or a debt the company owes.</summary>
public sealed record SpendingItem(
    Guid Id, bool IsPayment, Guid CostCentreId, SpendingClass Class, Guid? EnrollmentId, Currency Currency, DateOnly On,
    decimal Spent, decimal Committed, string? Label)
{
    public decimal Total => Spent + Committed;
}

/// <summary>
/// The budgets' figures, worked out from what's booked (R08-02): nothing is stored twice. A booked debt counts in the
/// month it opened: spent as it's settled, committed for the rest. A booked payment counts in its own month, except
/// the part of it allocated to a booked debt, which that debt already counts, so nothing is spent twice.
/// </summary>
public static class BudgetLedger
{
    public static async Task<List<SpendingItem>> ItemsAsync(
        EverestDbContext db, DateOnly from, DateOnly toExclusive, Currency? currency = null, Guid? costCentreId = null)
    {
        var payments = await db.CashMovements.AsNoTracking()
            .Where(m => m.Kind == CashMovementKind.Payment && m.Status == CashMovementStatus.Posted && m.ReversedById == null
                && m.CostCentreId != null && m.OperationOn >= from && m.OperationOn < toExclusive
                && (currency == null || m.Currency == currency) && (costCentreId == null || m.CostCentreId == costCentreId))
            .Select(m => new { m.Id, m.CostCentreId, m.SpendingClass, m.EnrollmentId, m.Currency, m.OperationOn, m.Amount, m.Counterparty, m.Description })
            .ToListAsync();
        var ids = payments.Select(p => p.Id).ToList();
        var counted = await db.Allocations.AsNoTracking()
            .Where(a => a.MovementId != null && ids.Contains(a.MovementId.Value) && a.ReversedAt == null
                && db.Obligations.Any(o => o.Id == a.TargetId && o.CostCentreId != null))
            .GroupBy(a => a.MovementId!.Value)
            .Select(g => new { Id = g.Key, Sum = g.Sum(a => a.Amount) })
            .ToDictionaryAsync(x => x.Id, x => x.Sum);

        var debts = await db.Obligations.AsNoTracking()
            .Where(o => o.CostCentreId != null && o.CancelledAt == null && o.Direction == ObligationDirection.OwedByUs
                && o.Kind == ObligationKind.Debt && o.OpenedOn >= from && o.OpenedOn < toExclusive
                && (currency == null || o.Currency == currency) && (costCentreId == null || o.CostCentreId == costCentreId))
            .Select(o => new { o.Id, o.CostCentreId, o.SpendingClass, o.EnrollmentId, o.Currency, o.OpenedOn, o.Amount, o.Settled, o.PartyName, o.Reason })
            .ToListAsync();

        return payments
            .Select(p => new SpendingItem(p.Id, true, p.CostCentreId!.Value, p.SpendingClass!.Value, p.EnrollmentId, p.Currency, p.OperationOn,
                p.Amount - counted.GetValueOrDefault(p.Id), 0, p.Counterparty ?? p.Description))
            .Where(i => i.Spent > 0)
            .Concat(debts.Select(o => new SpendingItem(o.Id, false, o.CostCentreId!.Value, o.SpendingClass!.Value, o.EnrollmentId, o.Currency,
                o.OpenedOn, o.Settled, o.Amount - o.Settled, $"{o.PartyName}: {o.Reason}")))
            .OrderBy(i => i.On)
            .ToList();
    }

    /// <summary>The budget in force: the latest approved one for each centre and currency of the month.</summary>
    public static async Task<Dictionary<(Guid, Currency), Budget>> BudgetsAsync(EverestDbContext db, DateOnly month, Guid? costCentreId = null) =>
        (await db.Budgets.AsNoTracking()
            .Where(b => b.Month == month && b.Status == BudgetStatus.Approved && (costCentreId == null || b.CostCentreId == costCentreId))
            .ToListAsync())
        .GroupBy(b => (b.CostCentreId, b.Currency))
        .ToDictionary(g => g.Key, g => g.OrderByDescending(b => b.DecidedAt).ThenByDescending(b => b.ProposedAt).First());

    public static async Task<Dictionary<(Guid, Currency), BudgetUse>> UseAsync(EverestDbContext db, DateOnly month, Guid? costCentreId = null)
    {
        var budgets = await BudgetsAsync(db, month, costCentreId);
        var overruns = (await db.BudgetOverruns.AsNoTracking()
                .Where(o => o.Month == month && o.Status == OverrunStatus.Approved && (costCentreId == null || o.CostCentreId == costCentreId))
                .ToListAsync())
            .GroupBy(o => (o.CostCentreId, o.Currency))
            .ToDictionary(g => g.Key, g => g.Sum(o => o.Amount));
        var items = (await ItemsAsync(db, month, month.AddMonths(1), costCentreId: costCentreId))
            .GroupBy(i => (i.CostCentreId, i.Currency))
            .ToDictionary(g => g.Key, g => (Spent: g.Sum(i => i.Spent), Committed: g.Sum(i => i.Committed)));
        return budgets.Keys.Concat(items.Keys).Concat(overruns.Keys).Distinct().ToDictionary(k => k, k =>
        {
            var used = items.GetValueOrDefault(k);
            return new BudgetUse(budgets.TryGetValue(k, out var b) ? b.Amount : null, overruns.GetValueOrDefault(k), used.Spent, used.Committed);
        });
    }

    /// <summary>
    /// Refuses new spending that would pass a centre's budget for its month (R08-02): over the budget needs the CEO's
    /// leave first. Spending with no budget set for that month and currency isn't stopped; it's shown as unbudgeted.
    /// Locks the centre so two payments at once can't both fit in the same room.
    /// </summary>
    public static async Task<Microsoft.AspNetCore.Http.HttpResults.ProblemHttpResult?> CheckAsync(
        EverestDbContext db, Guid costCentreId, DateOnly day, Currency currency, decimal amount)
    {
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM cost_centres WHERE id = {costCentreId} FOR UPDATE");
        var month = Budgets.MonthOf(day);
        var use = (await UseAsync(db, month, costCentreId)).GetValueOrDefault((costCentreId, currency));
        var over = use.OverBy(amount);
        return over == 0
            ? null
            : Common.Problems.Conflict("over_budget", $"This passes the budget by {over:0.##} {currency}: it needs the CEO's leave first.",
                new Dictionary<string, object?>
                {
                    ["costCentreId"] = costCentreId,
                    ["month"] = month,
                    ["currency"] = currency,
                    ["limit"] = use.Limit,
                    ["used"] = use.Used,
                    ["overBy"] = over,
                });
    }

    /// <summary>
    /// The approved monthly spending per currency (R08-03) from this month's budgets in force. A currency with no budget
    /// this month falls back to what the CEO entered by hand.
    /// </summary>
    public static async Task<Dictionary<Currency, (decimal Amount, bool FromBudgets)>> MonthlySpendingAsync(
        EverestDbContext db, DateOnly today, Dictionary<Currency, decimal> byHand)
    {
        var fromBudgets = (await BudgetsAsync(db, Budgets.MonthOf(today)))
            .GroupBy(kv => kv.Key.Item2)
            .ToDictionary(g => g.Key, g => g.Sum(kv => kv.Value.Amount));
        var result = byHand.ToDictionary(kv => kv.Key, kv => (kv.Value, false));
        foreach (var (currency, amount) in fromBudgets.Where(kv => kv.Value > 0))
        {
            result[currency] = (amount, true);
        }

        return result;
    }
}
