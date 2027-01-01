using System.Net;
using System.Net.Http.Json;
using Everest.Api.Applications;
using Everest.Api.Commissions;
using Everest.Api.Notifications;
using Everest.Api.Reports;
using Everest.Api.Students;
using Everest.Domain.Common;
using Everest.Domain.Notifications;
using Everest.Domain.Treasury;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Everest.Api.Tests.PartnersTests;

namespace Everest.Api.Tests;

/// <summary>The management dashboard, the daily report and instant alerts (owner spec R12-01..03).</summary>
[Collection(ApiCollection.Name)]
public class ReportsTests(ApiFactory factory)
{
    private static readonly DateOnly Today = new(2026, 11, 16);

    private static async Task<SeasonRow> SeasonAsync(HttpClient ceo, string name, string from, string to, int target) =>
        await ReadAsync<SeasonRow>(await ceo.PostAsJsonAsync("/api/reports/seasons",
            new { name, startsOn = from, endsOn = to, target }), HttpStatusCode.Created);

    private static async Task<ManagementSummary> SummaryAsync(HttpClient client, string query) =>
        await ReadAsync<ManagementSummary>(await client.GetAsync($"/api/reports/management?{query}"));

    private static async Task<DetailsPage> DetailsAsync(HttpClient client, string metric, string query) =>
        await ReadAsync<DetailsPage>(await client.GetAsync($"/api/reports/management/{metric}?{query}"));

    private static decimal Of(List<Everest.Api.Common.MoneyDto> sums, string currency = "USD") =>
        sums.Where(s => s.Currency.ToString() == currency).Sum(s => s.Amount);

    /// <summary>An application routed through a 15% agreement: its commission is entered, and nobody confirmed it yet.</summary>
    private async Task<(string Url, Guid Id)> RoutedAsync(HttpClient ceo, HttpClient finance)
    {
        var admissions = await factory.NewUserAsync("Staff", position: "AdmissionsOfficer");
        var universityId = await ProgramsTests.UniversityAsync(ceo);
        var partner = await InForceAsync(ceo, new { kind = "University", universityId }, Terms(15));
        var application = await ApplicationAsync(admissions, universityId, catalog: ceo);
        await ReadAsync<ApplicationDetail>(await ceo.PutAsJsonAsync(
            $"/api/applications/{application.Application.Id}/route", new { agreementId = partner.Versions[0].Id }));
        var row = (await finance.GetFromJsonAsync<CommissionsPage>($"/api/commissions?all=true&search={application.Application.Code}", Json))!.Items.Single();
        return ($"/api/commissions/{row.Id}", row.Id);
    }

    /// <summary>An application routed through a 15% agreement, its commission confirmed and invoiced: ready to collect.</summary>
    private async Task<string> CollectableAsync(HttpClient ceo, HttpClient finance)
    {
        var (url, id) = await RoutedAsync(ceo, finance);
        await TestMoney.ProveAsync(finance, $"{url}", "PaymentProof", "EnrollmentConfirmed");
        await ReadAsync<CommissionDetail>(await ceo.PostAsJsonAsync($"{url}/confirm", new { }));
        await ReadAsync<CommissionDetail>(await finance.PostAsJsonAsync($"{url}/invoice", new { number = $"INV-{id:N}"[..20] }));
        return url;
    }

    [Fact]
    public async Task People_and_registrations_are_counted_apart_and_a_past_season_shows_its_shortfall()
    {
        var ceo = await factory.AdminAsync();
        var older = await SeasonAsync(ceo, "2014-2015", "2014-09-01", "2015-08-31", 10);
        var season = await SeasonAsync(ceo, "2015-2016", "2015-09-01", "2016-08-31", 10);

        // Seasons never overlap, and each name is used once.
        Assert.Equal(HttpStatusCode.BadRequest, (await ceo.PostAsJsonAsync("/api/reports/seasons",
            new { name = "x", startsOn = "2016-08-01", endsOn = "2016-12-31", target = 5 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ceo.PostAsJsonAsync("/api/reports/seasons",
            new { name = "2015-2016", startsOn = "2013-01-01", endsOn = "2013-06-30", target = 5 })).StatusCode);

        // One student registered at two universities: two registrations, one person.
        var student = await ReadAsync<StudentProfile>(await ceo.PostAsJsonAsync("/api/students", new { firstName = "طالب", lastName = "الموسم القديم", passportNumber = TestPapers.NewPassport(), passportCountry = "SY" }), HttpStatusCode.Created);
        foreach (var on in new[] { "2016-01-10", "2016-02-01" })
        {
            var universityId = await ProgramsTests.UniversityAsync(ceo);
            await ReadAsync<EnrollmentView>(await ceo.PostAsJsonAsync($"/api/students/{student.Id}/enrollments",
                new { universityId, enrolledOn = on, program = "Medicine", installments = Array.Empty<object>() }), HttpStatusCode.Created);
        }

        var q = $"period=season&season={season.Id}";
        var summary = await SummaryAsync(ceo, q);
        Assert.Equal((new DateOnly(2015, 9, 1), new DateOnly(2016, 8, 31)), (summary.From, summary.To));
        Assert.Equal((2, 1), (summary.Counts.Registrations, summary.Counts.RegisteredPeople));
        Assert.Equal(2, (await DetailsAsync(ceo, "registrations", q)).Count);
        Assert.Equal(1, (await DetailsAsync(ceo, "people", q)).Count);

        // The season is over: no daily rate, the shortfall on each measure.
        var target = summary.Target!;
        Assert.True(target.Ended);
        Assert.Equal((null, 9), (target.People.RequiredDaily, target.People.Shortfall));
        Assert.Equal((null, 8), (target.Registrations.RequiredDaily, target.Registrations.Shortfall));

        // Nothing was recorded during the season before: not available, rather than a misleading zero.
        var bySeason = summary.Comparisons.Single(c => c.Span == "Season");
        Assert.Equal(("noData", new DateOnly(2014, 9, 1)), (bySeason.Unavailable, bySeason.PreviousFrom));
        Assert.All(bySeason.Metrics, m => Assert.Null(m.Previous));
        Assert.Equal("noPreviousSeason", (await SummaryAsync(ceo, $"period=season&season={older.Id}")).Comparisons.Single(c => c.Span == "Season").Unavailable);

        // Liquidity comes from the treasury only: with no location yet it says so instead of guessing.
        Assert.Equal(summary.Liquidity.Lines.Count == 0, !summary.Liquidity.Available);

        Assert.Equal(HttpStatusCode.BadRequest, (await ceo.GetAsync("/api/reports/management?period=custom&from=2026-02-01&to=2026-01-01")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ceo.GetAsync("/api/reports/management/salaries?period=day")).StatusCode);
    }

    [Fact]
    public void A_change_has_no_rate_when_the_earlier_figure_is_zero()
    {
        Assert.Equal(20m, ManagementFigures.Change("x", 120, 100).Percent);
        var fromZero = ManagementFigures.Change("x", 5, 0);
        Assert.Equal((5, (decimal?)null), (fromZero.Difference!.Value, fromZero.Percent));
    }

    [Fact]
    public async Task Each_figure_opens_rows_that_add_up_to_it_and_the_target_pace_follows_the_season()
    {
        var ceo = await factory.AdminAsync();
        var finance = await factory.NewUserAsync("Staff", position: "FinanceOfficer");
        var season = await SeasonAsync(ceo, "2026-2027", "2026-09-01", "2027-08-31", 4000);
        var q = $"period=season&season={season.Id}";
        var before = await SummaryAsync(ceo, q);

        var url = await CollectableAsync(ceo, finance);
        await ReadAsync<CommissionDetail>(await TestMoney.CollectAsync(finance, url, "Cash", 800, await TestMoney.SafeAsync(factory, 0)));
        await ReadAsync<CommissionDetail>(await TestMoney.CollectAsync(finance, url, "Scholarships", 300));

        var after = await SummaryAsync(ceo, q);
        decimal Cash(ManagementSummary s) => s.Collections.Where(c => c.Currency.ToString() == "USD").Sum(c => c.Cash);
        decimal Total(ManagementSummary s) => s.Collections.Where(c => c.Currency.ToString() == "USD").Sum(c => c.Total);
        Assert.Equal(800m, Cash(after) - Cash(before));
        Assert.Equal(1100m, Total(after) - Total(before));
        Assert.Equal(before.Counts.Applications + 1, after.Counts.Applications);

        // Every card's list adds up to the card under the same filters.
        Assert.Equal(Total(after), Of((await DetailsAsync(ceo, "collections", q)).Sums));
        Assert.Equal(after.Counts.Applications, (await DetailsAsync(ceo, "applications", q)).Count);
        Assert.Equal(after.Counts.Applicants, (await DetailsAsync(ceo, "applicants", q)).Count);
        var receivables = await DetailsAsync(ceo, "receivables", q);
        Assert.Equal(Of(after.Receivables.Confirmed), Of(receivables.Sums));
        Assert.Equal(after.Profit.Where(p => p.Currency.ToString() == "USD").Sum(p => p.Profit), Of((await DetailsAsync(ceo, "profit", q)).Sums));
        Assert.Equal(after.Commitments.Where(c => c.Amount.Currency.ToString() == "USD").Sum(c => c.Amount.Amount),
            Of((await DetailsAsync(ceo, "commitments", q)).Sums));

        // The target's pace: what's left, divided over the days left, rounded up, for each measure.
        var t = after.Target!;
        var daysLeft = new DateOnly(2027, 8, 31).DayNumber - Today.DayNumber;
        Assert.Equal((4000, daysLeft, false), (t.Target, t.DaysLeft, t.Ended));
        Assert.Equal((4000 - t.People.Achieved + daysLeft - 1) / daysLeft, t.People.RequiredDaily);
        Assert.Equal((4000 - t.Registrations.Achieved + daysLeft - 1) / daysLeft, t.Registrations.RequiredDaily);
        Assert.Equal(["Day", "Month", "Year", "Season"], after.Comparisons.Select(c => c.Span));
        Assert.Equal(new DateOnly(2026, 11, 15), after.Comparisons[0].PreviousFrom);
        Assert.Equal((new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 16)), (after.Comparisons[1].PreviousFrom, after.Comparisons[1].PreviousTo));
    }

    [Fact]
    public async Task The_receivables_list_marks_confirmed_and_expected_and_totals_them_apart()
    {
        var ceo = await factory.AdminAsync();
        var finance = await factory.NewUserAsync("Staff", position: "FinanceOfficer");
        var confirmed = (await CollectableAsync(ceo, finance))["/api".Length..];
        var expected = (await RoutedAsync(ceo, finance)).Url["/api".Length..];

        const string q = "period=month&currency=USD";
        var card = (await SummaryAsync(ceo, q)).Receivables;
        var response = await ceo.GetAsync($"/api/reports/management/receivables?{q}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var page = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        static decimal Usd(System.Text.Json.JsonElement sums) => sums.EnumerateArray().Sum(s => s.GetProperty("amount").GetDecimal());
        var rows = page.RootElement.GetProperty("rows").EnumerateArray().Select(r => (
            Link: r.GetProperty("link").GetString()!,
            Part: r.TryGetProperty("part", out var part) ? part.GetString() : null,
            Amount: r.GetProperty("amount").GetProperty("amount").GetDecimal())).ToList();

        // The list's total is the card's figure: what is confirmed. What is only expected doesn't go into it.
        Assert.True(Of(card.Expected) > 0);
        Assert.Equal(Of(card.Confirmed), Usd(page.RootElement.GetProperty("sums")));

        // Each row says which of the two it is, the confirmed ones first.
        Assert.Equal("Confirmed", rows.Single(r => r.Link == confirmed).Part);
        Assert.Equal("Expected", rows.Single(r => r.Link == expected).Part);
        Assert.All(rows, r => Assert.Contains(r.Part, new[] { "Confirmed", "Expected" }));
        Assert.Equal(rows.OrderBy(r => r.Part == "Confirmed" ? 0 : 1).Select(r => r.Link), rows.Select(r => r.Link));

        // And the two are totalled apart, each as the card has it.
        Assert.True(page.RootElement.TryGetProperty("parts", out var listed));
        var parts = listed.EnumerateArray().Select(p => (Part: p.GetProperty("part").GetString(), Count: p.GetProperty("count").GetInt32(), Sum: Usd(p.GetProperty("sums")))).ToList();
        Assert.Equal(["Confirmed", "Expected"], parts.Select(p => p.Part));
        Assert.Equal([Of(card.Confirmed), Of(card.Expected)], parts.Select(p => p.Sum));
        Assert.Equal(parts.Select(p => (p.Count, p.Sum)), parts.Select(p => (rows.Count(r => r.Part == p.Part), rows.Where(r => r.Part == p.Part).Sum(r => r.Amount))));
        Assert.Equal(page.RootElement.GetProperty("count").GetInt32(), parts.Sum(p => p.Count));

        // A figure with one part has nothing to split.
        using var whole = System.Text.Json.JsonDocument.Parse(await (await ceo.GetAsync($"/api/reports/management/collections?{q}")).Content.ReadAsStringAsync());
        Assert.False(whole.RootElement.TryGetProperty("parts", out var none) && none.ValueKind != System.Text.Json.JsonValueKind.Null);
    }

    [Fact]
    public async Task A_season_that_has_not_started_opens_on_this_month()
    {
        var ceo = await factory.AdminAsync();
        var ahead = await SeasonAsync(ceo, "2028-2029", "2028-09-01", "2029-08-31", 100);

        // No period asked for: the season's own runs from its first day to today, and that day hasn't come. The
        // dashboard opens all the same, on this month, and says which season it is waiting for.
        var opened = await ceo.GetAsync($"/api/reports/management?season={ahead.Id}");
        Assert.Equal(HttpStatusCode.OK, opened.StatusCode);
        var summary = await ReadAsync<ManagementSummary>(opened);
        Assert.Equal(("month", new DateOnly(2026, 11, 1), Today), (summary.Period, summary.From, summary.To));
        Assert.Equal((ahead.Id, new DateOnly(2028, 9, 1), 0), (summary.Season!.Id, summary.Season.StartsOn, summary.Season.Day));
        Assert.Equal((0, 0, false), (summary.Target!.People.Achieved, summary.Target.Registrations.Achieved, summary.Target.Ended));
        Assert.Equal("notStarted", summary.Comparisons.Single(c => c.Span == "Season").Unavailable);

        // The rows behind a figure open the same way and add up to it.
        var rows = await ceo.GetAsync($"/api/reports/management/registrations?season={ahead.Id}");
        Assert.Equal(HttpStatusCode.OK, rows.StatusCode);
        var page = await ReadAsync<DetailsPage>(rows);
        Assert.Equal((new DateOnly(2026, 11, 1), Today, summary.Counts.Registrations), (page.From, page.To, page.Count));

        // Asked for by name, a period keeps its rules: the season's own is still no period before its first day.
        var asked = await ceo.GetAsync($"/api/reports/management?period=season&season={ahead.Id}");
        Assert.Equal(HttpStatusCode.BadRequest, asked.StatusCode);
        Assert.Contains("\"to\"", await asked.Content.ReadAsStringAsync());
        Assert.Equal("year", (await SummaryAsync(ceo, $"period=year&season={ahead.Id}")).Period);
    }

    [Fact]
    public async Task A_market_or_a_currency_narrows_every_figure_and_its_rows_alike()
    {
        var ceo = await factory.AdminAsync();
        var finance = await factory.NewUserAsync("Staff", position: "FinanceOfficer");
        var arab = Everest.Domain.Agents.Market.ArabId;
        const string q = "period=month";

        // A student with an agent of the Arab market, registered, and a direct one: no market.
        var agent = await ReadAsync<System.Text.Json.JsonElement>(await ceo.PostAsJsonAsync("/api/agents",
            new { marketId = arab, fullName = "وكيل الفلتر", country = "Turkey", city = "Istanbul", phone = "+90 1" }), HttpStatusCode.Created);
        async Task<ManagementSummary> Of_(string more) => await SummaryAsync(ceo, q + more);
        var (allBefore, arabBefore, noneBefore) = (await Of_(""), await Of_($"&market={arab}"), await Of_("&market=none"));
        foreach (var agentId in new[] { agent.GetProperty("id").GetGuid(), (Guid?)null })
        {
            var student = await ReadAsync<StudentProfile>(await ceo.PostAsJsonAsync("/api/students",
                new { firstName = "طالب", lastName = "الفلتر", passportNumber = TestPapers.NewPassport(), passportCountry = "SY", agentId }), HttpStatusCode.Created);
            await ReadAsync<EnrollmentView>(await ceo.PostAsJsonAsync($"/api/students/{student.Id}/enrollments", new
            {
                universityId = await ProgramsTests.UniversityAsync(ceo), enrolledOn = "2026-11-10", program = "Law", installments = Array.Empty<object>(),
            }), HttpStatusCode.Created);
        }

        var url = await CollectableAsync(ceo, finance);
        await ReadAsync<CommissionDetail>(await TestMoney.CollectAsync(finance, url, "Cash", 500, await TestMoney.SafeAsync(factory, 0)));
        var (all, inArab, none) = (await Of_(""), await Of_($"&market={arab}"), await Of_("&market=none"));
        Assert.Equal((2, 1, 1), (all.Counts.Registrations - allBefore.Counts.Registrations, inArab.Counts.Registrations - arabBefore.Counts.Registrations,
            none.Counts.Registrations - noneBefore.Counts.Registrations));
        decimal Total(ManagementSummary s, string currency = "USD") => s.Collections.Where(c => c.Currency.ToString() == currency).Sum(c => c.Total);
        Assert.Equal((500m, 0m, 500m), (Total(all) - Total(allBefore), Total(inArab) - Total(arabBefore), Total(none) - Total(noneBefore)));

        // Each list adds up to its card under the same filters.
        foreach (var filter in new[] { "", $"&market={arab}", "&market=none", "&currency=USD", "&market=none&currency=EUR" })
        {
            var s = await Of_(filter);
            Assert.Equal(s.Counts.Registrations, (await DetailsAsync(ceo, "registrations", q + filter)).Count);
            Assert.Equal(s.Counts.Applicants, (await DetailsAsync(ceo, "applicants", q + filter)).Count);
            Assert.Equal(s.Collections.Select(c => c.Total), (await DetailsAsync(ceo, "collections", q + filter)).Sums.Select(m => m.Amount));
            Assert.Equal(s.Profit.Select(p => p.Profit), (await DetailsAsync(ceo, "profit", q + filter)).Sums.Select(m => m.Amount));
            Assert.Equal(s.Commitments.Sum(c => c.Amount.Amount), (await DetailsAsync(ceo, "commitments", q + filter)).Sums.Sum(m => m.Amount));
            Assert.Equal(s.NetAssets.Select(n => n.Total), (await DetailsAsync(ceo, "netAssets", q + filter)).Sums.Select(m => m.Amount));
            Assert.Equal(s.Liquidity.Lines.Where(l => l.Available != 0).Select(l => l.Available), (await DetailsAsync(ceo, "liquidity", q + filter)).Sums.Select(m => m.Amount));
        }

        // The company's money and target aren't one market's: the money stays whole, the target goes.
        Assert.Equal(all.NetAssets, inArab.NetAssets);
        Assert.Null(inArab.Target);
        var usd = await Of_("&currency=USD");
        Assert.All(usd.Collections, c => Assert.Equal("USD", c.Currency.ToString()));
        Assert.All(usd.Liquidity.Lines, l => Assert.Equal("USD", l.Currency.ToString()));
        Assert.Equal(all.Counts, usd.Counts);

        // The figure before opens the same way as the one now.
        var month = all.Comparisons.Single(c => c.Span == "Month");
        Assert.Equal(month.Metrics.Single(m => m.Metric == "registrations").Current,
            (await DetailsAsync(ceo, "registrations", $"period=custom&from={month.From:yyyy-MM-dd}&to={month.To:yyyy-MM-dd}")).Count);

        Assert.Equal(HttpStatusCode.BadRequest, (await ceo.GetAsync($"/api/reports/management?{q}&market={Guid.NewGuid()}")).StatusCode);
        var hospitality = await factory.NewUserAsync("Staff", position: "Hospitality");
        Assert.Equal(HttpStatusCode.Forbidden, (await hospitality.GetAsync($"/api/reports/management/liquidity?{q}")).StatusCode);
    }

    [Fact]
    public async Task What_is_still_open_is_shown_by_how_late_it_is()
    {
        var ceo = await factory.AdminAsync();
        var me = await ObligationTests.IdOfAsync(ceo);
        var before = await SummaryAsync(ceo, "period=month");
        var listed = (await DetailsAsync(ceo, "aging", "period=month")).Count;

        // Today is 16 Nov 2026. One debt per column, and part of one already paid back.
        Obligation Debt(ObligationDirection way, decimal amount, string opened, string? due) => new(
            ObligationKind.Debt, way, PartyKind.Other, null, "جهة الآجال", amount, Currency.USD, DateOnly.Parse(opened), due is null ? null : DateOnly.Parse(due),
            "اختبار الآجال", me);
        await factory.WithDbAsync(async db =>
        {
            var partly = Debt(ObligationDirection.OwedToUs, 500, "2026-10-01", "2026-11-01");
            db.AddRange(
                Debt(ObligationDirection.OwedToUs, 10, "2026-11-01", "2026-12-01"),
                Debt(ObligationDirection.OwedToUs, 20, "2026-11-01", "2026-11-16"),
                partly,
                Debt(ObligationDirection.OwedToUs, 30, "2026-09-01", "2026-10-17"),
                Debt(ObligationDirection.OwedToUs, 40, "2026-09-01", "2026-10-16"),
                Debt(ObligationDirection.OwedToUs, 50, "2026-08-01", "2026-08-18"),
                Debt(ObligationDirection.OwedToUs, 60, "2026-08-01", "2026-08-17"),
                Debt(ObligationDirection.OwedToUs, 70, "2026-11-01", null),
                Debt(ObligationDirection.OwedByUs, 900, "2026-07-01", "2026-07-10"));
            await db.SaveChangesAsync();
            return await db.Obligations.Where(o => o.Id == partly.Id).ExecuteUpdateAsync(s => s.SetProperty(o => o.Settled, 100m));
        });

        var after = await SummaryAsync(ceo, "period=month");
        AgingLine Of(ManagementSummary s, AgingGroup group) =>
            s.Aging!.SingleOrDefault(a => a.Group == group && a.Currency == Currency.USD) ?? new AgingLine(group, Currency.USD, 0, 0, 0, 0, 0, 0, 0);
        var (was, now) = (Of(before, AgingGroup.OwedToUs), Of(after, AgingGroup.OwedToUs));
        // Due today isn't late yet; 30 days late is the first column's last day, and so on.
        Assert.Equal(
            (30m, 430m, 40m, 50m, 60m, 70m, 680m),
            (now.NotDue - was.NotDue, now.Late30 - was.Late30, now.Late60 - was.Late60, now.Late90 - was.Late90, now.Older - was.Older,
                now.NoDate - was.NoDate, now.Total - was.Total));
        Assert.Equal(now.Total, now.NotDue + now.Late30 + now.Late60 + now.Late90 + now.Older + now.NoDate);
        var (owedWas, owedNow) = (Of(before, AgingGroup.OwedByUs), Of(after, AgingGroup.OwedByUs));
        Assert.Equal((900m, 900m), (owedNow.Older - owedWas.Older, owedNow.Total - owedWas.Total));
        // Another currency's table doesn't hold them.
        Assert.DoesNotContain((await SummaryAsync(ceo, "period=month&currency=EUR")).Aging!, a => a.Currency == Currency.USD);

        // The rows behind it, each with its day; what the company owes is a minus, as in the net assets.
        var details = await DetailsAsync(ceo, "aging", "period=month");
        Assert.Equal(listed + 9, details.Count);
        var mine = details.Rows.Where(r => r.Title == "جهة الآجال").ToList();
        Assert.Contains(mine, r => r is { Part: "OwedToUs", Amount.Amount: 400, Date: { Year: 2026, Month: 11, Day: 1 } });
        Assert.Contains(mine, r => r is { Part: "OwedByUs", Amount.Amount: -900 });

        var hospitality = await factory.NewUserAsync("Staff", position: "Hospitality");
        Assert.Equal(HttpStatusCode.Forbidden, (await hospitality.GetAsync("/api/reports/management?period=month")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await hospitality.GetAsync("/api/reports/management/aging?period=month")).StatusCode);
    }

    [Fact]
    public async Task The_daily_report_is_made_once_delivered_once_and_holds_no_personal_details()
    {
        var ceo = await factory.AdminAsync();
        var deputy = await factory.NewUserAsync("Admin", position: "Deputy");
        var staff = await factory.NewUserAsync("Staff", position: "SalesConsultant");
        Assert.Equal(HttpStatusCode.Forbidden, (await staff.GetAsync("/api/reports/management")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await deputy.PostAsJsonAsync("/api/reports/daily", new { })).StatusCode);

        // The scheduler wakes up every minute past the hour: still one report for the day.
        var scheduler = factory.Services.GetRequiredService<DailyReportScheduler>();
        Assert.True(await scheduler.RunDueAsync());
        Assert.False(await scheduler.RunDueAsync());
        var byHand = await ReadAsync<DailyReportRow>(await ceo.PostAsJsonAsync("/api/reports/daily", new { }));
        Assert.Equal(("Scheduled", 1), (byHand.Trigger, byHand.DeliveryAttempts));
        Assert.NotNull(byHand.DeliveredAt);

        var list = (await deputy.GetFromJsonAsync<List<DailyReportRow>>("/api/reports/daily", Json))!;
        Assert.Single(list, r => r.Date == Today);

        // Delivered once: asking again sends nothing more.
        Assert.Equal("alreadyDelivered", await CodeAsync(await ceo.PostAsJsonAsync("/api/reports/daily/2026-11-16/deliver", new { })));
        var bell = (await deputy.GetFromJsonAsync<NotificationsResponse>("/api/notifications", Json))!;
        Assert.Single(bell.Items, n => n.Type == NotificationType.DailyReportReady && n.Data["date"] == "2026-11-16");

        var report = await deputy.GetAsync("/api/reports/daily/2026-11-16");
        var text = await report.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, report.StatusCode);
        Assert.Contains("\"counts\"", text);
        Assert.DoesNotContain("passport", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("salary", text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Large_amounts_and_sensitive_changes_alert_the_management_at_once()
    {
        var ceo = await factory.AdminAsync();
        var deputy = await factory.NewUserAsync("Admin", position: "Deputy");
        var finance = await factory.NewUserAsync("Staff", position: "FinanceOfficer");

        // Only the CEO sets what counts as large; every change is a new version.
        Assert.Equal(HttpStatusCode.Forbidden, (await deputy.PutAsJsonAsync("/api/reports/alert-policy", new { largeAmounts = new { USD = 1 } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ceo.PutAsJsonAsync("/api/reports/alert-policy", new { largeAmounts = new { USD = -5 } })).StatusCode);
        var policy = await ReadAsync<AlertPolicyView>(await ceo.PutAsJsonAsync("/api/reports/alert-policy", new { largeAmounts = new { USD = 1000 } }));
        Assert.Equal(1000m, policy.LargeAmounts[Everest.Domain.Common.Currency.USD]);

        var before = (await deputy.GetFromJsonAsync<List<AlertRow>>("/api/reports/alerts", Json))!;
        var url = await CollectableAsync(ceo, finance);
        var safe = await TestMoney.SafeAsync(factory, 0);
        await ReadAsync<CommissionDetail>(await TestMoney.CollectAsync(finance, url, "Cash", 200, safe));
        await ReadAsync<CommissionDetail>(await TestMoney.CollectAsync(finance, url, "Cash", 1200, safe));

        var raised = (await deputy.GetFromJsonAsync<List<AlertRow>>("/api/reports/alerts", Json))!
            .Where(a => before.All(b => b.Id != a.Id)).ToList();
        var large = Assert.Single(raised, a => a.Kind == "LargeCollection");
        Assert.Equal(("1200", "USD", policy.Version), (large.Data["amount"], large.Data["currency"], large.PolicyVersion));
        // An agreement coming into force always alerts, whatever the amount.
        Assert.Contains(raised, a => a.Kind == "AgreementActivated" && a.PolicyVersion == null);

        // The management hears of it at once; whoever made the change isn't told about their own step.
        var bell = (await deputy.GetFromJsonAsync<NotificationsResponse>("/api/notifications", Json))!;
        Assert.Contains(bell.Items, n => n.Type == NotificationType.Alert && n.Data["kind"] == "LargeCollection" && n.Data["amount"] == "1200");
        var own = (await ceo.GetFromJsonAsync<NotificationsResponse>("/api/notifications", Json))!;
        Assert.DoesNotContain(own.Items, n => n.Type == NotificationType.Alert && n.Data["kind"] == "AgreementActivated"
                                              && raised.Any(a => a.Kind == "AgreementActivated" && a.Link == n.Link));

        // Back to no size thresholds, so other tests' payments don't raise alerts.
        var cleared = await ReadAsync<AlertPolicyView>(await ceo.PutAsJsonAsync("/api/reports/alert-policy", new { largeAmounts = new { } }));
        Assert.Equal(policy.Version + 1, cleared.Version);
    }
}
