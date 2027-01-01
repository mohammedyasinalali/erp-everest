using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Everest.Api.Applications;
using Everest.Api.Commissions;
using Everest.Api.Grants;
using Everest.Api.Partners;
using Everest.Api.Treasury;
using Everest.Domain.Common;
using Everest.Domain.Grants;
using Everest.Domain.Partners;
using Everest.Domain.Treasury;
using Microsoft.EntityFrameworkCore;
using static Everest.Api.Tests.PartnersTests;

namespace Everest.Api.Tests;

/// <summary>Grant stock, its capital, its sales and their result (owner spec R06).</summary>
[Collection(ApiCollection.Name)]
public class GrantsTests(ApiFactory factory)
{
    private static async Task<Guid> AgentAsync(HttpClient client, Guid? marketId = null)
    {
        var created = await client.PostAsJsonAsync("/api/agents", new { marketId = marketId ?? Everest.Domain.Agents.Market.ArabId, fullName = $"Agent {Guid.NewGuid():N}"[..20], country = "Turkey", city = "Istanbul", phone = "+90 1" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var json = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("id").GetGuid();
    }

    private static async Task<Guid> IdOfAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<Everest.Api.Auth.CurrentUser>("/api/auth/me", Json))!.Id;

    /// <summary>A reference in the old records that no other grant carries.</summary>
    internal static string OldRef() => $"OLD-G-{Guid.NewGuid():N}"[..24];

    /// <summary>
    /// A grant in stock. It carries an old reference so that it comes in whichever test runs first: until a test opens
    /// the books with a safe, every grant entered is opening stock (R08-01).
    /// </summary>
    private static async Task<GrantDetail> GrantAsync(HttpClient finance, Guid universityId, string source = "Target", decimal nominal = 4000) =>
        await ReadAsync<GrantDetail>(await finance.PostAsJsonAsync("/api/grants", new
        {
            source,
            universityId,
            currency = "USD",
            nominalValue = nominal,
            cashCost = 0,
            validUntil = "2027-09-30",
            faculties = "Engineering",
            language = "English",
            legacyRef = OldRef(),
        }), HttpStatusCode.Created);

    /// <summary>A posted receipt of <paramref name="amount"/> USD into a new safe held by <paramref name="ceo"/>.</summary>
    private static async Task<Guid> ReceiptAsync(HttpClient ceo, decimal amount)
    {
        var safe = await ReadAsync<LocationRow>(await ceo.PostAsJsonAsync("/api/treasury/locations", new
        {
            name = $"Safe {Guid.NewGuid():N}"[..30],
            kind = "Safe",
            currency = "USD",
            holderId = await IdOfAsync(ceo),
            openingBalance = 0,
            openedOn = "2026-11-16",
        }), HttpStatusCode.Created);
        var form = new MultipartFormDataContent
        {
            { new StringContent("Receipt"), "kind" },
            { new StringContent(safe.Id.ToString()), "toId" },
            { new StringContent(amount.ToString(CultureInfo.InvariantCulture)), "amount" },
            { new StringContent("مشتري المنحة"), "counterparty" },
            { new StringContent("Receipt to follow"), "exceptionReason" },
        };
        var receipt = await ReadAsync<MovementRow>(await ceo.PostAsync("/api/treasury/movements", form), HttpStatusCode.Created);
        Assert.Equal(CashMovementStatus.Posted, receipt.Status);
        return receipt.Id;
    }

    private static async Task<ObligationRow> OweAgentAsync(HttpClient ceo, Guid agentId, decimal amount) =>
        await ReadAsync<ObligationRow>(await ceo.PostAsJsonAsync("/api/treasury/obligations", new
        {
            kind = "Debt",
            direction = "OwedByUs",
            partyKind = "Agent",
            partyId = agentId,
            amount,
            currency = "USD",
            reason = "Agent's share",
            costCentreId = await TestMoney.GeneralCentreAsync(ceo),
            spendingClass = "Variable",
        }), HttpStatusCode.Created);

    private static async Task<ObligationRow> ObligationAsync(HttpClient ceo, Guid id) =>
        (await ReadAsync<ObligationView>(await ceo.GetAsync($"/api/treasury/obligations/{id}"))).Obligation;

    /// <summary>November's result line of one university, as the API sends it.</summary>
    private static async Task<JsonElement> ResultOfAsync(HttpClient client, string university)
    {
        using var json = JsonDocument.Parse(await client.GetStringAsync("/api/grants/results?from=2026-11-01&to=2026-11-30"));
        return json.RootElement.GetProperty("byUniversity").EnumerateArray().Single(l => l.GetProperty("key").GetString() == university).Clone();
    }

    /// <summary>The only sale on a grant's page, as the API sends it.</summary>
    private static async Task<JsonElement> SaleOfAsync(HttpClient client, Guid grantId)
    {
        using var json = JsonDocument.Parse(await client.GetStringAsync($"/api/grants/{grantId}"));
        return json.RootElement.GetProperty("sales").EnumerateArray().Single().Clone();
    }

    /// <summary>The one field a refused request names.</summary>
    private static async Task<string> RefusedFieldAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return Assert.Single(problem.RootElement.GetProperty("errors").EnumerateObject()).Name;
    }

    [Fact]
    public async Task A_sale_on_credit_cannot_fall_due_before_it()
    {
        var ceo = await factory.AdminAsync();
        var grant = (await GrantAsync(ceo, await ProgramsTests.UniversityAsync(ceo))).Grant;
        await ReadAsync<GrantDetail>(await ceo.PostAsJsonAsync($"/api/grants/{grant.Id}/value", new { valuation = 1600 }));
        var refused = await ceo.PostAsJsonAsync($"/api/grants/{grant.Id}/sell", new
        {
            kind = "Deferred",
            buyer = "Agent",
            buyerId = await AgentAsync(ceo),
            price = 1900,
            directCosts = 0,
            documentRef = "contract",
            dueOn = "2020-01-01",
        });
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        using var problem = JsonDocument.Parse(await refused.Content.ReadAsStringAsync());
        Assert.Equal("dueOn", Assert.Single(problem.RootElement.GetProperty("errors").EnumerateObject()).Name);
    }

    [Fact]
    public async Task Only_the_ceo_sets_the_capital_and_a_sale_under_it_needs_prior_approval()
    {
        var ceo = await factory.AdminAsync();
        var deputy = await factory.NewUserAsync("Admin", position: "Deputy");
        var finance = await factory.NewUserAsync("Staff", position: "FinanceOfficer");
        var seller = await factory.NewUserAsync("Staff", position: "SalesManager");
        var universityId = await ProgramsTests.UniversityAsync(ceo);
        var agentId = await AgentAsync(ceo);

        var grant = (await GrantAsync(finance, universityId)).Grant;
        Assert.Equal((GrantStatus.InStock, (decimal?)null), (grant.Status, grant.Valuation));
        Assert.Equal(HttpStatusCode.Forbidden, (await seller.PostAsJsonAsync("/api/grants", new { })).StatusCode);

        // R06-02: Ali alone sets the capital. Not finance, not the deputy.
        Assert.Equal(HttpStatusCode.Forbidden, (await finance.PostAsJsonAsync($"/api/grants/{grant.Id}/value", new { valuation = 1600 })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await deputy.PostAsJsonAsync($"/api/grants/{grant.Id}/value", new { valuation = 1600 })).StatusCode);
        await ReadAsync<GrantDetail>(await ceo.PostAsJsonAsync($"/api/grants/{grant.Id}/value", new { valuation = 1600 }));

        // The agent is owed 2000; the sale at 1500 is set against it.
        var owedToAgent = await OweAgentAsync(ceo, agentId, 2000);
        var offsets = await ReadAsync<List<GrantOffsetOption>>(await seller.GetAsync($"/api/grants/offsets?agentId={agentId}&currency=USD"));
        Assert.Equal(owedToAgent.Id, Assert.Single(offsets).Id);
        object Sale(decimal price) => new
        {
            kind = "Offset",
            buyer = "Agent",
            buyerId = agentId,
            price,
            directCosts = 0,
            offsetObligationId = owedToAgent.Id,
        };

        // 1600 against 1500 needs approval first.
        var refused = await seller.PostAsJsonAsync($"/api/grants/{grant.Id}/sell", Sale(1500));
        Assert.Equal("loss_approval_required", await CodeAsync(refused));
        Assert.Equal(HttpStatusCode.NoContent, (await seller.PostAsJsonAsync($"/api/grants/{grant.Id}/loss-request", new { price = 1500, note = "Agent asks" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await seller.PostAsJsonAsync($"/api/grants/{grant.Id}/loss-approval", new { floor = 1500, note = "Me" })).StatusCode);
        var approved = await ReadAsync<GrantDetail>(await ceo.PostAsJsonAsync($"/api/grants/{grant.Id}/loss-approval",
            new { floor = 1500, note = "موافقة خطية من المدير التنفيذي" }));
        Assert.Equal(1500m, approved.Grant.LossFloor);

        var sold = await ReadAsync<GrantDetail>(await seller.PostAsJsonAsync($"/api/grants/{grant.Id}/sell", Sale(1500)));
        var sale = sold.Grant.Sale!;
        Assert.Equal((GrantStatus.Sold, -100m, true), (sold.Grant.Status, sale.Result, sale.LossApproved));
        // No cash: the agent's balance goes down by the sale and what the agent owes is settled by it.
        Assert.Equal(500m, (await ObligationAsync(ceo, owedToAgent.Id)).Balance);
        Assert.Equal((1500m, 0m), ((await ObligationAsync(ceo, sale.ObligationId!.Value)).Settled, sale.Owed!.Value));

        // A grant is sold once.
        var again = await seller.PostAsJsonAsync($"/api/grants/{grant.Id}/sell", Sale(1700));
        Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);
        Assert.Contains("already sold", await again.Content.ReadAsStringAsync());

        // Cancelled: the offset is undone, the grant is back in stock and the agent is owed 2000 again.
        Assert.Equal(HttpStatusCode.Forbidden,
            (await seller.PostAsJsonAsync($"/api/grants/sales/{sale.Id}/cancel", new { reason = "Mistake", note = "x" })).StatusCode);
        var cancelled = await ReadAsync<GrantDetail>(await finance.PostAsJsonAsync($"/api/grants/sales/{sale.Id}/cancel",
            new { reason = "NotAdmitted", note = "لم يُقبل الطالب" }));
        Assert.Equal(GrantStatus.InStock, cancelled.Grant.Status);
        Assert.Equal((GrantSaleStatus.Cancelled, GrantIssuance.Refused), (cancelled.Sales.Single().Status, cancelled.Sales.Single().Issuance));
        Assert.Equal(2000m, (await ObligationAsync(ceo, owedToAgent.Id)).Balance);
        Assert.Equal(ObligationStatus.Cancelled, (await ObligationAsync(ceo, sale.ObligationId!.Value)).Status);
    }

    [Fact]
    public async Task A_sale_under_the_capital_is_approved_by_the_ceo_alone()
    {
        var ceo = await factory.AdminAsync();
        var deputy = await factory.NewUserAsync("Admin", position: "Deputy");
        var finance = await factory.NewUserAsync("Staff", position: "FinanceOfficer");
        var grant = (await GrantAsync(finance, await ProgramsTests.UniversityAsync(ceo))).Grant;
        await ReadAsync<GrantDetail>(await ceo.PostAsJsonAsync($"/api/grants/{grant.Id}/value", new { valuation = 1600 }));

        // R06-02: a price under the capital is the CEO's word alone. The deputy sells and asks, like anyone who sells.
        var me = await deputy.GetFromJsonAsync<Everest.Api.Auth.CurrentUser>("/api/auth/me", Json);
        Assert.DoesNotContain("grants.approve-loss", me!.Permissions!);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await deputy.PostAsJsonAsync($"/api/grants/{grant.Id}/loss-approval", new { floor = 1500, note = "Me" })).StatusCode);
        Assert.Null((await ReadAsync<GrantDetail>(await ceo.GetAsync($"/api/grants/{grant.Id}"))).Grant.LossFloor);

        // What the deputy asks for reaches the CEO, and no other deputy is told to decide it.
        var other = await factory.NewUserAsync("Admin", position: "Deputy");
        Assert.Equal(HttpStatusCode.NoContent,
            (await deputy.PostAsJsonAsync($"/api/grants/{grant.Id}/loss-request", new { price = 1500, note = "Agent asks" })).StatusCode);
        bool Asked(Everest.Api.Notifications.NotificationsResponse? list) =>
            list!.Items.Any(n => n.Type == Everest.Domain.Notifications.NotificationType.GrantLossRequested && n.Link == $"/grants/{grant.Id}");
        Assert.True(Asked(await ceo.GetFromJsonAsync<Everest.Api.Notifications.NotificationsResponse>("/api/notifications", Json)));
        Assert.False(Asked(await other.GetFromJsonAsync<Everest.Api.Notifications.NotificationsResponse>("/api/notifications", Json)));

        var approved = await ReadAsync<GrantDetail>(await ceo.PostAsJsonAsync($"/api/grants/{grant.Id}/loss-approval",
            new { floor = 1500, note = "موافقة خطية من المدير التنفيذي" }));
        Assert.Equal(1500m, approved.Grant.LossFloor);
    }

    [Fact]
    public async Task A_cancelled_credit_sale_leaves_nothing_owed_for_the_grant()
    {
        var ceo = await factory.AdminAsync();
        var finance = await factory.NewUserAsync("Staff", position: "FinanceOfficer");
        var agentId = await AgentAsync(ceo);
        var grant = (await GrantAsync(finance, await ProgramsTests.UniversityAsync(ceo))).Grant;
        await ReadAsync<GrantDetail>(await ceo.PostAsJsonAsync($"/api/grants/{grant.Id}/value", new { valuation = 1600 }));
        var sale = (await ReadAsync<GrantDetail>(await ceo.PostAsJsonAsync($"/api/grants/{grant.Id}/sell", new
        {
            kind = "Deferred", buyer = "Agent", buyerId = agentId, price = 1900, directCosts = 0, documentRef = "تعهد الوكيل 31", dueOn = "2026-12-31",
        }))).Grant.Sale!;
        var receivable = sale.ObligationId!.Value;

        // The agent paid 500 of the 1900: the receipt is set against what the agent owes, in the treasury.
        var receipt = await ReceiptAsync(ceo, 500);
        (await finance.PostAsync("/api/treasury/allocations", ObligationTests.Allocate(receivable, 500, movement: receipt))).EnsureSuccessStatusCode();
        Assert.Equal(1400m, (await ObligationAsync(ceo, receivable)).Balance);

        // Cancelled, the grant is back in stock: the 1400 never paid is no longer owed, and the 500 received stays received.
        var cancelled = await ReadAsync<GrantDetail>(await finance.PostAsJsonAsync($"/api/grants/sales/{sale.Id}/cancel",
            new { reason = "StudentWithdrew", refund = 0, note = "انسحب الطالب" }));
        Assert.Equal(GrantStatus.InStock, cancelled.Grant.Status);
        var after = await ReadAsync<ObligationView>(await ceo.GetAsync($"/api/treasury/obligations/{receivable}"));
        Assert.Equal((0m, ObligationStatus.Settled), (after.Obligation.Balance, after.Obligation.Status));
        Assert.Contains(after.Allocations, a => a.MovementId == receipt && a.Amount == 500 && a.ReversedAt is null);
        Assert.Empty((await ReadAsync<ObligationsView>(await ceo.GetAsync($"/api/treasury/obligations?partyKind=Agent&partyId={agentId}"))).Items);
    }

    [Fact]
    public async Task What_a_cancelled_sale_gives_back_is_owed_in_the_treasury_and_what_it_keeps_is_in_the_result()
    {
        var ceo = await factory.AdminAsync();
        var finance = await factory.NewUserAsync("Staff", position: "FinanceOfficer");
        var grant = (await GrantAsync(finance, await ProgramsTests.UniversityAsync(ceo))).Grant;
        await ReadAsync<GrantDetail>(await ceo.PostAsJsonAsync($"/api/grants/{grant.Id}/value", new { valuation = 1600 }));
        var buyer = $"أهل الطالب {Guid.NewGuid():N}"[..24];
        object Paid(Guid receipt) => new { kind = "Paid", buyer = "Other", buyerName = buyer, price = 1900, directCosts = 0, movementId = receipt };
        var sale = (await ReadAsync<GrantDetail>(await ceo.PostAsJsonAsync($"/api/grants/{grant.Id}/sell", Paid(await ReceiptAsync(ceo, 1900))))).Grant.Sale!;

        // The student withdrew: by the contract 1500 of the 1900 paid goes back and the company keeps 400.
        var cancelled = await ReadAsync<GrantDetail>(await finance.PostAsJsonAsync($"/api/grants/sales/{sale.Id}/cancel",
            new { reason = "StudentWithdrew", refund = 1500, note = "انسحب الطالب: العقد يرد 1500" }));
        Assert.Equal(GrantStatus.InStock, cancelled.Grant.Status);

        // What goes back is a debt the company owes the buyer, not a figure on the sale...
        var owedBack = Assert.Single(
            (await ReadAsync<ObligationsView>(await finance.GetAsync("/api/treasury/obligations?direction=OwedByUs&partyKind=Other"))).Items,
            o => o.PartyName == buyer);
        Assert.Equal((ObligationKind.Debt, 1500m, 1500m), (owedBack.Kind, owedBack.Amount, owedBack.Balance));

        // ...paid from the treasury like any debt, and no more than is owed.
        var safe = await TestMoney.SafeAsync(factory, 5000);
        Task<HttpResponseMessage> Pay(decimal amount) => finance.PostAsync("/api/treasury/movements", TestMoney.Form(
            ("kind", "Payment"), ("fromId", safe), ("amount", amount), ("settlesId", owedBack.Id), ("counterparty", buyer), ("exceptionReason", "Receipt to follow")));
        Assert.Equal("exceeds", await CodeAsync(await Pay(1600)));
        await ReadAsync<MovementRow>(await Pay(1500), HttpStatusCode.Created);
        Assert.Equal(ObligationStatus.Settled, (await ObligationAsync(ceo, owedBack.Id)).Status);
        Assert.Equal(3500m, await TestMoney.BalanceAsync(finance, safe));

        // The 400 kept is in the grant result of the month it was cancelled in: the cancelled sale itself adds nothing.
        var result = await ResultOfAsync(ceo, cancelled.Grant.University);
        Assert.Equal((0, 400m, 400m), (result.GetProperty("sales").GetInt32(), result.GetProperty("kept").GetDecimal(), result.GetProperty("net").GetDecimal()));
        var row = await SaleOfAsync(ceo, grant.Id);
        Assert.Equal((1900m, 1500m, 400m),
            (row.GetProperty("received").GetDecimal(), row.GetProperty("refund").GetDecimal(), row.GetProperty("kept").GetDecimal()));

        // Sold again at 1900, the result grows by that sale's own 300 only (R06-04).
        await ReadAsync<GrantDetail>(await ceo.PostAsJsonAsync($"/api/grants/{grant.Id}/sell", Paid(await ReceiptAsync(ceo, 1900))));
        result = await ResultOfAsync(ceo, cancelled.Grant.University);
        Assert.Equal((1, 300m, 400m, 700m), (result.GetProperty("sales").GetInt32(), result.GetProperty("result").GetDecimal(),
            result.GetProperty("kept").GetDecimal(), result.GetProperty("net").GetDecimal()));
    }

    [Fact]
    public async Task A_refund_is_said_when_cash_came_in_and_is_never_more_than_it()
    {
        var ceo = await factory.AdminAsync();
        var finance = await factory.NewUserAsync("Staff", position: "FinanceOfficer");
        var universityId = await ProgramsTests.UniversityAsync(ceo);
        async Task<GrantSaleRow> SoldAsync(object sale)
        {
            var grant = (await GrantAsync(finance, universityId)).Grant;
            await ReadAsync<GrantDetail>(await ceo.PostAsJsonAsync($"/api/grants/{grant.Id}/value", new { valuation = 1600 }));
            return (await ReadAsync<GrantDetail>(await ceo.PostAsJsonAsync($"/api/grants/{grant.Id}/sell", sale))).Grant.Sale!;
        }

        Task<HttpResponseMessage> Cancel(Guid saleId, decimal? refund) =>
            finance.PostAsJsonAsync($"/api/grants/sales/{saleId}/cancel", new { reason = "StudentWithdrew", refund, note = "انسحب الطالب" });

        // A credit sale at 1900: the agent paid 500 in cash, and 300 the company owed them was set against it.
        var agentId = await AgentAsync(ceo);
        var balance = await OweAgentAsync(ceo, agentId, 300);
        var credit = await SoldAsync(new { kind = "Deferred", buyer = "Agent", buyerId = agentId, price = 1900, directCosts = 0, documentRef = "تعهد الوكيل 32" });
        var receivable = credit.ObligationId!.Value;
        (await finance.PostAsync("/api/treasury/allocations", ObligationTests.Allocate(receivable, 500, movement: await ReceiptAsync(ceo, 500)))).EnsureSuccessStatusCode();
        (await finance.PostAsync("/api/treasury/allocations", ObligationTests.Allocate(receivable, 300, source: balance.Id))).EnsureSuccessStatusCode();

        // Cash came in, so cancelling says how much of it goes back: silence would keep it all, or owe it all, by guess.
        Assert.Equal("refund", await RefusedFieldAsync(await Cancel(credit.Id, null)));
        // No more than came in as cash, whatever the price was or was set against it.
        Assert.Equal("refund", await RefusedFieldAsync(await Cancel(credit.Id, 600)));

        // 200 goes back: the agent is owed that, and again the whole 300 that was set against the sale, and owes nothing
        // for the grant. The company keeps 300, out of the cash alone.
        await ReadAsync<GrantDetail>(await Cancel(credit.Id, 200));
        var open = (await ReadAsync<ObligationsView>(await ceo.GetAsync($"/api/treasury/obligations?partyKind=Agent&partyId={agentId}"))).Items;
        Assert.All(open, o => Assert.Equal(ObligationDirection.OwedByUs, o.Direction));
        Assert.Equal([200m, 300m], open.Select(o => o.Balance).Order());
        Assert.Equal(300m, (await ObligationAsync(ceo, balance.Id)).Balance);
        var row = await SaleOfAsync(ceo, credit.GrantId);
        Assert.Equal((500m, 200m, 300m),
            (row.GetProperty("received").GetDecimal(), row.GetProperty("refund").GetDecimal(), row.GetProperty("kept").GetDecimal()));

        // A sale set against the agent's balance brought in no cash: there is nothing to give back, the balance is owed again.
        var other = await AgentAsync(ceo);
        var owedToAgent = await OweAgentAsync(ceo, other, 2000);
        var offset = await SoldAsync(new { kind = "Offset", buyer = "Agent", buyerId = other, price = 1900, directCosts = 0, offsetObligationId = owedToAgent.Id });
        Assert.Equal("refund", await RefusedFieldAsync(await Cancel(offset.Id, 100)));
        await ReadAsync<GrantDetail>(await Cancel(offset.Id, null));
        Assert.Equal(2000m, (await ObligationAsync(ceo, owedToAgent.Id)).Balance);
    }

    [Fact]
    public async Task What_the_buyer_paid_another_party_for_a_cancelled_sale_stays_paid_and_goes_back_by_the_contract()
    {
        var ceo = await factory.AdminAsync();
        var finance = await factory.NewUserAsync("Staff", position: "FinanceOfficer");
        var agentId = await AgentAsync(ceo);
        var grant = (await GrantAsync(finance, await ProgramsTests.UniversityAsync(ceo))).Grant;
        await ReadAsync<GrantDetail>(await ceo.PostAsJsonAsync($"/api/grants/{grant.Id}/value", new { valuation = 1600 }));
        var sale = (await ReadAsync<GrantDetail>(await ceo.PostAsJsonAsync($"/api/grants/{grant.Id}/sell", new
        {
            kind = "Deferred", buyer = "Agent", buyerId = agentId, price = 1900, directCosts = 0, documentRef = "تعهد الوكيل 33",
        }))).Grant.Sale!;
        var receivable = sale.ObligationId!.Value;

        // The company owed another agent 500 and the buyer paid them directly, on their signed word: a settlement between
        // two parties, entered once from each debt's page. No cash went through the treasury.
        var paid = await OweAgentAsync(ceo, await AgentAsync(ceo), 500);
        (await finance.PostAsync("/api/treasury/allocations", ObligationTests.Allocate(paid.Id, 300, source: receivable, file: true))).EnsureSuccessStatusCode();
        (await finance.PostAsync("/api/treasury/allocations", ObligationTests.Allocate(receivable, 200, source: paid.Id, file: true))).EnsureSuccessStatusCode();
        Task<HttpResponseMessage> Cancel(decimal? refund) =>
            finance.PostAsJsonAsync($"/api/grants/sales/{sale.Id}/cancel", new { reason = "NotAdmitted", refund, note = "رفضت الجامعة الطالب" });

        // That 500 is what the sale brought in, as cash would be: cancelling says how much of it goes back.
        Assert.Equal("refund", await RefusedFieldAsync(await Cancel(null)));
        await ReadAsync<GrantDetail>(await Cancel(500));

        // The other agent was really paid and stays paid: owing them again would pay the same debt twice.
        var settled = await ObligationAsync(ceo, paid.Id);
        Assert.Equal((0m, ObligationStatus.Settled), (settled.Balance, settled.Status));

        // The buyer is owed the 500 back and owes nothing for a grant that is back in stock.
        var open = Assert.Single((await ReadAsync<ObligationsView>(await ceo.GetAsync($"/api/treasury/obligations?partyKind=Agent&partyId={agentId}"))).Items);
        Assert.Equal((ObligationDirection.OwedByUs, 500m), (open.Direction, open.Balance));
        var row = await SaleOfAsync(ceo, grant.Id);
        Assert.Equal((500m, 500m, 0m),
            (row.GetProperty("received").GetDecimal(), row.GetProperty("refund").GetDecimal(), row.GetProperty("kept").GetDecimal()));
    }

    [Fact]
    public async Task A_bought_grant_is_dated_earlier_only_by_the_deputy_or_the_ceo()
    {
        var ceo = await factory.AdminAsync();
        // An accountant given the right to sell: with it they enter a bought grant, and what it cost becomes a debt.
        var finance = await factory.NewUserAsync("Staff", position: "FinanceOfficer");
        (await ceo.PostAsJsonAsync("/api/extra-permissions", new { userId = await IdOfAsync(finance), permissions = new[] { "grants.sell" } }))
            .EnsureSuccessStatusCode();
        var universityId = await ProgramsTests.UniversityAsync(ceo);
        var partner = await ReadAsync<PartnerDetail>(await ceo.PostAsJsonAsync("/api/partners", new { kind = "University", universityId }),
            HttpStatusCode.Created);
        var agentId = await AgentAsync(ceo);
        object Purchase(string? receivedOn) => new
        {
            source = "Purchased", universityId, currency = "USD", nominalValue = 5000, partnerId = partner.Id, cashCost = 1000, receivedOn,
            sale = new { kind = "Deferred", buyer = "Agent", buyerId = agentId, price = 1300, directCosts = 0, documentRef = "تعهد الوكيل 21", dueOn = "2026-12-31" },
        };

        // R07-01: the debt would open on an earlier day, which only the deputy or the CEO may do.
        var earlier = await finance.PostAsJsonAsync("/api/grants", Purchase("2026-11-10"));
        Assert.Equal((HttpStatusCode.Forbidden, "backdate_not_allowed"), (earlier.StatusCode, await CodeAsync(earlier)));
        Assert.Equal(HttpStatusCode.Created, (await finance.PostAsJsonAsync("/api/grants", Purchase(null))).StatusCode);
        var byCeo = await ReadAsync<GrantDetail>(await ceo.PostAsJsonAsync("/api/grants", Purchase("2026-11-10")), HttpStatusCode.Created);
        Assert.Equal(new DateOnly(2026, 11, 10), byCeo.Grant.ReceivedOn);
    }

    [Fact]
    public async Task An_opening_stock_grant_carries_its_old_reference_and_comes_in_once()
    {
        var ceo = await factory.AdminAsync();
        var finance = await factory.NewUserAsync("Staff", position: "FinanceOfficer");
        var universityId = await ProgramsTests.UniversityAsync(ceo);
        // The books open with the first safe or account: in the tests, all of them open on 16 November.
        await TestMoney.SafeAsync(factory, 0);
        object Stock(string? legacyRef, string? receivedOn = "2026-10-01", string source = "Target") => new
        {
            source, universityId, currency = "USD", nominalValue = 4000, cashCost = 0, receivedOn, legacyRef,
        };
        static async Task<string?> RefOfAsync(HttpClient client, Guid id)
        {
            using var json = JsonDocument.Parse(await client.GetStringAsync($"/api/grants/{id}"));
            return json.RootElement.TryGetProperty("legacyRef", out var legacy) ? legacy.GetString() : null;
        }

        // R08-01: what was in stock before the books opened comes from the old records, with its reference there.
        Assert.Equal("legacyRef", await RefusedFieldAsync(await finance.PostAsJsonAsync("/api/grants", Stock(null))));
        Assert.Equal("legacyRef", await RefusedFieldAsync(await finance.PostAsJsonAsync("/api/grants", Stock("   "))));
        Assert.Equal("legacyRef", await RefusedFieldAsync(await finance.PostAsJsonAsync("/api/grants", Stock(new string('9', 81)))));
        var reference = OldRef();
        var first = await ReadAsync<GrantDetail>(await finance.PostAsJsonAsync("/api/grants", Stock($"  {reference} ")), HttpStatusCode.Created);
        Assert.Equal((new DateOnly(2026, 10, 1), GrantStatus.InStock), (first.Grant.ReceivedOn, first.Grant.Status));
        Assert.Equal(reference, await RefOfAsync(finance, first.Grant.Id));

        // The same grant a second time is refused with a code of its own, whoever enters it and whatever else it says.
        var stock = await factory.WithDbAsync(db => db.Grants.CountAsync());
        foreach (var again in new[] { Stock(reference), Stock(reference, "2026-09-15", "Free"), Stock(reference, null) })
        {
            var refused = await ceo.PostAsJsonAsync("/api/grants", again);
            Assert.Equal((HttpStatusCode.Conflict, "legacy_ref_used"), (refused.StatusCode, await CodeAsync(refused)));
        }

        Assert.Equal(stock, await factory.WithDbAsync(db => db.Grants.CountAsync()));

        // A grant received since the books opened isn't opening stock: it needs no reference, and keeps one it is given.
        var fresh = await ReadAsync<GrantDetail>(await finance.PostAsJsonAsync("/api/grants", Stock(null, null)), HttpStatusCode.Created);
        Assert.Null(await RefOfAsync(finance, fresh.Grant.Id));
        var noted = OldRef();
        var withRef = await ReadAsync<GrantDetail>(await finance.PostAsJsonAsync("/api/grants", Stock(noted, "2026-11-16")), HttpStatusCode.Created);
        Assert.Equal(noted, await RefOfAsync(finance, withRef.Grant.Id));

        // The form asks for the reference by the day the books opened: whoever enters grants is told it, nobody else.
        var seller = await factory.NewUserAsync("Staff", position: "SalesManager");
        Assert.Equal(new DateOnly(2026, 11, 16), (await ReadAsync<GrantsView>(await finance.GetAsync("/api/grants"))).BooksOpenedOn);
        Assert.Null((await ReadAsync<GrantsView>(await seller.GetAsync("/api/grants"))).BooksOpenedOn);
    }

    [Fact]
    public async Task No_reservation_without_payment_and_no_purchase_for_stock()
    {
        var ceo = await factory.AdminAsync();
        var finance = await factory.NewUserAsync("Staff", position: "FinanceOfficer");
        var seller = await factory.NewUserAsync("Staff", position: "SalesManager");
        var universityId = await ProgramsTests.UniversityAsync(ceo);
        var partner = await ReadAsync<PartnerDetail>(await ceo.PostAsJsonAsync("/api/partners", new { kind = "University", universityId }),
            HttpStatusCode.Created);
        var agentId = await AgentAsync(ceo);

        object Purchase(object? sale) => new
        {
            source = "Purchased",
            universityId,
            currency = "USD",
            nominalValue = 5000,
            partnerId = partner.Id,
            cashCost = 1000,
            sale,
        };

        // R06-01: no purchase for stock.
        var forStock = await ceo.PostAsJsonAsync("/api/grants", Purchase(null));
        Assert.Equal(HttpStatusCode.BadRequest, forStock.StatusCode);
        Assert.Contains("\"sale\"", await forStock.Content.ReadAsStringAsync());

        // A credit sale to an agent needs its document; anyone else pays on the spot.
        var noDocument = await ceo.PostAsJsonAsync("/api/grants", Purchase(new { kind = "Deferred", buyer = "Agent", buyerId = agentId, price = 1300, directCosts = 0 }));
        Assert.Equal(HttpStatusCode.BadRequest, noDocument.StatusCode);
        var bought = await ReadAsync<GrantDetail>(await ceo.PostAsJsonAsync("/api/grants", Purchase(new
        {
            kind = "Deferred",
            buyer = "Agent",
            buyerId = agentId,
            price = 1300,
            directCosts = 0,
            documentRef = "تعهد الوكيل 14",
            dueOn = "2026-12-31",
        })), HttpStatusCode.Created);
        Assert.Equal((1000m, GrantStatus.Sold, 300m), (bought.Grant.Valuation!.Value, bought.Grant.Status, bought.Grant.Sale!.Result));
        // Its cost is owed to the partner; the agent owes the price.
        var owedByAgent = await ObligationAsync(ceo, bought.Grant.Sale.ObligationId!.Value);
        Assert.Equal((ObligationDirection.OwedToUs, PartyKind.Agent, 1300m), (owedByAgent.Direction, owedByAgent.PartyKind, owedByAgent.Balance));
        var owed = await ReadAsync<ObligationsView>(await ceo.GetAsync($"/api/treasury/obligations?partyKind=Partner&partyId={partner.Id}"));
        Assert.Contains(owed.Items, o => o.Direction == ObligationDirection.OwedByUs && o.Amount == 1000 && o.Reason.Contains($"G-{bought.Grant.Number}"));

        // A student pays on the spot: no reservation without a receipt.
        var grant = (await GrantAsync(finance, universityId)).Grant;
        await ReadAsync<GrantDetail>(await ceo.PostAsJsonAsync($"/api/grants/{grant.Id}/value", new { valuation = 1600 }));
        var other = new { kind = "Paid", buyer = "Other", buyerName = "أهل الطالب", price = 1900, directCosts = 50 };
        var unpaid = await seller.PostAsJsonAsync($"/api/grants/{grant.Id}/sell", other);
        Assert.Equal(HttpStatusCode.BadRequest, unpaid.StatusCode);
        Assert.Contains("movementId", await unpaid.Content.ReadAsStringAsync());
        var onCredit = await seller.PostAsJsonAsync($"/api/grants/{grant.Id}/sell", new { kind = "Deferred", buyer = "Other", buyerName = "x", price = 1900, directCosts = 0, documentRef = "y" });
        Assert.Equal(HttpStatusCode.BadRequest, onCredit.StatusCode);

        // A receipt short of the price can't pay it.
        var small = await ReceiptAsync(ceo, 1000);
        Assert.Equal("exceeds_balance", await CodeAsync(await seller.PostAsJsonAsync($"/api/grants/{grant.Id}/sell", new
        {
            other.kind, other.buyer, other.buyerName, other.price, other.directCosts, movementId = small,
        })));
        var receipt = await ReceiptAsync(ceo, 2000);
        Assert.Contains(await ReadAsync<List<GrantReceiptOption>>(await seller.GetAsync("/api/grants/receipts?currency=USD")), r => r.Id == receipt && r.Free == 2000);
        var paid = await ReadAsync<GrantDetail>(await seller.PostAsJsonAsync($"/api/grants/{grant.Id}/sell", new
        {
            other.kind, other.buyer, other.buyerName, other.price, other.directCosts, movementId = receipt,
        }));
        // 1900 − 1600 − 50 = 250, and the buyer owes nothing.
        Assert.Equal((250m, 0m), (paid.Grant.Sale!.Result, paid.Grant.Sale.Owed!.Value));
        Assert.DoesNotContain(await ReadAsync<List<GrantReceiptOption>>(await seller.GetAsync("/api/grants/receipts?currency=USD")),
            r => r.Id == receipt && r.Free == 2000);
    }

    [Fact]
    public async Task A_commission_paid_in_grants_enters_the_stock_at_what_was_collected()
    {
        // R05-03 and R06: 700 collected as a grant; sold later at 900, the grant result is 200, the commission isn't counted again.
        var ceo = await factory.AdminAsync();
        var finance = await factory.NewUserAsync("Staff", position: "FinanceOfficer");
        var admissions = await factory.NewUserAsync("Staff", position: "AdmissionsOfficer");
        var universityId = await ProgramsTests.UniversityAsync(ceo);
        var partner = await InForceAsync(ceo, new { kind = "University", universityId }, Terms(15));
        var application = await ApplicationAsync(admissions, universityId, catalog: ceo);
        await ReadAsync<ApplicationDetail>(await ceo.PutAsJsonAsync(
            $"/api/applications/{application.Application.Id}/route", new { agreementId = partner.Versions[0].Id }));
        var row = (await finance.GetFromJsonAsync<CommissionsPage>($"/api/commissions?all=true&search={application.Application.Code}", Json))!
            .Items.Single();
        var url = $"/api/commissions/{row.Id}";
        await TestMoney.ProveAsync(finance, $"{url}", "PaymentProof", "EnrollmentConfirmed");
        await ReadAsync<CommissionDetail>(await ceo.PostAsJsonAsync($"{url}/confirm", new { }));
        await ReadAsync<CommissionDetail>(await finance.PostAsync($"{url}/collections", TestMoney.Form(
            ("kind", "Scholarships"), ("amount", 700), ("note", "منحة 50%"), ("grantNominalValue", 2500), ("grantValidUntil", "2027-08-31"))));

        var stock = await ReadAsync<GrantsView>(await finance.GetAsync($"/api/grants?universityId={universityId}"));
        var grant = Assert.Single(stock.Rows);
        Assert.Equal((GrantSource.CommissionInKind, 700m, 2500m, partner.Id), (grant.Source, grant.Valuation!.Value, grant.NominalValue, grant.PartnerId!.Value));
        // Its capital is what was collected: the CEO can't revalue it.
        Assert.Equal(HttpStatusCode.BadRequest, (await ceo.PostAsJsonAsync($"/api/grants/{grant.Id}/value", new { valuation = 900 })).StatusCode);
        // And it isn't entered by hand.
        Assert.Equal(HttpStatusCode.BadRequest, (await finance.PostAsJsonAsync("/api/grants", new
        {
            source = "CommissionInKind", universityId, currency = "USD", nominalValue = 2500, cashCost = 0,
        })).StatusCode);

        // Swapped for another grant: the old one stops and the new one carries the capital; it's sold once.
        var swapped = await ReadAsync<GrantDetail>(await finance.PostAsJsonAsync($"/api/grants/{grant.Id}/swap",
            new { universityId, nominalValue = 3000, note = "بدل منحة الطب" }));
        Assert.Equal((700m, 500m, grant.Number), (swapped.Grant.Valuation!.Value, swapped.SwapDifference!.Value, swapped.Grant.ReplacesNumber!.Value));
        Assert.Equal(GrantStatus.Replaced, (await ReadAsync<GrantDetail>(await finance.GetAsync($"/api/grants/{grant.Id}"))).Grant.Status);

        var receipt = await ReceiptAsync(ceo, 900);
        var sold = await ReadAsync<GrantDetail>(await ceo.PostAsJsonAsync($"/api/grants/{swapped.Grant.Id}/sell", new
        {
            kind = "Paid", buyer = "Student", price = 900, directCosts = 0, movementId = receipt,
            application = application.Application.Code,
        }));
        Assert.Equal((200m, application.Application.Code), (sold.Grant.Sale!.Result, sold.Grant.Sale.ApplicationCode));
        var tracked = await ReadAsync<GrantDetail>(await finance.PostAsJsonAsync($"/api/grants/sales/{sold.Grant.Sale.Id}/track",
            new { issuance = "Issued", deliveredOn = "2026-11-16" }));
        Assert.Equal(GrantIssuance.Issued, tracked.Grant.Sale!.Issuance);

        // R06-04: the result shows the 200 under commission-in-kind and the university; the stock no longer holds it.
        var results = await ReadAsync<GrantResultsView>(await ceo.GetAsync("/api/grants/results?from=2026-11-01&to=2026-11-30"));
        Assert.Contains(results.BySource, l => l.Key == nameof(GrantSource.CommissionInKind) && l.Result >= 200);
        var byUniversity = Assert.Single(results.ByUniversity, l => l.Key == sold.Grant.University);
        Assert.Equal((1, 900m, 700m, 200m), (byUniversity.Sales, byUniversity.Revenue, byUniversity.Capital, byUniversity.Net));
    }

    [Fact]
    public async Task Unsold_stock_shows_its_market_difference_apart_from_realised_profit()
    {
        var ceo = await factory.AdminAsync();
        var finance = await factory.NewUserAsync("Staff", position: "FinanceOfficer");
        var universityId = await ProgramsTests.UniversityAsync(ceo);
        var grant = (await GrantAsync(finance, universityId)).Grant;
        await ReadAsync<GrantDetail>(await ceo.PostAsJsonAsync($"/api/grants/{grant.Id}/value", new { valuation = 1600 }));
        var priced = await ReadAsync<GrantDetail>(await finance.PostAsJsonAsync($"/api/grants/{grant.Id}/market-price", new { price = 1750 }));
        Assert.Equal(150m, priced.Grant.ExpectedDifference);

        var results = await ReadAsync<GrantResultsView>(await ceo.GetAsync("/api/grants/results?from=2026-11-01&to=2026-11-30"));
        Assert.DoesNotContain(results.ByUniversity, l => l.Key == priced.Grant.University);
        Assert.Contains(results.Stock, s => s.Currency == Currency.USD && s.ExpectedDifference >= 150);

        // Written off, its capital is a loss in the result.
        var withdrawn = await ReadAsync<GrantDetail>(await finance.PostAsJsonAsync($"/api/grants/{grant.Id}/withdraw",
            new { reason = "ReturnedToSource", note = "أعيدت للجامعة" }));
        Assert.Equal(GrantStatus.Withdrawn, withdrawn.Grant.Status);
        results = await ReadAsync<GrantResultsView>(await ceo.GetAsync("/api/grants/results?from=2026-11-01&to=2026-11-30"));
        var line = Assert.Single(results.ByUniversity, l => l.Key == priced.Grant.University);
        Assert.Equal((1, 1600m, -1600m), (line.Withdrawn, line.WithdrawnLoss, line.Net));
    }

    [Fact]
    public async Task A_grant_names_its_agreement_its_terms_are_corrected_and_its_attempts_are_tracked()
    {
        var ceo = await factory.AdminAsync();
        var finance = await factory.NewUserAsync("Staff", position: "FinanceOfficer");
        var universityId = await ProgramsTests.UniversityAsync(ceo);
        var partner = await InForceAsync(ceo, new { kind = "University", universityId }, Terms(15));
        var other = await InForceAsync(ceo, new { kind = "University", universityId = await ProgramsTests.UniversityAsync(ceo) }, Terms(15));
        var agreementId = partner.Versions[0].Id;

        // R06-01: the agreements offered are those that cover the university.
        var origins = (await finance.GetFromJsonAsync<List<GrantOrigin>>($"/api/grants/origins?universityId={universityId}", Json))!;
        Assert.Equal(agreementId, Assert.Single(origins.Single(o => o.Id == partner.Id).Agreements).Id);
        Assert.Empty(origins.Single(o => o.Id == other.Id).Agreements);
        object New(Guid partnerId, Guid agreement) => new
        {
            source = "Target", universityId, currency = "USD", nominalValue = 4000, cashCost = 0, partnerId, agreementId = agreement, allowedAttempts = 1,
            legacyRef = OldRef(),
        };
        foreach (var wrong in new[] { New(partner.Id, other.Versions[0].Id), New(other.Id, other.Versions[0].Id) })
        {
            var refused = await finance.PostAsJsonAsync("/api/grants", wrong);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Contains("\"agreementId\"", await refused.Content.ReadAsStringAsync());
        }

        var grant = await ReadAsync<GrantDetail>(await finance.PostAsJsonAsync("/api/grants", New(partner.Id, agreementId)), HttpStatusCode.Created);
        Assert.Equal((agreementId, 1), (grant.Agreement!.Id, grant.AllowedAttempts!.Value));
        var url = $"/api/grants/{grant.Grant.Id}";

        // R06-03: tried only once sold, one at a time, and no more than the agreement allows.
        var application = (await ApplicationAsync(ceo, universityId)).Application.Code;
        var attempt = new { application };
        Assert.Contains("\"attempt\"", await (await finance.PostAsJsonAsync($"{url}/attempts", attempt)).Content.ReadAsStringAsync());
        await ReadAsync<GrantDetail>(await ceo.PostAsJsonAsync($"{url}/value", new { valuation = 1600 }));
        await ReadAsync<GrantDetail>(await ceo.PostAsJsonAsync($"{url}/sell", new
        {
            kind = "Deferred", buyer = "Agent", buyerId = await AgentAsync(ceo), price = 1900, directCosts = 0, documentRef = "تعهد 3",
        }));
        Assert.Contains("\"application\"", await (await finance.PostAsJsonAsync($"{url}/attempts", new { application = "EVER-0" })).Content.ReadAsStringAsync());
        var tried = Assert.Single((await ReadAsync<GrantDetail>(await finance.PostAsJsonAsync($"{url}/attempts", attempt))).Attempts);
        Assert.Equal((GrantAttemptOutcome.Waiting, application), (tried.Outcome, tried.ApplicationCode));
        Assert.Contains("\"note\"", await (await finance.PostAsJsonAsync($"/api/grants/attempts/{tried.Id}/answer", new { accepted = false })).Content.ReadAsStringAsync());
        var answered = await ReadAsync<GrantDetail>(await finance.PostAsJsonAsync($"/api/grants/attempts/{tried.Id}/answer", new { accepted = false, note = "العدد كامل" }));
        Assert.Equal((1, GrantIssuance.NotIssued), (answered.AttemptsUsed, answered.Grant.Sale!.Issuance));
        Assert.Equal(HttpStatusCode.Conflict, (await finance.DeleteAsync($"/api/grants/attempts/{tried.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await finance.PostAsJsonAsync($"{url}/attempts", attempt)).StatusCode);

        // The university allows two after all, and the reference and the language were missing.
        object NewTerms(Guid partnerId, int allowed) => new
        {
            partnerId, agreementId, allowedAttempts = allowed, faculties = "Engineering", exceptions = "Medicine", language = "English", validUntil = "2027-08-01", sourceReference = "كتاب 12",
        };
        Assert.Equal(HttpStatusCode.BadRequest, (await finance.PutAsJsonAsync($"{url}/terms", NewTerms(other.Id, 2))).StatusCode);
        Assert.Contains("\"allowedAttempts\"", await (await finance.PutAsJsonAsync($"{url}/terms", NewTerms(partner.Id, 0))).Content.ReadAsStringAsync());
        var corrected = await ReadAsync<GrantDetail>(await finance.PutAsJsonAsync($"{url}/terms", NewTerms(partner.Id, 2)));
        Assert.Equal((2, "كتاب 12", "Medicine"), (corrected.AllowedAttempts!.Value, corrected.SourceReference, corrected.Exceptions));

        var second = (await ReadAsync<GrantDetail>(await finance.PostAsJsonAsync($"{url}/attempts", attempt))).Attempts[0];
        var issued = await ReadAsync<GrantDetail>(await finance.PostAsJsonAsync($"/api/grants/attempts/{second.Id}/answer", new { accepted = true }));
        Assert.Equal((GrantIssuance.Issued, application), (issued.Grant.Sale!.Issuance, issued.Grant.Sale.ApplicationCode));

        // Selling doesn't include any of it.
        var seller = await factory.NewUserAsync("Staff", position: "SalesManager");
        Assert.Equal(HttpStatusCode.Forbidden, (await seller.GetAsync("/api/grants/origins")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await seller.PutAsJsonAsync($"{url}/terms", NewTerms(partner.Id, 2))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await seller.PostAsJsonAsync($"{url}/attempts", attempt)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await seller.PostAsJsonAsync($"/api/grants/attempts/{second.Id}/answer", new { accepted = true })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await seller.DeleteAsync($"/api/grants/attempts/{second.Id}")).StatusCode);
    }

    [Fact]
    public async Task A_market_manager_learns_nothing_of_another_markets_agent_through_grants()
    {
        var ceo = await factory.AdminAsync();
        var manager = await factory.NewUserAsync("Staff", position: "MarketManager");
        var own = await AgentAsync(ceo);
        var iranian = await AgentAsync(ceo, Everest.Domain.Agents.Market.IranianId);
        var founders = await AgentAsync(ceo, Everest.Domain.Agents.Market.FounderId);
        var universityId = await ProgramsTests.UniversityAsync(ceo);

        // What the company owes an agent is their account: only for those who see the agent in full (R03-02).
        var owedOwn = await OweAgentAsync(ceo, own, 2000);
        var owedIranian = await OweAgentAsync(ceo, iranian, 2000);
        await OweAgentAsync(ceo, founders, 2000);
        var offsets = await ReadAsync<List<GrantOffsetOption>>(await manager.GetAsync($"/api/grants/offsets?agentId={own}&currency=USD"));
        Assert.Equal(owedOwn.Id, Assert.Single(offsets).Id);
        foreach (var agentId in new[] { iranian, founders })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await manager.GetAsync($"/api/grants/offsets?agentId={agentId}&currency=USD")).StatusCode);
        }

        async Task<GrantRow> SoldToAsync(Guid agentId, Guid offsetId)
        {
            var grant = (await GrantAsync(ceo, universityId)).Grant;
            await ReadAsync<GrantDetail>(await ceo.PostAsJsonAsync($"/api/grants/{grant.Id}/value", new { valuation = 1600 }));
            return (await ReadAsync<GrantDetail>(await ceo.PostAsJsonAsync($"/api/grants/{grant.Id}/sell", new
            {
                kind = "Offset", buyer = "Agent", buyerId = agentId, price = 1900, directCosts = 0, offsetObligationId = offsetId,
            }))).Grant;
        }

        var ownGrant = await SoldToAsync(own, owedOwn.Id);
        var otherGrant = await SoldToAsync(iranian, owedIranian.Id);

        // The stock and its result are the company's, so the sale shows; who bought it and what they owe don't.
        var list = (await ReadAsync<GrantsView>(await manager.GetAsync("/api/grants"))).Rows;
        var shown = list.Single(g => g.Id == ownGrant.Id).Sale!;
        Assert.Equal((own, ownGrant.Sale!.BuyerName, ownGrant.Sale.ObligationId), (shown.BuyerId, shown.BuyerName, shown.ObligationId));
        Assert.Equal(0m, shown.Received);
        var hidden = list.Single(g => g.Id == otherGrant.Id).Sale!;
        Assert.Equal((1900m, 300m), (hidden.Price, hidden.Result));
        Assert.Null(hidden.BuyerId);
        Assert.Equal("", hidden.BuyerName);
        Assert.Null(hidden.ObligationId);
        Assert.Null(hidden.Owed);
        Assert.Null(hidden.Received);
        var detail = (await ReadAsync<GrantDetail>(await manager.GetAsync($"/api/grants/{otherGrant.Id}"))).Sales.Single();
        Assert.Null(detail.BuyerId);
        Assert.Equal("", detail.BuyerName);

        // The management sees every market.
        var full = (await ReadAsync<GrantDetail>(await ceo.GetAsync($"/api/grants/{otherGrant.Id}"))).Grant.Sale!;
        Assert.Equal((iranian, otherGrant.Sale!.ObligationId), (full.BuyerId, full.ObligationId));
    }

    [Fact]
    public async Task Others_see_no_grants()
    {
        var admissions = await factory.NewUserAsync("Staff", position: "AdmissionsOfficer");
        Assert.Equal(HttpStatusCode.Forbidden, (await admissions.GetAsync("/api/grants")).StatusCode);
        var sales = await factory.NewUserAsync("Staff", position: "SalesConsultant");
        Assert.Equal(HttpStatusCode.Forbidden, (await sales.GetAsync("/api/grants/results")).StatusCode);
    }
}
