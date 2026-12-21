using Microsoft.EntityFrameworkCore;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Everest.Api.Notifications;
using Everest.Api.Reports;
using Everest.Api.Treasury;
using Everest.Domain.Common;
using Everest.Domain.Treasury;
using static Everest.Api.Tests.PartnersTests;

namespace Everest.Api.Tests;

/// <summary>The treasury and custodies (owner spec R07-01, R07-02, R07-05) and liquidity (R08-03).</summary>
[Collection(ApiCollection.Name)]
public class TreasuryTests(ApiFactory factory)
{
    private const string Today = "2026-11-16";

    private static async Task<Guid> IdOfAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<Everest.Api.Auth.CurrentUser>("/api/auth/me", Json))!.Id;

    internal static async Task<LocationRow> LocationAsync(
        HttpClient client, Guid holderId, decimal opening, string kind = "Safe", string currency = "USD", string? legacyRef = null) =>
        await ReadAsync<LocationRow>(await client.PostAsJsonAsync("/api/treasury/locations", new
        {
            name = $"{kind} {Guid.NewGuid():N}"[..30],
            kind,
            currency,
            holderId,
            openingBalance = opening,
            openedOn = Today,
            legacyRef,
        }), HttpStatusCode.Created);

    internal static MultipartFormDataContent Form(
        string kind, Guid? from = null, Guid? to = null, decimal amount = 0, string? on = null, string? exception = "Receipt to follow",
        bool file = false, decimal? toAmount = null, decimal? rate = null, Guid? centre = null)
    {
        var form = new MultipartFormDataContent
        {
            { new StringContent(kind), "kind" },
            { new StringContent(amount.ToString(CultureInfo.InvariantCulture)), "amount" },
            { new StringContent("محمد الحلبي"), "counterparty" },
        };
        void Add(string name, string? value)
        {
            if (value is not null)
            {
                form.Add(new StringContent(value), name);
            }
        }

        Add("fromId", from?.ToString());
        Add("toId", to?.ToString());
        Add("operationOn", on);
        Add("exceptionReason", exception);
        Add("toAmount", toAmount?.ToString(CultureInfo.InvariantCulture));
        Add("usdRate", rate?.ToString(CultureInfo.InvariantCulture));
        Add("costCentreId", centre?.ToString());
        Add("spendingClass", centre is null ? null : "Variable");
        if (file)
        {
            var pdf = new ByteArrayContent("%PDF-1.4 proof"u8.ToArray());
            pdf.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
            form.Add(pdf, "file", "proof.pdf");
        }

        return form;
    }

    internal static async Task<MovementRow> MoveAsync(HttpClient client, MultipartFormDataContent form) =>
        await ReadAsync<MovementRow>(await client.PostAsync("/api/treasury/movements", form), HttpStatusCode.Created);

    private static async Task<LocationRow> RowAsync(HttpClient client, Guid id) =>
        (await ReadAsync<LocationView>(await client.GetAsync($"/api/treasury/locations/{id}"))).Location;

    private Task<HttpClient> FinanceAsync() => factory.NewUserAsync("Staff", position: "FinanceOfficer");

    private Task<HttpClient> DeputyAsync() => factory.NewUserAsync("Admin", position: "Deputy");

    [Fact]
    public async Task Money_on_its_way_leaves_the_safe_and_reaches_the_custody_only_when_confirmed()
    {
        var ceo = await factory.AdminAsync();
        var finance = await FinanceAsync();
        var custodian = await factory.NewUserAsync("Staff", position: "SalesConsultant");
        var custodianId = await IdOfAsync(custodian);
        var safe = await LocationAsync(ceo, await IdOfAsync(finance), 10000);
        var custody = await LocationAsync(ceo, custodianId, 0, "Custody");

        // Before: the custodian sees nothing of the treasury but their own custody.
        Assert.Equal(HttpStatusCode.Forbidden, (await custodian.GetAsync("/api/treasury")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await custodian.GetAsync($"/api/treasury/locations/{safe.Id}")).StatusCode);
        Assert.True((await custodian.GetFromJsonAsync<Everest.Api.Auth.CurrentUser>("/api/auth/me", Json))!.HoldsCash);

        // R07-02: from 10000, 3000 to a custody. Before it's confirmed: 7000 and 3000 on the way.
        var sent = await MoveAsync(finance, Form("Transfer", safe.Id, custody.Id, 3000));
        Assert.Equal(CashMovementStatus.InTransit, sent.Status);
        Assert.Equal((7000m, 3000m), ((await RowAsync(finance, safe.Id)).Balance, (await RowAsync(finance, safe.Id)).Sending));
        var waiting = await RowAsync(custodian, custody.Id);
        Assert.Equal((0m, 3000m), (waiting.Balance, waiting.Incoming));
        var mine = (await custodian.GetFromJsonAsync<MineView>("/api/treasury/mine", Json))!;
        Assert.Equal(sent.Id, mine.Incoming.Single().Id);
        var told = (await custodian.GetFromJsonAsync<NotificationsResponse>("/api/notifications", Json))!.Items;
        Assert.Contains(told, n => n.Type == Everest.Domain.Notifications.NotificationType.CashTransferIncoming && n.Data["amount"] == "3000");

        // Only the receiver (or a supervisor) confirms.
        Assert.Equal(HttpStatusCode.Forbidden, (await finance.PostAsync($"/api/treasury/movements/{sent.Id}/confirm", null)).StatusCode);
        await ReadAsync<MovementRow>(await custodian.PostAsync($"/api/treasury/movements/{sent.Id}/confirm", null));
        Assert.Equal(HttpStatusCode.Conflict, (await custodian.PostAsync($"/api/treasury/movements/{sent.Id}/confirm", null)).StatusCode);

        // After: 7000 and 3000 in the custody. The total never changed.
        var after = await RowAsync(custodian, custody.Id);
        Assert.Equal((3000m, 0m), (after.Balance, after.Incoming));
        Assert.Equal(7000m, (await RowAsync(finance, safe.Id)).Balance);

        // A refused transfer goes back where it was.
        var second = await MoveAsync(finance, Form("Transfer", safe.Id, custody.Id, 500));
        Assert.Equal(HttpStatusCode.BadRequest, (await custodian.PostAsJsonAsync($"/api/treasury/movements/{second.Id}/decline", new { reason = "" })).StatusCode);
        await ReadAsync<MovementRow>(await custodian.PostAsJsonAsync($"/api/treasury/movements/{second.Id}/decline", new { reason = "Never arrived" }));
        Assert.Equal(7000m, (await RowAsync(finance, safe.Id)).Balance);

        // Transfers are between company locations: not money in or out of the company.
        var overview = (await finance.GetFromJsonAsync<TreasuryOverview>("/api/treasury", Json))!;
        Assert.DoesNotContain(overview.Waiting, m => m.Id == sent.Id || m.Id == second.Id);
    }

    [Fact]
    public async Task Nothing_is_paid_out_of_money_that_is_not_there_and_an_employee_s_own_money_needs_approval()
    {
        var ceo = await factory.AdminAsync();
        var finance = await FinanceAsync();
        var deputy = await DeputyAsync();
        var custodian = await factory.NewUserAsync("Staff", position: "SalesConsultant");
        var custody = await LocationAsync(ceo, await IdOfAsync(custodian), 100, "Custody");
        var centre = await TestMoney.GeneralCentreAsync(finance);

        var refused = await finance.PostAsync("/api/treasury/movements", Form("Payment", custody.Id, amount: 150, centre: centre));
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("insufficient", await CodeAsync(refused));
        // Only finance enters company movements; an employee only their own money into their own custody.
        Assert.Equal(HttpStatusCode.Forbidden, (await custodian.PostAsync("/api/treasury/movements", Form("Payment", custody.Id, amount: 10))).StatusCode);

        var funding = await MoveAsync(custodian, Form("PersonalFunding", to: custody.Id, amount: 50));
        Assert.Equal(CashMovementStatus.AwaitingApproval, funding.Status);
        Assert.Equal(100m, (await RowAsync(custodian, custody.Id)).Balance);
        Assert.Equal(HttpStatusCode.Forbidden, (await finance.PostAsync($"/api/treasury/movements/{funding.Id}/approve", null)).StatusCode);
        Assert.Contains((await ReadAsync<ManagementSummary>(await ceo.GetAsync("/api/reports/management"))).Approvals,
            a => a.Kind == "PersonalFunding" && a.Count >= 1);
        await ReadAsync<MovementRow>(await deputy.PostAsync($"/api/treasury/movements/{funding.Id}/approve", null));
        Assert.Equal(150m, (await RowAsync(custodian, custody.Id)).Balance);

        // Now it holds enough. With proof attached it leaves the follow-up list.
        var paid = await MoveAsync(finance, Form("Payment", custody.Id, amount: 150, centre: centre));
        Assert.True(paid.NeedsEvidence);
        var pdf = new ByteArrayContent("%PDF-1.4 proof"u8.ToArray());
        pdf.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        var proved = await ReadAsync<MovementRow>(await finance.PostAsync($"/api/treasury/movements/{paid.Id}/evidence",
            new MultipartFormDataContent { { pdf, "file", "proof.pdf" } }));
        Assert.False(proved.NeedsEvidence);
        // Once attached the proof stays: another file doesn't take its place (R10-02).
        var second = new ByteArrayContent("%PDF-1.4 other"u8.ToArray());
        second.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        Assert.Equal(HttpStatusCode.Conflict, (await finance.PostAsync($"/api/treasury/movements/{paid.Id}/evidence",
            new MultipartFormDataContent { { second, "file", "other.pdf" } })).StatusCode);
        Assert.Equal(proved.EvidenceFileId, await factory.WithDbAsync(db =>
            db.CashMovements.Where(m => m.Id == paid.Id).Select(m => m.EvidenceFileId).SingleAsync()));
        // The proof is the treasury's and the holder's to open, nobody else's.
        Assert.Equal(HttpStatusCode.OK, (await custodian.GetAsync($"/api/files/{proved.EvidenceFileId}")).StatusCode);
        var stranger = await factory.NewUserAsync("Staff", position: "AdmissionsOfficer");
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync($"/api/files/{proved.EvidenceFileId}")).StatusCode);
        Assert.Equal(0m, (await RowAsync(custodian, custody.Id)).Balance);

        // A movement without proof or a reason is refused.
        Assert.Equal(HttpStatusCode.BadRequest,
            (await finance.PostAsync("/api/treasury/movements", Form("Receipt", to: custody.Id, amount: 10, exception: null))).StatusCode);
    }

    [Fact]
    public async Task Earlier_days_need_the_deputy_and_closed_days_need_the_ceo_to_reopen()
    {
        var ceo = await factory.AdminAsync();
        var finance = await FinanceAsync();
        var deputy = await DeputyAsync();
        var bank = await LocationAsync(ceo, await IdOfAsync(finance), 0, "Bank", "TRY");

        // R07-01: finance enters today's movements only.
        var backdated = await finance.PostAsync("/api/treasury/movements", Form("Receipt", to: bank.Id, amount: 1000, on: "2026-11-10", rate: 42));
        Assert.Equal(HttpStatusCode.Forbidden, backdated.StatusCode);
        Assert.Equal("backdate_not_allowed", await CodeAsync(backdated));
        Assert.Equal("future_date", await CodeAsync(await finance.PostAsync("/api/treasury/movements",
            Form("Receipt", to: bank.Id, amount: 1000, on: "2026-11-17", rate: 42))));
        var late = await MoveAsync(deputy, Form("Receipt", to: bank.Id, amount: 100000, on: "2026-11-10", rate: 42));
        Assert.Equal(2380.95m, late.UsdEquivalent);

        // The deputy closes the books; nothing more goes into closed days, even for them.
        Assert.Equal(HttpStatusCode.Forbidden, (await finance.PostAsJsonAsync("/api/treasury/closes", new { through = "2026-11-12" })).StatusCode);
        await ReadAsync<CloseRow>(await deputy.PostAsJsonAsync("/api/treasury/closes", new { through = "2026-11-12", note = "Week reconciled" }));
        try
        {
            Assert.Equal("period_closed", await CodeAsync(await deputy.PostAsync("/api/treasury/movements",
                Form("Receipt", to: bank.Id, amount: 5, on: "2026-11-11", rate: 42))));

            // Reopening needs the CEO.
            var reopen = await deputy.PostAsJsonAsync("/api/treasury/closes", new { through = "2026-11-01" });
            Assert.Equal("reopen_ceo_only", await CodeAsync(reopen));
            await ReadAsync<CloseRow>(await ceo.PostAsJsonAsync("/api/treasury/closes", new { through = "2026-11-01", note = "Late invoice" }));
            await MoveAsync(deputy, Form("Receipt", to: bank.Id, amount: 5, on: "2026-11-11", rate: 42));
        }
        finally
        {
            await ceo.PostAsJsonAsync("/api/treasury/closes", new { through = "2000-01-01", note = "Tests leave the books open" });
        }

        // The same old balance can't be brought in twice (R08-01).
        var reference = $"OLD-{Guid.NewGuid():N}"[..20];
        await LocationAsync(ceo, await IdOfAsync(finance), 10, "Safe", "TRY", reference);
        Assert.Equal(HttpStatusCode.BadRequest, (await ceo.PostAsJsonAsync("/api/treasury/locations", new
        {
            name = $"Again {Guid.NewGuid():N}"[..20], kind = "Safe", currency = "TRY", holderId = await IdOfAsync(finance),
            openingBalance = 10, openedOn = Today, legacyRef = reference,
        })).StatusCode);
    }

    [Fact]
    public async Task A_count_short_by_fifty_stays_open_and_a_mistake_is_undone_by_a_reversal()
    {
        var ceo = await factory.AdminAsync();
        var finance = await FinanceAsync();
        var deputy = await DeputyAsync();
        var custodian = await factory.NewUserAsync("Staff", position: "SalesConsultant");
        var custody = await LocationAsync(ceo, await IdOfAsync(custodian), 10000, "Custody");

        // R07-05: expected 10000, counted 9950: a shortage of 50 waits to be looked into.
        var count = await ReadAsync<CountRow>(await custodian.PostAsJsonAsync($"/api/treasury/locations/{custody.Id}/counts", new { counted = 9950 }),
            HttpStatusCode.Created);
        Assert.Equal((10000m, -50m, CashCountStatus.Open), (count.Expected, count.Difference, count.Status));
        // Nothing is taken from the holder: the books still say 10000.
        var row = await RowAsync(custodian, custody.Id);
        Assert.Equal((10000m, true), (row.Balance, row.CountedToday));
        var alerts = await ReadAsync<List<AlertRow>>(await ceo.GetAsync("/api/reports/alerts"));
        Assert.Contains(alerts, a => a.Kind == "CashDifference" && a.Data["difference"] == "-50"
            && a.Data["location"] == custody.Name);
        Assert.Contains((await finance.GetFromJsonAsync<TreasuryOverview>("/api/treasury", Json))!.OpenDifferences, c => c.Id == count.Id);

        Assert.Equal(HttpStatusCode.Forbidden, (await finance.PostAsJsonAsync($"/api/treasury/counts/{count.Id}/resolve", new { reason = "x" })).StatusCode);

        // The 50 was a payment entered twice: the deputy reverses the second one, and the next count matches.
        var centre = await TestMoney.GeneralCentreAsync(finance);
        await MoveAsync(finance, Form("Payment", custody.Id, amount: 50, centre: centre));
        var twice = await MoveAsync(finance, Form("Payment", custody.Id, amount: 50, centre: centre));
        Assert.Equal(HttpStatusCode.Forbidden, (await finance.PostAsJsonAsync($"/api/treasury/movements/{twice.Id}/reverse", new { reason = "Twice" })).StatusCode);
        var reversal = await ReadAsync<MovementRow>(await deputy.PostAsJsonAsync($"/api/treasury/movements/{twice.Id}/reverse", new { reason = "Entered twice" }));
        Assert.Equal((CashMovementKind.Reversal, twice.Id, (Guid?)custody.Id), (reversal.Kind, reversal.ReversalOfId!.Value, reversal.ToId));
        Assert.Equal(HttpStatusCode.Conflict, (await deputy.PostAsJsonAsync($"/api/treasury/movements/{twice.Id}/reverse", new { reason = "Again" })).StatusCode);
        Assert.Equal(9950m, (await RowAsync(custodian, custody.Id)).Balance);

        var recount = await ReadAsync<CountRow>(await custodian.PostAsJsonAsync($"/api/treasury/locations/{custody.Id}/counts", new { counted = 9950 }),
            HttpStatusCode.Created);
        Assert.Equal(CashCountStatus.Matched, recount.Status);
        var resolved = await ReadAsync<CountRow>(await deputy.PostAsJsonAsync($"/api/treasury/counts/{count.Id}/resolve",
            new { reason = "A payment entered twice; reversed" }));
        Assert.Equal(CashCountStatus.Resolved, resolved.Status);
    }

    [Fact]
    public async Task Liquidity_counts_only_the_company_s_own_money_against_the_approved_spending()
    {
        var ceo = await factory.AdminAsync();
        var deputy = await DeputyAsync();
        var finance = await FinanceAsync();
        var financeId = await IdOfAsync(finance);

        // Only the CEO sets the approved monthly spending.
        Assert.Equal(HttpStatusCode.Forbidden, (await deputy.PutAsJsonAsync("/api/treasury/spending", new { monthly = new { EUR = 25000 } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ceo.PutAsJsonAsync("/api/treasury/spending", new { monthly = new { EUR = 0 } })).StatusCode);
        var spending = await ReadAsync<SpendingView>(await ceo.PutAsJsonAsync("/api/treasury/spending", new { monthly = new { EUR = 25000 } }));
        Assert.Equal(25000m, spending.Monthly[Currency.EUR]);

        LiquidityLine Eur(ManagementSummary s) => s.Liquidity.Lines.Single(l => l.Currency == Currency.EUR);
        async Task<LiquidityLine> NowAsync() => Eur(await ReadAsync<ManagementSummary>(await ceo.GetAsync("/api/reports/management")));
        var before = await NowAsync();

        var safe = await LocationAsync(ceo, financeId, 40000, "Safe", "EUR");
        var custody = await LocationAsync(ceo, financeId, 0, "Custody", "EUR");
        await LocationAsync(ceo, financeId, 7000, "ThirdParty", "EUR");
        await MoveAsync(finance, Form("Transfer", safe.Id, custody.Id, 3000, rate: 0.92m));

        // Money held for others and money on its way are shown apart, never as available.
        var after = await NowAsync();
        Assert.Equal(37000m, after.Available - before.Available);
        Assert.Equal(3000m, after.InTransit - before.InTransit);
        Assert.Equal(7000m, after.HeldForOthers - before.HeldForOthers);
        Assert.Equal(25000m, after.MonthlySpending);
        Assert.Equal(decimal.Floor(after.Available / 25000 * 10) / 10, after.Months);
        Assert.Equal(after.Available < 50000, after.Warning);
        Assert.True((await ReadAsync<ManagementSummary>(await ceo.GetAsync("/api/reports/management"))).Liquidity.Available);
    }
}
