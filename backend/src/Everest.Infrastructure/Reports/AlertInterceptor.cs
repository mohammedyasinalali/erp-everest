using System.Globalization;
using Everest.Domain.Common;
using Everest.Domain.Notifications;
using Everest.Domain.Partners;
using Everest.Domain.Reports;
using Everest.Domain.Sales;
using Everest.Domain.Students;
using Everest.Domain.Treasury;
using Everest.Infrastructure.Audit;
using Everest.Infrastructure.Identity;
using Everest.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Everest.Infrastructure.Reports;

/// <summary>
/// Raises the instant alerts of R12-03 in the same save as the change: large amounts (at or above the CEO's
/// threshold for that currency) and sensitive changes (always). Each alert is kept, and the management gets a
/// notification, except whoever made the change. Alerts carry names and amounts, never passports or salaries.
/// </summary>
public sealed class AlertInterceptor(IAuditActorAccessor actors, TimeProvider clock) : SaveChangesInterceptor
{
    private sealed record Candidate(AlertKind Kind, Dictionary<string, string> Data, string? Link, Currency? Currency = null, decimal? Amount = null)
    {
        public bool BySize => Amount is not null;
    }

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        if (eventData.Context is EverestDbContext db)
        {
            AddAlertsAsync(db, CancellationToken.None).GetAwaiter().GetResult();
        }

        return result;
    }

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        if (eventData.Context is EverestDbContext db)
        {
            await AddAlertsAsync(db, cancellationToken);
        }

        return result;
    }

    private async Task AddAlertsAsync(EverestDbContext db, CancellationToken ct)
    {
        var candidates = Detect(db.ChangeTracker);
        if (candidates.Count == 0)
        {
            return;
        }

        AlertPolicy? policy = null;
        if (candidates.Any(c => c.BySize))
        {
            policy = await db.AlertPolicies.AsNoTracking().OrderByDescending(p => p.Version).FirstOrDefaultAsync(ct);
        }

        var raised = candidates
            .Where(c => !c.BySize || (policy is not null && policy.IsLarge(c.Currency!.Value, c.Amount!.Value)))
            .ToList();
        if (raised.Count == 0)
        {
            return;
        }

        var actor = actors.Current;
        var now = clock.GetUtcNow();
        var recipients = await db.HoldersOf(Permissions.ViewReports)
            .Where(u => u.Id != actor.UserId)
            .Select(u => u.Id)
            .ToListAsync(ct);
        foreach (var c in raised)
        {
            // The context has already stamped its new records by now: what is added here is stamped here.
            db.Alerts.Add(EverestDbContext.Stamped(new Alert(c.Kind, c.Data, c.Link, now, actor.UserId, c.BySize ? policy!.Version : null)));
            var data = new Dictionary<string, string>(c.Data) { ["kind"] = c.Kind.ToString() };
            db.Notifications.AddRange(recipients.Select(id =>
                EverestDbContext.Stamped(new Notification(id, NotificationType.Alert, new Dictionary<string, string>(data), c.Link))));
        }
    }

    private static List<Candidate> Detect(ChangeTracker tracker)
    {
        var found = new List<Candidate>();
        PartnerCommission? PartnerOf(Guid id) =>
            tracker.Entries<PartnerCommission>().Select(e => e.Entity).FirstOrDefault(c => c.Id == id);

        foreach (var e in tracker.Entries<CommissionCollection>().Where(e => e.State == EntityState.Added))
        {
            if (PartnerOf(e.Entity.CommissionId) is { } pc)
            {
                found.Add(new Candidate(AlertKind.LargeCollection,
                    Money(e.Entity.Amount, pc.Currency, ("collectionKind", e.Entity.Kind.ToString()), ("student", StudentOf(pc))),
                    $"/commissions/{pc.Id}", pc.Currency, e.Entity.Amount));
            }
        }

        foreach (var e in tracker.Entries<CommissionClaim>().Where(e => e.State == EntityState.Modified && Became(e, nameof(CommissionClaim.Decision), ClaimDecision.LossApproved)))
        {
            var pc = PartnerOf(e.Entity.CommissionId);
            found.Add(new Candidate(AlertKind.LossApproved,
                Money(e.Entity.ApprovedLoss ?? 0, pc?.Currency, ("student", pc is null ? null : StudentOf(pc))),
                $"/commissions/{e.Entity.CommissionId}"));
        }

        foreach (var e in tracker.Entries<PartnerCommission>().Where(e => e.State == EntityState.Modified && e.Entity.ExceptionReason is not null))
        {
            var amountChanged = new[] { nameof(PartnerCommission.Gross), nameof(PartnerCommission.Tax), nameof(PartnerCommission.Bonus), nameof(PartnerCommission.ExceptionReason) }
                .Any(p => e.Property(p).IsModified && !Equals(e.Property(p).OriginalValue, e.Property(p).CurrentValue));
            if (amountChanged)
            {
                found.Add(new Candidate(AlertKind.CommissionOverridden,
                    Money(e.Entity.Total, e.Entity.Currency, ("reason", e.Entity.ExceptionReason), ("student", StudentOf(e.Entity))),
                    $"/commissions/{e.Entity.Id}"));
            }
        }

        // An approval pays all of an agent's requested payouts at once: one alert per agent and currency, for the cash
        // that went out. A commission settled in full against a grant or an advance pays nothing.
        var paid = tracker.Entries<Commission>()
            .Where(e => e.State == EntityState.Modified && Became(e, nameof(Commission.Status), CommissionStatus.Paid)
                        && e.Property(c => c.PayoutApprovedAt).IsModified)
            .Select(e => (Commission: e.Entity, Paid: e.Entity.Settled - e.Property(c => c.Settled).OriginalValue))
            .GroupBy(p => (p.Commission.AgentId, p.Commission.Amount.Currency));
        foreach (var g in paid)
        {
            var total = g.Sum(p => p.Paid);
            found.Add(new Candidate(AlertKind.LargePayout,
                Money(total, g.Key.Currency, ("agent", g.First().Commission.Agent?.FullName), ("count", g.Count().ToString(CultureInfo.InvariantCulture))),
                $"/agents/{g.Key.AgentId}", g.Key.Currency, total));
        }

        foreach (var e in tracker.Entries<Offer>().Where(e => e.State == EntityState.Modified && e.Entity.Cashback > 0
                     && Became(e, nameof(Offer.Status), OfferStatus.Approved)))
        {
            found.Add(new Candidate(AlertKind.LargeCashback,
                Money(e.Entity.Cashback, e.Entity.Currency, ("name", e.Entity.Lead?.FullName)),
                $"/sales/{e.Entity.LeadId}", e.Entity.Currency, e.Entity.Cashback));
        }

        foreach (var e in tracker.Entries<Agreement>().Where(e =>
                     (e.State == EntityState.Added && e.Entity.Status == AgreementStatus.Active)
                     || (e.State == EntityState.Modified && Became(e, nameof(Agreement.Status), AgreementStatus.Active))))
        {
            found.Add(new Candidate(AlertKind.AgreementActivated,
                Data(("partner", e.Entity.Partner?.Name), ("version", e.Entity.Version.ToString(CultureInfo.InvariantCulture))),
                $"/partners/{e.Entity.PartnerId}"));
        }

        foreach (var e in tracker.Entries<ApplicationUser>().Where(e => e.State == EntityState.Modified
                     && e.Property(u => u.Position).IsModified
                     && !Equals(e.Property(u => u.Position).OriginalValue, e.Property(u => u.Position).CurrentValue)))
        {
            found.Add(new Candidate(AlertKind.PositionChanged,
                Data(("user", e.Entity.FullName), ("from", e.Property(u => u.Position).OriginalValue), ("to", e.Entity.Position)),
                "/users"));
        }

        foreach (var e in tracker.Entries<CashMovement>().Where(e => e.State == EntityState.Added
                     && e.Entity.Kind == CashMovementKind.Payment && e.Entity.Status == CashMovementStatus.Posted))
        {
            found.Add(new Candidate(AlertKind.LargeCashPayment,
                Money(e.Entity.Amount, e.Entity.Currency, ("location", LocationName(tracker, e.Entity.FromId)), ("counterparty", e.Entity.Counterparty)),
                $"/treasury/locations/{e.Entity.FromId}", e.Entity.Currency, e.Entity.Amount));
        }

        foreach (var e in tracker.Entries<CashCount>().Where(e => e.State == EntityState.Added && e.Entity.Status == CashCountStatus.Open))
        {
            var location = tracker.Entries<CashLocation>().Select(l => l.Entity).FirstOrDefault(l => l.Id == e.Entity.LocationId);
            var data = Data(("location", location?.Name));
            data["difference"] = e.Entity.Difference.ToString("0.##", CultureInfo.InvariantCulture);
            if (location is not null)
            {
                data["currency"] = location.Currency.ToString();
            }

            found.Add(new Candidate(AlertKind.CashDifference, data, $"/treasury/locations/{e.Entity.LocationId}"));
        }

        foreach (var e in tracker.Entries<Allocation>().Where(e => e.State == EntityState.Added && e.Entity.Kind == AllocationKind.Settlement))
        {
            string? Party(Guid? id) => tracker.Entries<Obligation>().Select(o => o.Entity).FirstOrDefault(o => o.Id == id)?.PartyName;
            found.Add(new Candidate(AlertKind.TwoPartySettlement,
                Money(e.Entity.Amount, e.Entity.Currency, ("from", Party(e.Entity.SourceId)), ("to", Party(e.Entity.TargetId))),
                $"/treasury/obligations/{e.Entity.TargetId}"));
        }

        // Only that it changed: the number itself never goes into an alert.
        foreach (var e in tracker.Entries<Student>().Where(e => e.State == EntityState.Modified
                     && e.Property(s => s.PassportKey).OriginalValue is not null
                     && e.Property(s => s.PassportKey).IsModified
                     && !Equals(e.Property(s => s.PassportKey).OriginalValue, e.Property(s => s.PassportKey).CurrentValue)))
        {
            found.Add(new Candidate(AlertKind.PassportChanged, Data(("student", e.Entity.FullName)), $"/students/{e.Entity.Id}"));
        }

        return found;
    }

    private static bool Became<T>(EntityEntry e, string property, T value) where T : struct
    {
        var p = e.Property(property);
        return p.IsModified && Equals(p.CurrentValue, value) && !Equals(p.OriginalValue, value);
    }

    private static string? LocationName(ChangeTracker tracker, Guid? id) =>
        tracker.Entries<CashLocation>().Select(l => l.Entity).FirstOrDefault(l => l.Id == id)?.Name;

    private static string? StudentOf(PartnerCommission pc) => pc.Application?.Student?.FullName;

    private static Dictionary<string, string> Money(decimal amount, Currency? currency, params (string Key, string? Value)[] more)
    {
        var data = Data(more);
        data["amount"] = amount.ToString("0.##", CultureInfo.InvariantCulture);
        if (currency is not null)
        {
            data["currency"] = currency.Value.ToString();
        }

        return data;
    }

    private static Dictionary<string, string> Data(params (string Key, string? Value)[] values) =>
        values.Where(v => !string.IsNullOrEmpty(v.Value)).ToDictionary(v => v.Key, v => v.Value!);
}
