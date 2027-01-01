using Everest.Api.Common;
using Everest.Domain.Agents;
using Everest.Domain.Applications;
using Everest.Domain.Common;
using Everest.Domain.Employees;
using Everest.Domain.Partners;
using Everest.Domain.Reports;
using Everest.Domain.Sales;
using Everest.Domain.Students;
using Everest.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Reports;

/// <summary>What the dashboard covers: a named period or custom dates, and one market or currency when asked.</summary>
/// <param name="Market">A market's id, or <see cref="ManagementFigures.NoMarket"/> for the students and agents of none.</param>
public record PeriodQuery(string? Period, Guid? Season, DateOnly? From, DateOnly? To, string? Market = null, Currency? Currency = null);

/// <summary>Thrown for a period the dashboard can't show (bad dates, unknown season or metric).</summary>
public sealed class PeriodException(string field, string message) : Exception(message)
{
    public string Field { get; } = field;
}

/// <summary>
/// The management figures (R12-01, R12-02). Each card and its details list come from the same rows, so a list
/// always adds up to its card under the same filters.
/// </summary>
public sealed class ManagementFigures(EverestDbContext db, CompanyClock clock, Everest.Api.Treasury.TreasuryBooks treasury)
{
    public static readonly string[] Periods = ["day", "month", "year", "season", "custom"];

    public static readonly string[] Metrics =
        ["applications", "applicants", "registrations", "people", "collections", "profit", "receivables", "commitments", "shares", "payouts", "netAssets",
            "liquidity", "aging"];

    public const string NoMarket = "none";

    private const int MaxDays = 800;

    private const int MaxRows = 500;

    /// <summary>The two parts of what partners owe: what the deputy confirmed, which is the card, and what is only expected.</summary>
    private static readonly string[] ReceivableParts = ["Confirmed", "Expected"];

    private static readonly CommissionStatus[] Committed = [CommissionStatus.Due, CommissionStatus.PayoutRequested];

    private record Range(DateOnly From, DateOnly To);

    /// <summary>
    /// A student's market is their agent's (R03-02). The treasury's money and what waits for a decision are the whole
    /// company's: they are never narrowed to a market, only to a currency.
    /// </summary>
    private record Scope(bool ByMarket, Guid? Market, Currency? Currency)
    {
        public static readonly Scope All = new(false, null, null);

        public bool Has(Currency currency) => Currency is null || Currency == currency;
    }

    private async Task<Scope> ScopeAsync(PeriodQuery q)
    {
        if (string.IsNullOrWhiteSpace(q.Market))
        {
            return Scope.All with { Currency = q.Currency };
        }

        if (q.Market == NoMarket)
        {
            return new Scope(true, null, q.Currency);
        }

        return Guid.TryParse(q.Market, out var id) && await db.Markets.AnyAsync(m => m.Id == id)
            ? new Scope(true, id, q.Currency)
            : throw new PeriodException("market", "Unknown market.");
    }

    private IQueryable<Guid> StudentsIn(Scope s) => db.Students
        .Where(x => (x.Agent == null ? null : x.Agent.MarketId) == s.Market)
        .Select(x => x.Id);

    private record Window(string Period, DateOnly From, DateOnly To, Season? Season, List<Season> Seasons);

    // ── The dashboard ────────────────────────────────────────────────────────

    public async Task<ManagementSummary> SummaryAsync(PeriodQuery query)
    {
        var today = clock.Today;
        var w = await WindowAsync(query, today);
        var scope = await ScopeAsync(query);
        var range = new Range(w.From, w.To);
        var dataSince = await DataSinceAsync();

        var commitments = (await CommissionRowsAsync(Committed, scope))
            .GroupBy(r => (r.Status, r.Currency))
            .OrderBy(g => g.Key.Status).ThenBy(g => g.Key.Currency)
            .Select(g => new CommitmentLine(g.Key.Status.ToString(), new MoneyDto(g.Sum(r => r.Amount), g.Key.Currency), g.Count()))
            .ToList();

        var receivables = await ReceivableRowsAsync(scope);
        var collections = (await CollectionRowsAsync(range, scope))
            .GroupBy(c => c.Currency)
            .OrderBy(g => g.Key)
            .Select(g => new CollectionLine(
                g.Key,
                g.Where(c => c.Kind == CollectionType.Cash).Sum(c => c.Amount),
                g.Where(c => c.Kind == CollectionType.RestrictedBalance).Sum(c => c.Amount),
                g.Where(c => c.Kind == CollectionType.Scholarships).Sum(c => c.Amount),
                g.Sum(c => c.Amount)))
            .ToList();
        var profit = (await ProfitRowsAsync(range, scope))
            .GroupBy(p => p.Currency)
            .OrderBy(g => g.Key)
            .Select(g => new ProfitLine(
                g.Key, g.Sum(p => p.Partner), g.Sum(p => p.Confirmed), g.Sum(p => p.Agent), g.Sum(p => p.Cashback), g.Sum(p => p.Services),
                g.Sum(p => p.Profit)))
            .ToList();

        TargetView? target = null;
        SeasonView? season = null;
        if (w.Season is { } s)
        {
            var asOf = today < s.EndsOn ? today : s.EndsOn;
            season = new SeasonView(s.Id, s.Name, s.StartsOn, s.EndsOn, s.Target, s.DaysElapsed(today), s.DaysElapsed(s.EndsOn), s.DaysLeft(today));
            // The target is the whole company's: one market against it would only mislead.
            if (!scope.ByMarket)
            {
                var achieved = asOf < s.StartsOn ? new CountsView(0, 0, 0, 0) : await CountsAsync(new Range(s.StartsOn, asOf), scope);
                var daysLeft = s.DaysLeft(today);
                target = new TargetView(s.Target, daysLeft, daysLeft == 0,
                    Pace(new TargetPace(s.Target, achieved.RegisteredPeople, daysLeft)),
                    Pace(new TargetPace(s.Target, achieved.Registrations, daysLeft)));
            }
        }

        return new ManagementSummary(
            clock.Now,
            today,
            w.Period,
            w.From,
            w.To,
            season,
            w.Seasons.OrderByDescending(x => x.StartsOn).Select(x => new SeasonRow(x.Id, x.Name, x.StartsOn, x.EndsOn, x.Target)).ToList(),
            dataSince,
            await LiquidityAsync(scope),
            (await NetAssetsAsync()).Where(n => scope.Has(n.Currency)).ToList(),
            commitments,
            await ApprovalsAsync(),
            new ReceivablesView(
                Sum(receivables.Where(r => r.Confirmed).Select(r => (r.Currency, r.Amount))),
                Sum(receivables.Where(r => !r.Confirmed).Select(r => (r.Currency, r.Amount)))),
            collections,
            profit,
            await CountsAsync(range, scope),
            target,
            await ComparisonsAsync(today, w, dataSince, scope),
            await AgingAsync(scope));
    }

    private static PaceView Pace(TargetPace p) => new(p.Achieved, p.Remaining, p.RequiredDaily, p.Shortfall, p.Reached);

    // ── Details behind a card ────────────────────────────────────────────────

    public async Task<DetailsPage> DetailsAsync(string metric, PeriodQuery query)
    {
        if (!Metrics.Contains(metric))
        {
            throw new PeriodException("metric", "Unknown figure.");
        }

        var w = await WindowAsync(query, clock.Today);
        var scope = await ScopeAsync(query);
        var range = new Range(w.From, w.To);
        List<(DetailRow Row, Currency? Currency, decimal Amount)> rows = metric switch
        {
            "applications" => (await ApplicationRowsAsync(range, scope))
                .Select(a => (new DetailRow(a.Code, $"{a.Student} · {a.University}", a.On, null, $"/applications/{a.Id}"), (Currency?)null, 0m)).ToList(),
            "applicants" => (await ApplicationRowsAsync(range, scope)).GroupBy(a => a.StudentId)
                .Select(g => (new DetailRow(g.First().Student, string.Join(" · ", g.Select(a => a.Code)), g.Min(a => a.On), null, $"/students/{g.Key}"), (Currency?)null, 0m)).ToList(),
            "registrations" => (await RegistrationRowsAsync(range, scope))
                .Select(r => (new DetailRow(r.Student, r.University, r.On, null, $"/students/{r.StudentId}"), (Currency?)null, 0m)).ToList(),
            "people" => (await RegistrationRowsAsync(range, scope)).GroupBy(r => r.StudentId)
                .Select(g => (new DetailRow(g.First().Student, string.Join(" · ", g.Select(r => r.University)), g.Min(r => r.On), null, $"/students/{g.Key}"), (Currency?)null, 0m)).ToList(),
            "collections" => (await CollectionRowsAsync(range, scope))
                .Select(c => (new DetailRow(c.Student, c.Code, c.On, new MoneyDto(c.Amount, c.Currency), $"/commissions/{c.CommissionId}"), (Currency?)c.Currency, c.Amount)).ToList(),
            "profit" => (await ProfitRowsAsync(range, scope))
                .Select(p => (new DetailRow(p.Student, p.University, p.On, new MoneyDto(p.Profit, p.Currency), $"/students/{p.StudentId}"), (Currency?)p.Currency, p.Profit)).ToList(),
            // Each row says whether it was confirmed, the confirmed ones first: they are the card (R12-01).
            "receivables" => (await ReceivableRowsAsync(scope)).OrderBy(r => !r.Confirmed)
                .Select(r => (new DetailRow(r.Student, r.Code, null, new MoneyDto(r.Amount, r.Currency), $"/commissions/{r.Id}",
                    r.Confirmed ? ReceivableParts[0] : ReceivableParts[1]), (Currency?)r.Currency, r.Amount)).ToList(),
            "liquidity" => (await LiquidRowsAsync(scope))
                .Select(l => (new DetailRow(l.Location.Name, null, null, new MoneyDto(l.Balance, l.Location.Currency), $"/treasury/locations/{l.Location.Id}"), (Currency?)l.Location.Currency, l.Balance)).ToList(),
            "netAssets" => (await NetAssetRowsAsync()).Where(r => scope.Has(r.Currency))
                .Select(r => (new DetailRow(r.Title, r.About, null, new MoneyDto(r.Amount, r.Currency), r.Link, r.Part.ToString()), (Currency?)r.Currency, r.Amount)).ToList(),
            // What the company owes counts as a minus, as in the net assets.
            "aging" => (await AgingRowsAsync(scope))
                .Select(r => (r, Signed: r.Group == AgingGroup.OwedByUs ? -r.Amount : r.Amount))
                .Select(x => (new DetailRow(x.r.Title, x.r.About, x.r.DueOn, new MoneyDto(x.Signed, x.r.Currency), x.r.Link, x.r.Group.ToString()),
                    (Currency?)x.r.Currency, x.Signed)).ToList(),
            "commitments" => Commission(await CommissionRowsAsync(Committed, scope)),
            "shares" => Commission(await CommissionRowsAsync([CommissionStatus.Entered], scope)),
            _ => Commission(await CommissionRowsAsync([CommissionStatus.PayoutRequested], scope)),
        };

        // What is only expected never goes into the card's total: each of the two is totalled by itself.
        var parts = metric == "receivables"
            ? ReceivableParts.Select(part => rows.Where(r => r.Row.Part == part).ToList())
                .Select((of, i) => new DetailPart(ReceivableParts[i], of.Count, Sum(of.Select(r => (r.Currency!.Value, r.Amount))))).ToList()
            : null;
        return new DetailsPage(
            metric, w.From, w.To, rows.Count,
            parts?[0].Sums ?? Sum(rows.Where(r => r.Currency is not null).Select(r => (r.Currency!.Value, r.Amount))),
            rows.Take(MaxRows).Select(r => r.Row).ToList(),
            parts);
    }

    private static List<(DetailRow, Currency?, decimal)> Commission(List<CommissionRow> rows) =>
        rows.Select(c => (new DetailRow(c.Agent, c.Student, null, new MoneyDto(c.Amount, c.Currency), $"/agents/{c.AgentId}"), (Currency?)c.Currency, c.Amount)).ToList();

    private static List<MoneyDto> Sum(IEnumerable<(Currency Currency, decimal Amount)> amounts) =>
        amounts.GroupBy(a => a.Currency).OrderBy(g => g.Key).Select(g => new MoneyDto(g.Sum(a => a.Amount), g.Key)).ToList();

    // ── The period ───────────────────────────────────────────────────────────

    private async Task<Window> WindowAsync(PeriodQuery q, DateOnly today)
    {
        var seasons = await db.Seasons.AsNoTracking().OrderBy(s => s.StartsOn).ToListAsync();
        Season? season;
        if (q.Season is { } id)
        {
            season = seasons.SingleOrDefault(s => s.Id == id) ?? throw new PeriodException("season", "Unknown season.");
        }
        else
        {
            season = seasons.FirstOrDefault(s => s.StartsOn <= today && s.EndsOn >= today)
                     ?? seasons.LastOrDefault(s => s.StartsOn <= today)
                     ?? seasons.FirstOrDefault();
        }

        // With no period asked for, the season's own: its first day to today. A season that hasn't started has no such
        // period yet, and it can be the only one there is, so the dashboard opens on this month instead of refusing
        // (R12-01). A period asked for by name keeps its rules.
        var period = q.Period ?? (season is null || season.StartsOn > today ? "month" : "season");
        if (!Periods.Contains(period))
        {
            throw new PeriodException("period", "Unknown period.");
        }

        (DateOnly from, DateOnly to) = period switch
        {
            "day" => (today, today),
            "month" => (new DateOnly(today.Year, today.Month, 1), today),
            "year" => (new DateOnly(today.Year, 1, 1), today),
            "season" when season is null => throw new PeriodException("season", "Set up a season first."),
            "season" => (season.StartsOn, today < season.EndsOn ? today : season.EndsOn),
            _ => (q.From ?? throw new PeriodException("from", "Pick the first day."), q.To ?? throw new PeriodException("to", "Pick the last day.")),
        };
        if (to < from)
        {
            throw new PeriodException("to", "The last day comes after the first.");
        }

        if (to.DayNumber - from.DayNumber > MaxDays)
        {
            throw new PeriodException("to", "Pick a shorter period.");
        }

        return new Window(period, from, to, season, seasons);
    }

    /// <summary>The first day anything was recorded: comparing with days before it says "not available", not zero.</summary>
    private async Task<DateOnly?> DataSinceAsync()
    {
        var firstApplication = await Submissions.MinAsync(c => (DateTimeOffset?)c.At);
        var firstEnrollment = await db.Enrollments.MinAsync(e => (DateOnly?)e.EnrolledOn);
        DateOnly? fromApplication = firstApplication is { } at ? clock.DayOf(at) : null;
        return (fromApplication, firstEnrollment) switch
        {
            (null, null) => null,
            ({ } a, null) => a,
            (null, { } e) => e,
            ({ } a, { } e) => a < e ? a : e,
        };
    }

    // ── Comparisons (R12-02) ─────────────────────────────────────────────────

    private async Task<List<ComparisonView>> ComparisonsAsync(DateOnly today, Window w, DateOnly? dataSince, Scope scope)
    {
        var spans = new List<(string Span, Range Current, Range? Previous, string? Why)>
        {
            ("Day", new Range(today, today), new Range(today.AddDays(-1), today.AddDays(-1)), null),
        };

        var monthStart = new DateOnly(today.Year, today.Month, 1);
        var lastMonth = monthStart.AddMonths(-1);
        spans.Add(("Month", new Range(monthStart, today),
            new Range(lastMonth, lastMonth.AddDays(Math.Min(today.Day, DateTime.DaysInMonth(lastMonth.Year, lastMonth.Month)) - 1)), null));

        var yearStart = new DateOnly(today.Year, 1, 1);
        var sameDayLastYear = today.Month == 2 && today.Day == 29 ? new DateOnly(today.Year - 1, 2, 28) : today.AddYears(-1);
        spans.Add(("Year", new Range(yearStart, today), new Range(yearStart.AddYears(-1), sameDayLastYear), null));

        if (w.Season is { } s)
        {
            var elapsed = s.DaysElapsed(today);
            var current = new Range(s.StartsOn, s.StartsOn.AddDays(Math.Max(elapsed, 1) - 1));
            var previous = w.Seasons.LastOrDefault(x => x.StartsOn < s.StartsOn);
            if (elapsed == 0)
            {
                spans.Add(("Season", current, null, "notStarted"));
            }
            else if (previous is null)
            {
                spans.Add(("Season", current, null, "noPreviousSeason"));
            }
            else
            {
                var days = Math.Min(elapsed, previous.DaysElapsed(previous.EndsOn));
                spans.Add(("Season", current, new Range(previous.StartsOn, previous.StartsOn.AddDays(days - 1)), null));
            }
        }

        var result = new List<ComparisonView>();
        foreach (var (span, current, previous, why) in spans)
        {
            var now = why == "notStarted" ? new CountsView(0, 0, 0, 0) : await CountsAsync(current, scope);
            var reason = why ?? (previous is null || dataSince is null || previous.From < dataSince ? "noData" : null);
            var before = reason is null ? await CountsAsync(previous!, scope) : null;
            result.Add(new ComparisonView(span, current.From, current.To, previous?.From, previous?.To, reason,
            [
                Change("applications", now.Applications, before?.Applications),
                Change("applicants", now.Applicants, before?.Applicants),
                Change("registrations", now.Registrations, before?.Registrations),
                Change("people", now.RegisteredPeople, before?.RegisteredPeople),
            ]));
        }

        return result;
    }

    /// <summary>The spec's comparison rule: the change over the earlier figure; no rate when that is zero.</summary>
    public static MetricChange Change(string metric, int current, int? previous) =>
        previous is not { } p
            ? new MetricChange(metric, current, null, null, null)
            : new MetricChange(metric, current, p, current - p, p > 0 ? Math.Round((current - p) * 100m / p, 1) : null);

    // ── Counts ───────────────────────────────────────────────────────────────

    /// <summary>When each application was submitted: its first stage, on the business clock.</summary>
    private IQueryable<ApplicationStageChange> Submissions => db.ApplicationStageChanges.AsNoTracking().Where(c => c.From == null);

    private IQueryable<StudentApplication> ApplicationsIn(Range r, Scope s)
    {
        var from = clock.StartOf(r.From);
        var to = clock.StartOf(r.To.AddDays(1));
        var submitted = Submissions.Where(c => c.At >= from && c.At < to).Select(c => c.ApplicationId);
        var applications = db.Applications.AsNoTracking().Where(a => submitted.Contains(a.Id));
        return s.ByMarket ? applications.Where(a => StudentsIn(s).Contains(a.StudentId)) : applications;
    }

    private IQueryable<Enrollment> RegistrationsIn(Range r, Scope s)
    {
        var registrations = db.Enrollments.AsNoTracking().Live().Where(e => e.EnrolledOn >= r.From && e.EnrolledOn <= r.To);
        return s.ByMarket ? registrations.Where(e => StudentsIn(s).Contains(e.StudentId)) : registrations;
    }

    private async Task<CountsView> CountsAsync(Range r, Scope s) => new(
        await ApplicationsIn(r, s).CountAsync(),
        await ApplicationsIn(r, s).Select(a => a.StudentId).Distinct().CountAsync(),
        await RegistrationsIn(r, s).CountAsync(),
        await RegistrationsIn(r, s).Select(e => e.StudentId).Distinct().CountAsync());

    private record ApplicationRow(Guid Id, string Code, Guid StudentId, string Student, string University, DateOnly On);

    private async Task<List<ApplicationRow>> ApplicationRowsAsync(Range r, Scope s) =>
        (await (from a in ApplicationsIn(r, s)
                join c in Submissions on a.Id equals c.ApplicationId
                orderby c.At
                select new { a.Id, a.Code, a.StudentId, Student = a.Student.FullName, University = a.University.Name, c.At })
            .ToListAsync())
        .Select(a => new ApplicationRow(a.Id, a.Code, a.StudentId, a.Student, a.University, clock.DayOf(a.At)))
        .ToList();

    private record RegistrationRow(Guid StudentId, string Student, string University, DateOnly On);

    private Task<List<RegistrationRow>> RegistrationRowsAsync(Range r, Scope s) =>
        RegistrationsIn(r, s)
            .OrderBy(e => e.EnrolledOn)
            .Select(e => new RegistrationRow(e.StudentId, e.Student.FullName, e.University.Name, e.EnrolledOn))
            .ToListAsync();

    // ── Money ────────────────────────────────────────────────────────────────

    private record CollectionRow(Guid CommissionId, string Code, string Student, Currency Currency, CollectionType Kind, decimal Amount, DateOnly On);

    private Task<List<CollectionRow>> CollectionRowsAsync(Range r, Scope s) =>
        (from c in db.Set<CommissionCollection>().AsNoTracking()
         join pc in PartnerCommissionsIn(s) on c.CommissionId equals pc.Id
         where c.ReceivedOn >= r.From && c.ReceivedOn <= r.To && c.ReversedAt == null
         orderby c.ReceivedOn
         select new CollectionRow(pc.Id, pc.Application.Code, pc.Application.Student.FullName, pc.Currency, c.Kind, c.Amount, c.ReceivedOn))
        .ToListAsync();

    private IQueryable<PartnerCommission> PartnerCommissionsIn(Scope s)
    {
        var commissions = db.PartnerCommissions.AsNoTracking();
        if (s.Currency is { } currency)
        {
            commissions = commissions.Where(pc => pc.Currency == currency);
        }

        return s.ByMarket ? commissions.Where(pc => StudentsIn(s).Contains(pc.Application.StudentId)) : commissions;
    }

    private record ReceivableRow(Guid Id, string Code, string Student, Currency Currency, decimal Amount, bool Confirmed, DateOnly? ExpectedOn);

    /// <summary>What partners still owe on open commissions (positive only), split by whether it was confirmed.</summary>
    private async Task<List<ReceivableRow>> ReceivableRowsAsync(Scope s)
    {
        var rows = await PartnerCommissionsIn(s)
            .Where(pc => pc.Status != PartnerCommissionStatus.Closed && pc.Status != PartnerCommissionStatus.Collected)
            .Select(pc => new
            {
                pc.Id,
                pc.Application.Code,
                Student = pc.Application.Student.FullName,
                pc.Currency,
                Entitlement = pc.ConfirmedAmount ?? (pc.Gross - pc.Tax + pc.Bonus),
                Collected = db.Set<CommissionCollection>().Where(c => c.CommissionId == pc.Id && c.ReversedAt == null).Sum(c => (decimal?)c.Amount) ?? 0,
                Losses = db.CommissionClaims.Where(c => c.CommissionId == pc.Id).Sum(c => c.ApprovedLoss) ?? 0,
                Confirmed = pc.ConfirmedAmount != null,
                pc.ExpectedOn,
            })
            .ToListAsync();
        return rows
            .Select(r => new ReceivableRow(r.Id, r.Code, r.Student, r.Currency, r.Entitlement - r.Collected - r.Losses, r.Confirmed, r.ExpectedOn))
            .Where(r => r.Amount > 0)
            .OrderBy(r => r.Code)
            .ToList();
    }

    private record CommissionRow(Guid AgentId, string Agent, string Student, CommissionStatus Status, Currency Currency, decimal Amount);

    private Task<List<CommissionRow>> CommissionRowsAsync(CommissionStatus[] statuses, Scope s) =>
        db.Commissions.AsNoTracking().Live()
            .Where(c => statuses.Contains(c.Status))
            .Where(c => !s.ByMarket || c.Agent.MarketId == s.Market)
            .Where(c => s.Currency == null || c.Amount.Currency == s.Currency)
            .OrderBy(c => c.Agent.FullName)
            .Select(c => new CommissionRow(c.AgentId, c.Agent.FullName, c.Enrollment.Student.FullName, c.Status, c.Amount.Currency, c.Amount.Amount - c.Settled))
            .ToListAsync();

    private record ProfitRow(
        Guid StudentId, string Student, string University, DateOnly On, Currency Currency, decimal Partner, decimal Confirmed, decimal Agent,
        decimal Cashback, decimal Services)
    {
        public decimal Profit => Partner - Agent - Cashback - Services;
    }

    /// <summary>
    /// One row per registration and currency: what Everest earns on it, less the agent, the cashback and what the
    /// student's services cost beyond what the student paid for them (R02-03). A service tied to no registration counts
    /// against the student's first registration in the period.
    /// </summary>
    private async Task<List<ProfitRow>> ProfitRowsAsync(Range r, Scope s)
    {
        var enrollments = await RegistrationsIn(r, s)
            .Select(e => new { e.Id, e.StudentId, Student = e.Student.FullName, University = e.University.Name, e.EnrolledOn })
            .ToListAsync();
        var ids = enrollments.Select(e => e.Id).ToList();

        var partner = await db.PartnerCommissions.AsNoTracking()
            .Where(pc => pc.Application.EnrollmentId != null && ids.Contains(pc.Application.EnrollmentId!.Value))
            .Select(pc => new
            {
                EnrollmentId = pc.Application.EnrollmentId!.Value,
                pc.Currency,
                Net = (pc.ConfirmedAmount ?? (pc.Gross - pc.Tax + pc.Bonus))
                      - (db.CommissionClaims.Where(c => c.CommissionId == pc.Id).Sum(c => c.ApprovedLoss) ?? 0),
                Confirmed = pc.ConfirmedAmount != null,
            })
            .ToListAsync();
        var agent = await db.Commissions.AsNoTracking()
            .Where(c => ids.Contains(c.EnrollmentId))
            .Select(c => new { c.EnrollmentId, c.Amount.Currency, c.Amount.Amount })
            .ToListAsync();
        var cashback = await (
                from o in db.Offers.AsNoTracking()
                join a in db.Applications on o.ApplicationId equals a.Id
                where o.Status == OfferStatus.Approved && o.Cashback > 0 && a.EnrollmentId != null && ids.Contains(a.EnrollmentId!.Value)
                select new { EnrollmentId = a.EnrollmentId!.Value, o.Currency, o.Cashback })
            .ToListAsync();

        var studentIds = enrollments.Select(e => e.StudentId).Distinct().ToList();
        var firstOf = enrollments.GroupBy(e => e.StudentId)
            .ToDictionary(g => g.Key, g => g.OrderBy(e => e.EnrolledOn).ThenBy(e => e.Id).First().Id);
        var services = (await db.StudentServices.AsNoTracking()
                .Where(x => x.Status != ServiceStatus.Cancelled && x.Cost != x.Price
                            && (x.EnrollmentId != null ? ids.Contains(x.EnrollmentId.Value) : studentIds.Contains(x.StudentId)))
                .Select(x => new { x.EnrollmentId, x.StudentId, x.Currency, Net = x.Cost - x.Price })
                .ToListAsync())
            .Select(x => new { EnrollmentId = x.EnrollmentId ?? firstOf[x.StudentId], x.Currency, x.Net })
            .ToList();

        var keys = partner.Select(p => (p.EnrollmentId, p.Currency))
            .Concat(agent.Select(a => (a.EnrollmentId, a.Currency)))
            .Concat(cashback.Select(c => (c.EnrollmentId, c.Currency)))
            .Concat(services.Select(x => (x.EnrollmentId, x.Currency)))
            .Where(k => s.Has(k.Currency))
            .Distinct();
        var byId = enrollments.ToDictionary(e => e.Id);
        return keys
            .Select(k =>
            {
                var e = byId[k.EnrollmentId];
                return new ProfitRow(e.StudentId, e.Student, e.University, e.EnrolledOn, k.Currency,
                    partner.Where(p => p.EnrollmentId == k.EnrollmentId && p.Currency == k.Currency).Sum(p => p.Net),
                    partner.Where(p => p.EnrollmentId == k.EnrollmentId && p.Currency == k.Currency && p.Confirmed).Sum(p => p.Net),
                    agent.Where(a => a.EnrollmentId == k.EnrollmentId && a.Currency == k.Currency).Sum(a => a.Amount),
                    cashback.Where(c => c.EnrollmentId == k.EnrollmentId && c.Currency == k.Currency).Sum(c => c.Cashback),
                    services.Where(x => x.EnrollmentId == k.EnrollmentId && x.Currency == k.Currency).Sum(x => x.Net));
            })
            .OrderBy(p => p.On).ThenBy(p => p.Student)
            .ToList();
    }

    private enum NetPart
    {
        Cash,
        OwedToUs,
        Commissions,
        Grants,
        Assets,
        OwedByUs,
    }

    private record NetAssetRow(NetPart Part, string Title, string? About, Currency Currency, decimal Amount, string Link);

    /// <summary>Everything the company owns, and what it owes as a minus. Nothing is in two of them: a grant sold is a debt.</summary>
    private async Task<List<NetAssetRow>> NetAssetRowsAsync()
    {
        var today = clock.Today;
        var locations = (await db.CashLocations.AsNoTracking().Where(l => l.ClosedOn == null).OrderBy(l => l.Name).ToListAsync())
            .Where(l => l.CountsAsLiquidity).ToList();
        var standings = await treasury.StandingsAsync(locations);
        var rows = locations
            .Select(l => new NetAssetRow(
                NetPart.Cash, l.Name, null, l.Currency, standings[l.Id].Balance + standings[l.Id].Incoming, $"/treasury/locations/{l.Id}"))
            .ToList();
        rows.AddRange((await db.Obligations.AsNoTracking().Where(o => o.CancelledAt == null && o.Amount > o.Settled)
                .OrderBy(o => o.PartyName).Select(o => new { o.Id, o.Direction, o.PartyName, o.Reason, o.Currency, Left = o.Amount - o.Settled }).ToListAsync())
            .Select(o => o.Direction == Everest.Domain.Treasury.ObligationDirection.OwedToUs
                ? new NetAssetRow(NetPart.OwedToUs, o.PartyName, o.Reason, o.Currency, o.Left, $"/treasury/obligations/{o.Id}")
                : new NetAssetRow(NetPart.OwedByUs, o.PartyName, o.Reason, o.Currency, -o.Left, $"/treasury/obligations/{o.Id}")));
        rows.AddRange((await ReceivableRowsAsync(Scope.All)).Where(r => r.Confirmed)
            .Select(r => new NetAssetRow(NetPart.Commissions, r.Student, r.Code, r.Currency, r.Amount, $"/commissions/{r.Id}")));
        rows.AddRange((await (
                from g in db.Grants.AsNoTracking()
                join u in db.Universities on g.UniversityId equals u.Id
                where g.Status == Everest.Domain.Grants.GrantStatus.InStock && g.Valuation != null && (g.ValidUntil == null || g.ValidUntil >= today)
                orderby g.Number
                select new { g.Id, g.Number, u.Name, g.Currency, Capital = g.Valuation!.Value }).ToListAsync())
            .Select(g => new NetAssetRow(NetPart.Grants, $"G-{g.Number}", g.Name, g.Currency, g.Capital, $"/grants/{g.Id}")));
        rows.AddRange((await db.CompanyAssets.AsNoTracking().Where(a => a.RemovedOn == null).OrderBy(a => a.Name).ToListAsync())
            .Select(a => new NetAssetRow(NetPart.Assets, a.Name, a.Place, a.Currency, a.Value, "/treasury/assets")));
        return rows.Where(r => r.Amount != 0).OrderBy(r => r.Part).ToList();
    }

    public async Task<List<NetAssetsLine>> NetAssetsAsync() =>
        (await NetAssetRowsAsync()).GroupBy(r => r.Currency).OrderBy(g => g.Key)
        .Select(g =>
        {
            decimal Of(NetPart part) => g.Where(r => r.Part == part).Sum(r => r.Amount);
            return new NetAssetsLine(g.Key, Of(NetPart.Cash), Of(NetPart.OwedToUs), Of(NetPart.Commissions), Of(NetPart.Grants), Of(NetPart.Assets),
                -Of(NetPart.OwedByUs), g.Sum(r => r.Amount));
        })
        .ToList();

    // ── How late what is open is ─────────────────────────────────────────────

    private record AgingRow(AgingGroup Group, string Title, string? About, Currency Currency, decimal Amount, DateOnly? DueOn, string Link);

    /// <summary>
    /// Every debt still open either way and every commission a partner still owes, with the day it falls due (R08-03).
    /// The whole company's, like the net assets: a debt has no market.
    /// </summary>
    private async Task<List<AgingRow>> AgingRowsAsync(Scope scope)
    {
        var rows = (await db.Obligations.AsNoTracking().Where(o => o.CancelledAt == null && o.Amount > o.Settled)
                .Select(o => new { o.Id, o.Direction, o.PartyName, o.Reason, o.Currency, Left = o.Amount - o.Settled, o.DueOn }).ToListAsync())
            .Select(o => new AgingRow(
                o.Direction == Everest.Domain.Treasury.ObligationDirection.OwedToUs ? AgingGroup.OwedToUs : AgingGroup.OwedByUs,
                o.PartyName, o.Reason, o.Currency, o.Left, o.DueOn, $"/treasury/obligations/{o.Id}"))
            .ToList();
        rows.AddRange((await ReceivableRowsAsync(Scope.All))
            .Select(r => new AgingRow(AgingGroup.Commissions, r.Student, r.Code, r.Currency, r.Amount, r.ExpectedOn, $"/commissions/{r.Id}")));
        return rows.Where(r => scope.Has(r.Currency))
            .OrderBy(r => r.Group).ThenBy(r => r.DueOn == null).ThenBy(r => r.DueOn).ThenBy(r => r.Title).ToList();
    }

    private async Task<List<AgingLine>> AgingAsync(Scope scope)
    {
        var today = clock.Today.DayNumber;
        return (await AgingRowsAsync(scope))
            .GroupBy(r => (r.Group, r.Currency))
            .OrderBy(g => g.Key.Group).ThenBy(g => g.Key.Currency)
            .Select(g =>
            {
                // Days past the day it fell due; nothing when no day was set.
                decimal Of(Func<int?, bool> late) => g.Where(r => late(r.DueOn is { } due ? today - due.DayNumber : null)).Sum(r => r.Amount);
                return new AgingLine(
                    g.Key.Group, g.Key.Currency, Of(d => d <= 0), Of(d => d is >= 1 and <= 30), Of(d => d is >= 31 and <= 60),
                    Of(d => d is >= 61 and <= 90), Of(d => d > 90), Of(d => d is null), g.Sum(r => r.Amount));
            })
            .ToList();
    }

    // ── Waiting for a decision ───────────────────────────────────────────────

    private async Task<LiquidityView> LiquidityAsync(Scope s)
    {
        var lines = await treasury.LiquidityAsync();
        return lines.Count == 0
            ? new LiquidityView(false, "noLocations", lines)
            : new LiquidityView(true, null, lines.Where(l => s.Has(l.Currency)).ToList());
    }

    /// <summary>The safes, custodies and banks behind the liquidity, with what is in each now.</summary>
    private async Task<List<(Everest.Domain.Treasury.CashLocation Location, decimal Balance)>> LiquidRowsAsync(Scope s)
    {
        var locations = (await db.CashLocations.AsNoTracking().Where(l => l.ClosedOn == null).OrderBy(l => l.Name).ToListAsync())
            .Where(l => l.CountsAsLiquidity && s.Has(l.Currency)).ToList();
        var standings = await treasury.StandingsAsync(locations);
        return locations.Select(l => (l, standings[l.Id].Balance)).Where(l => l.Balance != 0).ToList();
    }

    private async Task<List<ApprovalItem>> ApprovalsAsync() =>
    [
        new("CommissionsToReview", await db.PartnerCommissions.CountAsync(Commissions.CommissionEndpoints.WaitsForReview), "/commissions?status=Met"),
        new("ClaimsOpen", await db.PartnerCommissions.CountAsync(c => c.Status == PartnerCommissionStatus.UnderReview), "/commissions?status=UnderReview"),
        new("SharesToApprove", await db.Commissions.Live().CountAsync(c => c.Status == CommissionStatus.Entered), "/management/shares"),
        new("PayoutsRequested", await db.Commissions.Live().CountAsync(c => c.Status == CommissionStatus.PayoutRequested), "/management/payouts"),
        new("OffersPending", await db.Offers.CountAsync(o => o.Status == OfferStatus.PendingApproval), "/sales?view=offers"),
        new("LeaveRequests", await db.LeaveRequests.CountAsync(l => l.Status == LeaveStatus.Pending), "/"),
        new("ReceiptsToReview", await db.PaymentReceipts.CountAsync(p => p.Status == ReceiptStatus.Pending), "/agents"),
        new("TransfersPending", await db.AgentTransfers.CountAsync(t => t.Status == AgentTransferStatus.Pending), "/agents"),
        new("PersonalFunding", await db.CashMovements.CountAsync(m => m.Status == Everest.Domain.Treasury.CashMovementStatus.AwaitingApproval), "/treasury"),
        new("CashDifferences", await db.CashCounts.CountAsync(c => c.Status == Everest.Domain.Treasury.CashCountStatus.Open), "/treasury"),
        new("PayrollApprovals",
            await db.PayContracts.CountAsync(c => c.Approval == Everest.Domain.Payroll.PayApproval.Pending)
            + await db.PayItems.CountAsync(i => i.Approval == Everest.Domain.Payroll.PayApproval.Pending)
            + await db.PayAdjustments.CountAsync(a => a.Approval == Everest.Domain.Payroll.PayApproval.Pending),
            "/payroll/approvals"),
    ];
}
