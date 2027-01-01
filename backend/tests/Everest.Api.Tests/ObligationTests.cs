using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Everest.Api.Reports;
using Everest.Api.Treasury;
using Everest.Domain.Agents;
using Everest.Domain.Partners;
using Everest.Domain.Treasury;
using Everest.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Everest.Api.Tests.PartnersTests;

namespace Everest.Api.Tests;

/// <summary>Obligations, advances and allocations (owner spec R07-03, R07-04).</summary>
[Collection(ApiCollection.Name)]
public class ObligationTests(ApiFactory factory)
{
    private const string Today = "2026-11-16";

    internal static async Task<Guid> IdOfAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<Everest.Api.Auth.CurrentUser>("/api/auth/me", Json))!.Id;

    private Task<HttpClient> FinanceAsync() => factory.NewUserAsync("Staff", position: "FinanceOfficer");

    private async Task<(Guid Agent, Guid Partner)> PartiesAsync() =>
        await factory.WithServicesAsync(async services =>
        {
            var db = services.GetRequiredService<EverestDbContext>();
            var suffix = Guid.NewGuid().ToString("N")[..8];
            var agent = new Agent($"وكيل {suffix}", "Turkey", "Istanbul", "+90 500 000 00 00");
            agent.MoveTo(await db.ArabMarketAsync());
            var partner = Partner.Company($"Partner {suffix}", "Turkey");
            db.AddRange(agent, partner);
            await db.SaveChangesAsync();
            return (agent.Id, partner.Id);
        });

    private static async Task<ObligationRow> OweAsync(
        HttpClient client, string direction, decimal amount, string partyKind, Guid? partyId, string kind = "Debt", string? partyName = null,
        Guid? origin = null, string currency = "USD", string? legacyRef = null) =>
        await ReadAsync<ObligationRow>(await client.PostAsJsonAsync("/api/treasury/obligations", new
        {
            kind,
            direction,
            partyKind,
            partyId,
            partyName,
            amount,
            currency,
            openedOn = Today,
            dueOn = "2026-12-01",
            reason = "made up for the test",
            legacyRef,
            originMovementId = origin,
            // Whatever the company owes is booked as spending.
            costCentreId = direction == "OwedByUs" && kind == "Debt" ? await TestMoney.GeneralCentreAsync(client) : (Guid?)null,
            spendingClass = direction == "OwedByUs" && kind == "Debt" ? "Variable" : null,
        }), HttpStatusCode.Created);

    internal static MultipartFormDataContent Allocate(Guid target, decimal amount, Guid? movement = null, Guid? source = null, bool file = false)
    {
        var form = new MultipartFormDataContent
        {
            { new StringContent(target.ToString()), "targetId" },
            { new StringContent(amount.ToString(CultureInfo.InvariantCulture)), "amount" },
        };
        if (movement is not null)
        {
            form.Add(new StringContent(movement.ToString()!), "movementId");
        }

        if (source is not null)
        {
            form.Add(new StringContent(source.ToString()!), "sourceId");
        }

        if (file)
        {
            var pdf = new ByteArrayContent("%PDF-1.4 authorization"u8.ToArray());
            pdf.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
            form.Add(pdf, "file", "authorization.pdf");
        }

        return form;
    }

    private static async Task<ObligationView> ViewAsync(HttpClient client, Guid id) =>
        await ReadAsync<ObligationView>(await client.GetAsync($"/api/treasury/obligations/{id}"));

    internal static async Task<MovementRow> MoveAsync(
        HttpClient client, string kind, Guid location, decimal amount, params (string Name, object? Value)[] more)
    {
        var form = TestMoney.Form([
            ("kind", kind), ("amount", amount), (kind == "Payment" ? "fromId" : "toId", location), ("exceptionReason", "Receipt to follow"), .. more]);
        return await ReadAsync<MovementRow>(await client.PostAsync("/api/treasury/movements", form), HttpStatusCode.Created);
    }

    internal static async Task<LocationRow> SafeAsync(HttpClient ceo, Guid holder, decimal opening) =>
        await ReadAsync<LocationRow>(await ceo.PostAsJsonAsync("/api/treasury/locations", new
        {
            name = $"Safe {Guid.NewGuid():N}"[..30],
            kind = "Safe",
            currency = "USD",
            holderId = holder,
            openingBalance = opening,
            openedOn = Today,
        }), HttpStatusCode.Created);

    private static async Task<decimal> BalanceAsync(HttpClient client, Guid location) =>
        (await ReadAsync<LocationView>(await client.GetAsync($"/api/treasury/locations/{location}"))).Location.Balance;

    [Fact]
    public async Task An_advance_paid_out_is_allocated_only_up_to_what_is_left_and_never_paid_twice()
    {
        var ceo = await factory.AdminAsync();
        var finance = await FinanceAsync();
        var (agent, _) = await PartiesAsync();
        var safe = await SafeAsync(ceo, await IdOfAsync(finance), 30000);

        // The advance leaves the safe once, as a payment, and opens what the agent owes back. The CEO opens it (R05-01).
        var payment = await MoveAsync(ceo, "Payment", safe.Id, 20000, ("advanceTo", "Agent"), ("advancePartyId", agent), ("advanceDueOn", "2026-12-01"));
        var advance = (await ReadAsync<ObligationsView>(await finance.GetAsync($"/api/treasury/obligations?partyKind=Agent&partyId={agent}"))).Items.Single();
        Assert.Equal(PartyKind.Agent, advance.PartyKind);
        Assert.Equal(CashMovementKind.Payment, advance.OriginKind);
        Assert.Equal(10000m, await BalanceAsync(finance, safe.Id));
        // The same payment can't open a second advance.
        Assert.Equal("exceeds", await CodeAsync(await ceo.PostAsJsonAsync("/api/treasury/obligations", new
        {
            kind = "Advance", direction = "OwedToUs", partyKind = "Agent", partyId = agent, amount = 1, currency = "USD", reason = "again",
            originMovementId = payment.Id,
        })));

        // R07-04: 1500, 2000 and 1000 of it set against what the company owes the agent leave 15500.
        foreach (var part in new[] { 1500m, 2000m, 1000m })
        {
            var owed = await OweAsync(finance, "OwedByUs", part, "Agent", agent);
            var offset = await ReadAsync<AllocationRow>(await finance.PostAsync("/api/treasury/allocations", Allocate(owed.Id, part, source: advance.Id)),
                HttpStatusCode.Created);
            Assert.Equal(AllocationKind.Offset, offset.Kind);
        }

        var view = await ViewAsync(finance, advance.Id);
        Assert.Equal(15500m, view.Obligation.Balance);
        Assert.Equal(3, view.Allocations.Count);
        // Allocating it paid nothing again.
        Assert.Equal(10000m, await BalanceAsync(finance, safe.Id));

        // More than what's left is refused, with what's left.
        var big = await OweAsync(finance, "OwedByUs", 20000, "Agent", agent);
        var refused = await finance.PostAsync("/api/treasury/allocations", Allocate(big.Id, 16000, source: advance.Id));
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("exceeds", await CodeAsync(refused));
        Assert.Equal(15500m, (await ViewAsync(finance, advance.Id)).Obligation.Balance);
        Assert.Equal(20000m, (await ViewAsync(finance, big.Id)).Obligation.Balance);

        // The payment can't be reversed while it carries the advance.
        var deputy = await factory.NewUserAsync("Admin", position: "Deputy");
        var reverse = await deputy.PostAsJsonAsync($"/api/treasury/movements/{payment.Id}/reverse", new { reason = "mistake" });
        Assert.Equal("allocated", await CodeAsync(reverse));

        // Finance doesn't undo allocations; the deputy does, with a reason.
        var first = view.Allocations.Single(a => a.Amount == 1500);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await finance.PostAsJsonAsync($"/api/treasury/allocations/{first.Id}/reverse", new { reason = "x" })).StatusCode);
        await ReadAsync<AllocationRow>(await deputy.PostAsJsonAsync($"/api/treasury/allocations/{first.Id}/reverse", new { reason = "wrong agent" }));
        Assert.Equal(17000m, (await ViewAsync(finance, advance.Id)).Obligation.Balance);
    }

    [Fact]
    public async Task What_an_agent_will_owe_is_opened_only_by_whoever_approves_payouts()
    {
        var ceo = await factory.AdminAsync();
        var finance = await FinanceAsync();
        var deputy = await factory.NewUserAsync("Admin", position: "Deputy");
        var (agent, partner) = await PartiesAsync();
        var safe = await SafeAsync(ceo, await IdOfAsync(finance), 30000);

        // R05-01: an advance pays the agent ahead of a payout, and no budget stands over it. Finance doesn't open one,
        // and neither does the deputy: it's the CEO's, like the payout it stands for.
        foreach (var client in new[] { finance, deputy })
        {
            var refused = await client.PostAsync("/api/treasury/movements", TestMoney.Form(
                ("kind", "Payment"), ("amount", 500), ("fromId", safe.Id), ("exceptionReason", "Receipt to follow"),
                ("advanceTo", "Agent"), ("advancePartyId", agent), ("advanceDueOn", "2026-12-01")));
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
            Assert.Equal("agent_advance", await CodeAsync(refused));
        }

        Assert.Equal(30000m, await BalanceAsync(finance, safe.Id));

        // Nor what an agent owes entered by hand, a debt or an advance: set against a commission, it would pay it.
        foreach (var kind in new[] { "Debt", "Advance" })
        {
            var refused = await finance.PostAsJsonAsync("/api/treasury/obligations", new
            {
                kind, direction = "OwedToUs", partyKind = "Agent", partyId = agent, amount = 500, currency = "USD", reason = "by hand",
            });
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
            Assert.Equal("agent_advance", await CodeAsync(refused));
        }

        Assert.Empty((await ReadAsync<ObligationsView>(await ceo.GetAsync($"/api/treasury/obligations?partyKind=Agent&partyId={agent}"))).Items);

        // Anyone else's advance stays with finance, and so does what the company owes the agent.
        await MoveAsync(finance, "Payment", safe.Id, 100, ("advanceTo", "Partner"), ("advancePartyId", partner));
        await OweAsync(finance, "OwedToUs", 50, "Partner", partner);
        await OweAsync(finance, "OwedByUs", 70, "Agent", agent);

        // The CEO opens it. The money leaves the safe finance holds, and finance attaches its proof.
        var payment = await MoveAsync(ceo, "Payment", safe.Id, 500, ("advanceTo", "Agent"), ("advancePartyId", agent), ("advanceDueOn", "2026-12-01"));
        Assert.Equal(29400m, await BalanceAsync(finance, safe.Id));
        var advance = (await ReadAsync<ObligationsView>(
            await finance.GetAsync($"/api/treasury/obligations?direction=OwedToUs&partyKind=Agent&partyId={agent}"))).Items.Single();
        Assert.Equal((ObligationKind.Advance, 500m), (advance.Kind, advance.Balance));
        var proved = await ReadAsync<MovementRow>(await finance.PostAsync($"/api/treasury/movements/{payment.Id}/evidence",
            new MultipartFormDataContent().WithPdf()));
        Assert.False(proved.NeedsEvidence);
        await OweAsync(ceo, "OwedToUs", 40, "Agent", agent);
    }

    [Fact]
    public async Task A_two_party_settlement_needs_the_authorization_and_leaves_the_treasury_alone()
    {
        var ceo = await factory.AdminAsync();
        var finance = await FinanceAsync();
        var (agent, partner) = await PartiesAsync();
        var safe = await SafeAsync(ceo, await IdOfAsync(finance), 5000);
        var before = (await ReadAsync<TreasuryOverview>(await ceo.GetAsync("/api/treasury"))).Liquidity.Single(l => l.Currency == Domain.Common.Currency.USD);

        // R07-03: the partner owes the company 15000 and the company owes the agent 15000; the partner pays the agent directly.
        var partnerOwes = await OweAsync(finance, "OwedToUs", 15000, "Partner", partner);
        var weOwe = await OweAsync(finance, "OwedByUs", 15000, "Agent", agent);
        var missing = await finance.PostAsync("/api/treasury/allocations", Allocate(weOwe.Id, 15000, source: partnerOwes.Id));
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);

        var settled = await ReadAsync<AllocationRow>(
            await finance.PostAsync("/api/treasury/allocations", Allocate(weOwe.Id, 15000, source: partnerOwes.Id, file: true)), HttpStatusCode.Created);
        Assert.Equal(AllocationKind.Settlement, settled.Kind);
        Assert.NotNull(settled.AuthorizationFileId);
        Assert.Equal(ObligationStatus.Settled, (await ViewAsync(finance, partnerOwes.Id)).Obligation.Status);
        Assert.Equal(ObligationStatus.Settled, (await ViewAsync(finance, weOwe.Id)).Obligation.Status);

        // No cash moved.
        Assert.Equal(5000m, await BalanceAsync(finance, safe.Id));
        var after = (await ReadAsync<TreasuryOverview>(await ceo.GetAsync("/api/treasury"))).Liquidity.Single(l => l.Currency == Domain.Common.Currency.USD);
        Assert.Equal(before.Available, after.Available);

        // Always an alert, whatever the amount.
        var alerts = await ReadAsync<List<AlertRow>>(await ceo.GetAsync("/api/reports/alerts"));
        Assert.Contains(alerts, a => a.Kind == "TwoPartySettlement" && a.Data["amount"] == "15000" && a.Link == $"/treasury/obligations/{weOwe.Id}");

        // The authorization opens for the treasury only.
        var file = $"/api/files/{settled.AuthorizationFileId}";
        Assert.Equal(HttpStatusCode.OK, (await finance.GetAsync(file)).StatusCode);
        var sales = await factory.NewUserAsync("Staff", position: "SalesConsultant");
        Assert.NotEqual(HttpStatusCode.OK, (await sales.GetAsync(file)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await sales.GetAsync($"/api/treasury/obligations/{weOwe.Id}")).StatusCode);
    }

    [Fact]
    public async Task One_receipt_settles_several_debts_and_no_more_than_it_brought_in()
    {
        var ceo = await factory.AdminAsync();
        var finance = await FinanceAsync();
        var (agent, partner) = await PartiesAsync();
        var safe = await SafeAsync(ceo, await IdOfAsync(finance), 0);

        // Whoever handed it over, the debts are the partner's and someone outside the system's.
        var receipt = await MoveAsync(finance, "Receipt", safe.Id, 1000);
        var first = await OweAsync(finance, "OwedToUs", 600, "Partner", partner);
        var second = await OweAsync(finance, "OwedToUs", 700, "Other", null, partyName: "Ahmad Trading");

        // The obligation lists the receipt as a source, with what's left of it.
        var sources = (await ViewAsync(finance, first.Id)).CashSources;
        Assert.Equal(1000m, sources.Single(s => s.Id == receipt.Id).Left);

        await ReadAsync<AllocationRow>(await finance.PostAsync("/api/treasury/allocations", Allocate(first.Id, 600, movement: receipt.Id)),
            HttpStatusCode.Created);
        Assert.Equal(400m, (await ViewAsync(finance, second.Id)).CashSources.Single(s => s.Id == receipt.Id).Left);
        Assert.Equal("exceeds", await CodeAsync(await finance.PostAsync("/api/treasury/allocations", Allocate(second.Id, 500, movement: receipt.Id))));
        var part = await ReadAsync<AllocationRow>(
            await finance.PostAsync("/api/treasury/allocations", Allocate(second.Id, 400, movement: receipt.Id)), HttpStatusCode.Created);
        Assert.Equal(AllocationKind.Cash, part.Kind);
        Assert.Equal(300m, (await ViewAsync(finance, second.Id)).Obligation.Balance);
        // Fully used: not offered any more.
        Assert.DoesNotContain((await ViewAsync(finance, second.Id)).CashSources, s => s.Id == receipt.Id);

        // Money in doesn't settle what the company owes.
        var weOwe = await OweAsync(finance, "OwedByUs", 50, "Agent", agent);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await finance.PostAsync("/api/treasury/allocations", Allocate(weOwe.Id, 50, movement: receipt.Id))).StatusCode);

        // Lists and totals: only what's still open, per direction.
        var list = await ReadAsync<ObligationsView>(await finance.GetAsync($"/api/treasury/obligations?partyKind=Partner&partyId={partner}"));
        Assert.Empty(list.Items);
        var all = await ReadAsync<ObligationsView>(await finance.GetAsync($"/api/treasury/obligations?partyKind=Partner&partyId={partner}&all=true"));
        Assert.Equal(ObligationStatus.Settled, all.Items.Single().Status);
        var overview = await ReadAsync<TreasuryOverview>(await ceo.GetAsync("/api/treasury"));
        Assert.Contains(overview.Obligations, t => t.Direction == ObligationDirection.OwedToUs && t.Balance >= 300);
    }

    [Fact]
    public async Task Entering_checks_the_party_the_old_reference_and_who_may_cancel()
    {
        var ceo = await factory.AdminAsync();
        var finance = await FinanceAsync();
        var (agent, partner) = await PartiesAsync();

        // An agent is chosen, not typed; the name comes from the record.
        Assert.Equal(HttpStatusCode.BadRequest, (await finance.PostAsJsonAsync("/api/treasury/obligations", new
        {
            kind = "Debt", direction = "OwedByUs", partyKind = "Agent", partyId = Guid.NewGuid(), amount = 10, currency = "USD", reason = "x",
        })).StatusCode);
        // By the whole name: the list stops at 30, and other tests add agents too.
        var agentName = await factory.WithDbAsync(db => db.Agents.Where(a => a.Id == agent).Select(a => a.FullName).SingleAsync());
        var parties = await ReadAsync<List<PartyOption>>(await finance.GetAsync($"/api/treasury/parties?kind=Agent&q={Uri.EscapeDataString(agentName)}"));
        Assert.Contains(parties, p => p.Id == agent);

        // R08-01: an opening balance from the old records comes in once.
        var legacy = $"OLD-{Guid.NewGuid():N}"[..20];
        await OweAsync(finance, "OwedToUs", 100, "Partner", partner, legacyRef: legacy);
        var again = await finance.PostAsJsonAsync("/api/treasury/obligations", new
        {
            kind = "Debt", direction = "OwedToUs", partyKind = "Partner", partyId = partner, amount = 100, currency = "USD", reason = "x", legacyRef = legacy,
        });
        Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);

        // An earlier day needs the deputy or the CEO, like any movement.
        Assert.Equal("backdate_not_allowed", await CodeAsync(await finance.PostAsJsonAsync("/api/treasury/obligations", new
        {
            kind = "Debt", direction = "OwedToUs", partyKind = "Partner", partyId = partner, amount = 10, currency = "USD", reason = "x",
            openedOn = "2026-11-01",
        })));

        // Cancelling: the deputy or the CEO, with a reason, while nothing settled it.
        var typo = await OweAsync(finance, "OwedByUs", 10, "Agent", agent);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await finance.PostAsJsonAsync($"/api/treasury/obligations/{typo.Id}/cancel", new { reason = "typo" })).StatusCode);
        var cancelled = await ReadAsync<ObligationRow>(await ceo.PostAsJsonAsync($"/api/treasury/obligations/{typo.Id}/cancel", new { reason = "typo" }));
        Assert.Equal(ObligationStatus.Cancelled, cancelled.Status);
        Assert.Equal(HttpStatusCode.Conflict,
            (await ceo.PostAsJsonAsync($"/api/treasury/obligations/{typo.Id}/cancel", new { reason = "typo" })).StatusCode);
    }

    [Fact]
    public async Task Only_a_balance_from_before_the_books_opened_comes_in_without_a_cost_centre()
    {
        var ceo = await factory.AdminAsync();
        var finance = await FinanceAsync();
        var deputy = await factory.NewUserAsync("Admin", position: "Deputy");
        // The books open with the first safe or account: in the tests, all of them open on 16 November.
        var safe = await SafeAsync(ceo, await IdOfAsync(finance), 1000);
        static string Ref() => $"OLD-{Guid.NewGuid():N}"[..20];
        object Rent(string? legacyRef, string? openedOn = null, Guid? centre = null) => new
        {
            kind = "Debt", direction = "OwedByUs", partyKind = "Other", partyName = "Landlord", amount = 400, currency = "USD", reason = "Rent",
            legacyRef, openedOn, costCentreId = centre, spendingClass = centre is null ? null : "Fixed",
        };
        async Task NeedsCentreAsync(HttpClient client, object debt)
        {
            var refused = await client.PostAsJsonAsync("/api/treasury/obligations", debt);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Contains("\"costCentreId\"", await refused.Content.ReadAsStringAsync());
        }

        // R08-02: text in "old reference" doesn't make this month's bill an old balance. It's spending, booked to its centre.
        await NeedsCentreAsync(finance, Rent(Ref()));
        await NeedsCentreAsync(deputy, Rent(Ref(), Today));
        // Nor does an earlier day alone.
        await NeedsCentreAsync(deputy, Rent(null, "2026-11-15"));

        // R08-01: an opening balance has its old reference and a day before the books opened. Paying it stays outside
        // this season's budget: the payment says which debt it pays, and is booked to no centre.
        var old = await ReadAsync<ObligationRow>(await deputy.PostAsJsonAsync("/api/treasury/obligations", Rent(Ref(), "2026-11-15")), HttpStatusCode.Created);
        Assert.Equal(((Guid?)null, new DateOnly(2026, 11, 15)), (old.CostCentreId, old.OpenedOn));
        var paid = await MoveAsync(finance, "Payment", safe.Id, 400, ("settlesId", old.Id));
        Assert.Null(paid.CostCentreId);
        Assert.Equal(ObligationStatus.Settled, (await ViewAsync(finance, old.Id)).Obligation.Status);

        // Booked to a centre it's ordinary spending, whatever reference it carries.
        var centre = await TestMoney.GeneralCentreAsync(finance);
        var booked = await ReadAsync<ObligationRow>(await finance.PostAsJsonAsync("/api/treasury/obligations", Rent(Ref(), null, centre)), HttpStatusCode.Created);
        Assert.Equal(centre, booked.CostCentreId);
    }

    [Fact]
    public async Task Approved_personal_funding_is_owed_back_to_the_employee()
    {
        var ceo = await factory.AdminAsync();
        var custodian = await factory.NewUserAsync("Staff", position: "SalesConsultant");
        var custodianId = await IdOfAsync(custodian);
        var custody = await ReadAsync<LocationRow>(await ceo.PostAsJsonAsync("/api/treasury/locations", new
        {
            name = $"Custody {Guid.NewGuid():N}"[..30],
            kind = "Custody",
            currency = "USD",
            holderId = custodianId,
            openingBalance = 0,
        }), HttpStatusCode.Created);
        var form = new MultipartFormDataContent
        {
            { new StringContent("PersonalFunding"), "kind" },
            { new StringContent("250"), "amount" },
            { new StringContent(custody.Id.ToString()), "toId" },
            { new StringContent("paid the courier myself"), "exceptionReason" },
        };
        var funding = await ReadAsync<MovementRow>(await custodian.PostAsync("/api/treasury/movements", form), HttpStatusCode.Created);
        await ReadAsync<MovementRow>(await ceo.PostAsync($"/api/treasury/movements/{funding.Id}/approve", null));

        var owed = await ReadAsync<ObligationsView>(await ceo.GetAsync($"/api/treasury/obligations?partyKind=Employee&partyId={custodianId}"));
        var debt = owed.Items.Single();
        Assert.Equal((ObligationDirection.OwedByUs, 250m, CashMovementKind.PersonalFunding), (debt.Direction, debt.Balance, debt.OriginKind));
    }
}
