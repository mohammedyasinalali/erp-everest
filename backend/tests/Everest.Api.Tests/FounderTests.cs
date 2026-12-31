using System.Net;
using System.Net.Http.Json;
using Everest.Api.Reports;
using Everest.Api.Treasury;
using Everest.Domain.Common;
using Everest.Domain.Treasury;
using static Everest.Api.Tests.ObligationTests;
using static Everest.Api.Tests.PartnersTests;

namespace Everest.Api.Tests;

/// <summary>Net assets, the founder's own account and what the company owns (owner spec R08-01, R08-03).</summary>
[Collection(ApiCollection.Name)]
public class FounderTests(ApiFactory factory)
{
    private const string Founder = "/api/treasury/founder";
    private const string Assets = "/api/treasury/assets";

    private static Task<HttpResponseMessage> EntryAsync(HttpClient client, string kind, decimal amount, params (string Name, object? Value)[] more) =>
        client.PostAsync($"{Founder}/entries", TestMoney.Form([("kind", kind), ("amount", amount), ("currency", "USD"), .. more]));

    private static FounderAccountLine Usd(FounderView view) =>
        view.Lines.SingleOrDefault(l => l.Currency == Currency.USD) ?? new FounderAccountLine(Currency.USD, 0, 0, 0, 0, 0);

    private static decimal Net(ManagementSummary summary) => summary.NetAssets.SingleOrDefault(n => n.Currency == Currency.USD)?.Total ?? 0;

    private static async Task<ManagementSummary> DashboardAsync(HttpClient client) =>
        await ReadAsync<ManagementSummary>(await client.GetAsync("/api/reports/management?period=month"));

    [Fact]
    public async Task The_founders_account_is_kept_apart_and_its_cash_goes_through_the_treasury()
    {
        var ceo = await factory.AdminAsync();
        var safe = await SafeAsync(ceo, await IdOfAsync(ceo), 1000);
        var before = Usd(await ReadAsync<FounderView>(await ceo.GetAsync(Founder)));
        (string, object?)[] cash = [("locationId", safe.Id), ("exceptionReason", "By hand")];

        // R08-01: an opening balance has its old reference and comes in once.
        var legacy = $"OLD-{Guid.NewGuid():N}"[..20];
        await ReadAsync<FounderView>(await EntryAsync(ceo, "Capital", 20000, ("legacyRef", legacy), ("on", "2026-01-01")));
        Assert.Contains("\"legacyRef\"", await (await EntryAsync(ceo, "Loan", 10, ("legacyRef", legacy))).Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.BadRequest, (await EntryAsync(ceo, "Loan", 10)).StatusCode);

        await ReadAsync<FounderView>(await EntryAsync(ceo, "Loan", 3000, cash));
        await ReadAsync<FounderView>(await EntryAsync(ceo, "Salary", 1500, ("note", "November")));
        var view = await ReadAsync<FounderView>(await EntryAsync(ceo, "Drawing", 600, cash));
        var after = Usd(view);
        Assert.Equal((20000m, 3000m, 900m), (after.Capital - before.Capital, after.Loans - before.Loans, after.Current - before.Current));
        // The safe holds 1000 + 3000 − 600. The loan and what is owed on the account aren't the company's own.
        Assert.Equal(2400m, after.NetAssets - before.NetAssets);
        Assert.Equal(-1500m, after.AfterFounder - before.AfterFounder);
        Assert.Equal((after.Current, FounderEntryKind.Drawing), (view.Entries[0].Running, view.Entries[0].Kind));

        // Paying back more than was lent is a drawing, and the safe can't give what it doesn't hold.
        Assert.Equal("founder_exceeds", await CodeAsync(await EntryAsync(ceo, "Loan", after.Loans + 1, [("toFounder", true), .. cash])));
        Assert.Equal("insufficient", await CodeAsync(await EntryAsync(ceo, "Drawing", 90000, cash)));

        // Its cash is spoken for: finance can't settle a debt with it, and sees only that it moved.
        var finance = await factory.NewUserAsync("Staff", position: "FinanceOfficer");
        var loan = view.Entries.First(e => e.Kind == FounderEntryKind.Loan && e.MovementId is not null);
        var debt = await ReadAsync<ObligationRow>(await finance.PostAsJsonAsync("/api/treasury/obligations", new
        {
            kind = "Debt", direction = "OwedToUs", partyKind = "Other", partyName = "Someone", amount = 100, currency = "USD", reason = "Old rent",
        }), HttpStatusCode.Created);
        Assert.DoesNotContain((await ReadAsync<ObligationView>(await finance.GetAsync($"/api/treasury/obligations/{debt.Id}"))).CashSources, s => s.Id == loan.MovementId);
        var moved = (await ReadAsync<LocationView>(await finance.GetAsync($"/api/treasury/locations/{safe.Id}"))).Movements.Single(m => m.Id == loan.MovementId);
        Assert.Equal("Founder's account", moved.Description);

        // Reversing the movement undoes the entry; a credit is cancelled with its reason.
        await ReadAsync<MovementRow>(await ceo.PostAsJsonAsync($"/api/treasury/movements/{loan.MovementId}/reverse", new { reason = "Entered twice" }));
        var salary = view.Entries.First(e => e.Kind == FounderEntryKind.Salary);
        view = await ReadAsync<FounderView>(await ceo.PostAsJsonAsync($"{Founder}/entries/{salary.Id}/cancel", new { reason = "On the payroll already" }));
        Assert.Equal((before.Loans, before.Current - 600), (Usd(view).Loans, Usd(view).Current));
        Assert.Equal((true, "Entered twice", (decimal?)null), (view.Entries.Single(e => e.Id == loan.Id).Undone, view.Entries.Single(e => e.Id == loan.Id).UndoneReason,
            view.Entries.Single(e => e.Id == loan.Id).Running));

        // R08-03: private to the CEO.
        foreach (var position in new[] { "Deputy", "FinanceOfficer", "Marketing" })
        {
            var other = await factory.NewUserAsync(position == "Deputy" ? "Admin" : "Staff", position: position);
            Assert.Equal(HttpStatusCode.Forbidden, (await other.GetAsync(Founder)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await EntryAsync(other, "Drawing", 1, cash)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await other.PostAsJsonAsync($"{Founder}/entries/{salary.Id}/cancel", new { reason = "x" })).StatusCode);
        }
    }

    [Fact]
    public async Task Net_assets_add_up_to_their_parts_without_money_held_for_others()
    {
        var ceo = await factory.AdminAsync();
        var finance = await factory.NewUserAsync("Staff", position: "FinanceOfficer");
        var before = await DashboardAsync(ceo);

        // R08-01: an asset from the old records comes in once.
        var legacy = $"AST-{Guid.NewGuid():N}"[..20];
        object Asset(string? old) => new { kind = "Furniture", name = "مكاتب", place = "المكتب", purchasedOn = "2025-05-01", cost = 4000, value = 2500, currency = "USD", legacyRef = old };
        var desks = await ReadAsync<AssetRow>(await finance.PostAsJsonAsync(Assets, Asset(legacy)), HttpStatusCode.Created);
        Assert.Contains("\"legacyRef\"", await (await finance.PostAsJsonAsync(Assets, Asset(legacy))).Content.ReadAsStringAsync());
        await SafeAsync(ceo, await IdOfAsync(ceo), 1000);
        await ReadAsync<LocationRow>(await ceo.PostAsJsonAsync("/api/treasury/locations", new
        {
            name = $"Held {Guid.NewGuid():N}"[..30], kind = "ThirdParty", currency = "USD", holderId = await IdOfAsync(ceo), openingBalance = 7000, openedOn = "2026-11-16",
        }), HttpStatusCode.Created);
        // An opening debt is dated before the books opened (16 November in the tests), so a supervisor brings it in.
        await ReadAsync<ObligationRow>(await ceo.PostAsJsonAsync("/api/treasury/obligations", new
        {
            kind = "Debt", direction = "OwedByUs", partyKind = "Other", partyName = "Landlord", amount = 300, currency = "USD", reason = "Rent",
            legacyRef = $"R-{Guid.NewGuid():N}"[..20], openedOn = "2026-11-15",
        }), HttpStatusCode.Created);

        // 2500 of furniture + 1000 of cash − 300 of rent; the 7000 held for others isn't ours.
        var after = await DashboardAsync(ceo);
        Assert.Equal(3200m, Net(after) - Net(before));
        var line = after.NetAssets.Single(n => n.Currency == Currency.USD);
        Assert.Equal(line.Total, line.Cash + line.OwedToUs + line.Commissions + line.Grants + line.Assets - line.OwedByUs);
        var details = await ReadAsync<DetailsPage>(await ceo.GetAsync("/api/reports/management/netAssets?period=month"));
        Assert.Equal(after.NetAssets.Select(n => n.Total), details.Sums.Select(s => s.Amount));
        Assert.Contains(details.Rows, r => r is { Part: "OwedByUs", Title: "Landlord", Amount.Amount: -300 });

        var held = await ReadAsync<AssetsView>(await finance.GetAsync(Assets));
        Assert.Contains(held.Items, a => a.Id == desks.Id && a.Value == 2500);
        Assert.Equal(line.Assets, held.Totals.Single(t => t.Currency == Currency.USD).Amount);

        // Worth less now, then sold: it stops counting. Only the supervisors take one off.
        var change = new { kind = "Furniture", name = "مكاتب", value = 2000 };
        Assert.Equal(2000, (await ReadAsync<AssetRow>(await finance.PutAsJsonAsync($"{Assets}/{desks.Id}", change))).Value);
        Assert.Equal(2700m, Net(await DashboardAsync(ceo)) - Net(before));
        var gone = new { reason = "Sold" };
        Assert.Equal(HttpStatusCode.Forbidden, (await finance.PostAsJsonAsync($"{Assets}/{desks.Id}/remove", gone)).StatusCode);
        var deputy = await factory.NewUserAsync("Admin", position: "Deputy");
        await ReadAsync<AssetRow>(await deputy.PostAsJsonAsync($"{Assets}/{desks.Id}/remove", gone));
        Assert.Equal(HttpStatusCode.BadRequest, (await finance.PutAsJsonAsync($"{Assets}/{desks.Id}", change)).StatusCode);
        Assert.Equal(700m, Net(await DashboardAsync(ceo)) - Net(before));

        var marketing = await factory.NewUserAsync("Staff", position: "Marketing");
        Assert.Equal(HttpStatusCode.Forbidden, (await marketing.GetAsync(Assets)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await marketing.PostAsJsonAsync(Assets, Asset(null))).StatusCode);
    }
}
