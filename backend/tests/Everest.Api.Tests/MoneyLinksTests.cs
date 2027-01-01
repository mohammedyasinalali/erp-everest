using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Everest.Api.Agents;
using Everest.Api.Applications;
using Everest.Api.Commissions;
using Everest.Api.Grants;
using Everest.Api.Students;
using Everest.Api.StudentServices;
using Everest.Api.Treasury;
using Everest.Domain.Common;
using Everest.Domain.Partners;
using Everest.Domain.Students;
using Everest.Domain.Treasury;
using static Everest.Api.Tests.PartnersTests;
using static Everest.Api.Tests.TestMoney;

namespace Everest.Api.Tests;

/// <summary>
/// Commissions, advances and spending are tied to the money that moved, so nothing is counted or paid twice
/// (owner spec R02-04, R04-02, R05-02, R05-03, R06-02, R07-04, R08-02).
/// </summary>
[Collection(ApiCollection.Name)]
public class MoneyLinksTests(ApiFactory factory)
{
    private Task<HttpClient> FinanceAsync() => factory.NewUserAsync("Staff", position: "FinanceOfficer");

    private Task<HttpClient> DeputyAsync() => factory.NewUserAsync("Admin", position: "Deputy");

    private static object Terms(string @base, decimal rate) => new
    {
        effectiveFrom = "2027-01-01",
        effectiveBasis = "ApplicationDate",
        currency = "USD",
        @base,
        rateKind = "Percent",
        rate,
        discounts = Array.Empty<object>(),
        conditions = new[] { "PaymentProof" },
        collection = "Cash",
        universityIds = Array.Empty<Guid>(),
    };

    /// <summary>A registration made through an application, its route chosen when there are terms.</summary>
    private async Task<(ApplicationDetail Application, Guid EnrollmentId)> RegisteredAsync(HttpClient ceo, decimal fee, object? terms, Guid? agentId = null)
    {
        var universityId = await ProgramsTests.UniversityAsync(ceo);
        var application = await ApplicationAsync(ceo, universityId, fee, agentId: agentId);
        var url = $"/api/applications/{application.Application.Id}";
        if (terms is not null)
        {
            var partner = await InForceAsync(ceo, new { kind = "University", universityId }, terms);
            await ReadAsync<ApplicationDetail>(await ceo.PutAsJsonAsync($"{url}/route", new { agreementId = partner.Versions[0].Id }));
        }

        await ReadAsync<ApplicationDetail>(await ceo.PostAsync($"{url}/stage", SalesTests.Letter("PreliminaryAcceptance")));
        var registered = await ReadAsync<ApplicationDetail>(await ceo.PostAsync($"{url}/stage", SalesTests.Letter("FinalAcceptance")));
        return (registered, registered.EnrollmentId!.Value);
    }

    private static async Task<string> CommissionUrlAsync(HttpClient client, ApplicationDetail application) =>
        $"/api/commissions/{(await client.GetFromJsonAsync<CommissionsPage>(
            $"/api/commissions?all=true&search={application.Application.Code}", Json))!.Items.Single().Id}";

    private static async Task<Guid> InstallmentAsync(HttpClient ceo, Guid enrollmentId, decimal amount, string dueOn = "2026-12-01") =>
        (await ReadAsync<EnrollmentView>(await ceo.PostAsJsonAsync($"/api/enrollments/{enrollmentId}/installments",
            new { amount, currency = "USD", dueOn }), HttpStatusCode.Created)).Installments.Single(i => i.DueOn == DateOnly.Parse(dueOn)).Id;

    private static async Task PayInstallmentAsync(HttpClient ceo, Guid installmentId, decimal amount) =>
        await ReadAsync<EnrollmentView>(await ceo.PostAsync($"/api/installments/{installmentId}/payment",
            Form(("paidOn", "2026-11-15"), ("amount", amount), ("currency", "USD")).WithPdf()));

    private static async Task<Guid> AgentAsync(HttpClient ceo) =>
        (await ReadAsync<AgentProfile>(await ceo.PostAsJsonAsync("/api/agents",
            new { marketId = Everest.Domain.Agents.Market.ArabId, fullName = $"وكيل {Guid.NewGuid():N}"[..14], country = "Turkey", city = "Istanbul", phone = "+90 1" }), HttpStatusCode.Created)).Id;

    /// <summary>A share the agent is owed now, on a registration entered directly: the CEO enters it and the deputy approves.</summary>
    private async Task<Guid> OwedShareAsync(HttpClient ceo, Guid agentId, decimal amount)
    {
        var student = await ReadAsync<StudentProfile>(
            await ceo.PostAsJsonAsync("/api/students", new { firstName = "طالب", lastName = "الوكيل", passportNumber = TestPapers.NewPassport(), passportCountry = "SY", agentId }), HttpStatusCode.Created);
        var enrollment = await ReadAsync<EnrollmentView>(await ceo.PostAsJsonAsync($"/api/students/{student.Id}/enrollments", new
        {
            universityId = await ProgramsTests.UniversityAsync(ceo),
            enrolledOn = "2026-10-01",
            program = "Medicine",
            installments = Array.Empty<object>(),
        }), HttpStatusCode.Created);
        var url = $"/api/enrollments/{enrollment.Id}/commission";
        await ReadAsync<EnrollmentView>(await ceo.PutAsJsonAsync(url, new { amount = new { amount, currency = "USD" } }));
        await ReadAsync<EnrollmentView>(await (await DeputyAsync()).PostAsync($"{url}/approve", null));
        return enrollment.Id;
    }

    /// <summary>What the company owes the agent, still open.</summary>
    private static async Task<List<ObligationRow>> OwedToAsync(HttpClient client, Guid agentId) =>
        (await ReadAsync<ObligationsView>(
            await client.GetAsync($"/api/treasury/obligations?direction=OwedByUs&partyKind=Agent&partyId={agentId}"))).Items;

    private static async Task<ObligationRow> ObligationAsync(HttpClient client, Guid id) =>
        (await ReadAsync<ObligationView>(await client.GetAsync($"/api/treasury/obligations/{id}"))).Obligation;

    private static async Task<StaffCommissionRow> ShareAsync(HttpClient client, Guid agentId, Guid enrollmentId) =>
        (await ReadAsync<StaffCommissions>(await client.GetAsync($"/api/agents/{agentId}/commissions"))).Rows.Single(r => r.EnrollmentId == enrollmentId);

    private static async Task<decimal> LiquidityAsync(HttpClient ceo) =>
        (await ReadAsync<TreasuryOverview>(await ceo.GetAsync("/api/treasury"))).Liquidity.Where(l => l.Currency == Currency.USD).Sum(l => l.Available);

    // ── R04-02: a commission on the amount paid ──────────────────────────────

    [Fact]
    public async Task A_commission_on_the_amount_paid_follows_what_the_student_paid()
    {
        var ceo = await factory.AdminAsync();
        var (application, enrollmentId) = await RegisteredAsync(ceo, 6000, Terms("AmountPaid", 30));
        var url = await CommissionUrlAsync(ceo, application);

        // Nothing paid yet: the agreement can't tell, and no figure is made up.
        var before = await ReadAsync<CommissionDetail>(await ceo.GetAsync(url));
        Assert.Equal(((decimal?)null, 0m), (before.Calculated, before.Total));

        // The acceptance: a 6000 fee, 3000 of it paid, at 30% of what was paid.
        await PayInstallmentAsync(ceo, await InstallmentAsync(ceo, enrollmentId, 3000, "2026-12-01"), 3000);
        var paid = await ReadAsync<CommissionDetail>(await ceo.GetAsync(url));
        Assert.Equal((900m, 900m), (paid.Calculated!.Value, paid.Entitlement));

        await TestMoney.ProveAsync(ceo, $"{url}", "PaymentProof");
        var confirmed = await ReadAsync<CommissionDetail>(await ceo.PostAsJsonAsync($"{url}/confirm", new { }));
        Assert.Equal(900m, confirmed.ConfirmedAmount);

        // The student pays the rest: what was confirmed stays until the deputy confirms again.
        await PayInstallmentAsync(ceo, await InstallmentAsync(ceo, enrollmentId, 3000, "2027-02-01"), 3000);
        var more = await ReadAsync<CommissionDetail>(await ceo.GetAsync(url));
        Assert.Equal((1800m, 900m), (more.Calculated!.Value, more.ConfirmedAmount!.Value));
        var waiting = (await ceo.GetFromJsonAsync<CommissionsPage>($"/api/commissions?status=Met&search={application.Application.Code}", Json))!;
        Assert.Single(waiting.Items);

        var again = await ReadAsync<CommissionDetail>(await ceo.PostAsJsonAsync($"{url}/confirm", new { }));
        Assert.Equal((1800m, 1800m), (again.ConfirmedAmount!.Value, again.Outstanding));
        Assert.Empty((await ceo.GetFromJsonAsync<CommissionsPage>($"/api/commissions?status=Met&search={application.Application.Code}", Json))!.Items);
    }

    // ── R05-03: what the partner pays ────────────────────────────────────────

    private async Task<string> ConfirmedAsync(HttpClient ceo, decimal fee, decimal rate)
    {
        var (application, _) = await RegisteredAsync(ceo, fee, Terms("TuitionFee", rate));
        var url = await CommissionUrlAsync(ceo, application);
        await TestMoney.ProveAsync(ceo, $"{url}", "PaymentProof");
        await ReadAsync<CommissionDetail>(await ceo.PostAsJsonAsync($"{url}/confirm", new { }));
        return url;
    }

    [Fact]
    public async Task Cash_from_the_partner_enters_the_treasury_and_a_grant_does_not()
    {
        var ceo = await factory.AdminAsync();
        var finance = await FinanceAsync();
        var url = await ConfirmedAsync(ceo, 10000, 20);
        var safe = await SafeAsync(factory, 0);
        var before = await LiquidityAsync(ceo);

        // The acceptance: 2000 claimed, 800 in cash and 700 in grants. 500 is left and liquidity goes up by 800 alone.
        await ReadAsync<CommissionDetail>(await CollectAsync(finance, url, "Cash", 800, safe));
        var collected = await ReadAsync<CommissionDetail>(await CollectAsync(finance, url, "Scholarships", 700, note: "منحة 50%"));
        Assert.Equal(500m, collected.Outstanding);
        Assert.Equal(800m, await LiquidityAsync(ceo) - before);
        Assert.Equal(800m, await BalanceAsync(finance, safe));

        // Cash with nowhere to go is refused, and so is a grant sent to a safe.
        Assert.Equal(HttpStatusCode.BadRequest, (await CollectAsync(finance, url, "Cash", 100)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await CollectAsync(finance, url, "Scholarships", 100, safe)).StatusCode);
        // Too much is refused, and leaves no receipt behind.
        Assert.Equal(HttpStatusCode.BadRequest, (await CollectAsync(finance, url, "Cash", 600, safe)).StatusCode);
        Assert.Equal(800m, await BalanceAsync(finance, safe));

        // The receipt was a mistake: reversing it makes the amount outstanding again.
        var receipt = (await ReadAsync<LocationView>(await finance.GetAsync($"/api/treasury/locations/{safe}"))).Movements.Single();
        await ReadAsync<MovementRow>(await (await DeputyAsync()).PostAsJsonAsync($"/api/treasury/movements/{receipt.Id}/reverse", new { reason = "Another partner's" }));
        var back = await ReadAsync<CommissionDetail>(await finance.GetAsync(url));
        Assert.Equal((1300m, 700m), (back.Outstanding, back.CollectedTotal));
        Assert.Equal(0m, await BalanceAsync(finance, safe));
    }

    [Fact]
    public async Task A_receipt_already_in_the_treasury_is_used_once()
    {
        var ceo = await factory.AdminAsync();
        var finance = await FinanceAsync();
        var url = await ConfirmedAsync(ceo, 10000, 20);
        var other = await ConfirmedAsync(ceo, 10000, 20);
        var safe = await SafeAsync(factory, 0);
        var receipt = await ReadAsync<MovementRow>(await finance.PostAsync("/api/treasury/movements",
            Form(("kind", "Receipt"), ("toId", safe), ("amount", 1000), ("exceptionReason", "Slip to follow"))), HttpStatusCode.Created);

        // One transfer for two students: 700 and 300, and no more than it brought in.
        await ReadAsync<CommissionDetail>(await CollectAsync(finance, url, "Cash", 700, receipt: receipt.Id));
        Assert.Equal("exceeds", await CodeAsync(await CollectAsync(finance, other, "Cash", 400, receipt: receipt.Id)));
        await ReadAsync<CommissionDetail>(await CollectAsync(finance, other, "Cash", 300, receipt: receipt.Id));
        Assert.Equal(1000m, await BalanceAsync(finance, safe));

        // Whoever can't enter cash can't collect it.
        var admissions = await factory.NewUserAsync("Staff", position: "AdmissionsOfficer");
        Assert.Equal(HttpStatusCode.Forbidden, (await CollectAsync(admissions, url, "Cash", 1, safe)).StatusCode);
    }

    // ── R06-02, R07-04: what the agent is owed ───────────────────────────────

    [Fact]
    public async Task A_grant_set_against_the_agents_share_is_never_paid_as_well()
    {
        var ceo = await factory.AdminAsync();
        var finance = await FinanceAsync();
        var agentId = await AgentAsync(ceo);
        var enrollmentId = await OwedShareAsync(ceo, agentId, 1000);
        var safe = await SafeAsync(factory, 5000);

        // The approved share is what the company owes the agent.
        var debt = Assert.Single(await OwedToAsync(finance, agentId));
        Assert.Equal((1000m, 1000m), (debt.Amount, debt.Balance));
        Assert.True((await finance.GetFromJsonAsync<JsonElement>($"/api/treasury/obligations/{debt.Id}")).GetProperty("obligation").GetProperty("isCommission").GetBoolean());

        // A grant sold to the agent at 400 against it: no cash moves and 600 is left.
        var universityId = await ProgramsTests.UniversityAsync(ceo);
        var grant = (await ReadAsync<GrantDetail>(await finance.PostAsJsonAsync("/api/grants",
            new { source = "Target", universityId, currency = "USD", nominalValue = 4000, cashCost = 0, legacyRef = GrantsTests.OldRef() }), HttpStatusCode.Created)).Grant;
        await ReadAsync<GrantDetail>(await ceo.PostAsJsonAsync($"/api/grants/{grant.Id}/value", new { valuation = 300 }));
        var liquidity = await LiquidityAsync(ceo);
        var sold = await ReadAsync<GrantDetail>(await ceo.PostAsJsonAsync($"/api/grants/{grant.Id}/sell", new
        {
            kind = "Offset", buyer = "Agent", buyerId = agentId, price = 400, directCosts = 0, offsetObligationId = debt.Id,
        }));
        Assert.Equal(liquidity, await LiquidityAsync(ceo));
        Assert.Equal(600m, (await ObligationAsync(finance, debt.Id)).Balance);

        // Part of it is settled: the share can't be changed under it, nor its debt cancelled or paid around the CEO.
        Assert.Equal(HttpStatusCode.BadRequest, (await ceo.PutAsJsonAsync($"/api/enrollments/{enrollmentId}/commission",
            new { amount = new { amount = 900, currency = "USD" } })).StatusCode);
        Assert.Equal("commission_debt", await CodeAsync(await ceo.PostAsJsonAsync($"/api/treasury/obligations/{debt.Id}/cancel", new { reason = "x" })));
        Assert.Equal("commission_payout", await CodeAsync(await finance.PostAsync("/api/treasury/movements",
            Form(("kind", "Payment"), ("fromId", safe), ("amount", 600), ("settlesId", debt.Id), ("exceptionReason", "x")))));

        // The payout pays the 600 that's left, once, out of the safe the CEO chose.
        var asked = await ReadAsync<PayoutResult>(await finance.PostAsJsonAsync($"/api/agents/{agentId}/commissions/request-payout", new { }));
        Assert.Equal(600m, Assert.Single(asked.Total).Amount);
        var approve = $"/api/agents/{agentId}/commissions/approve-payout";
        Assert.Equal(HttpStatusCode.BadRequest, (await ceo.PostAsJsonAsync(approve, new { })).StatusCode);
        var paid = await ReadAsync<PayoutResult>(await ceo.PostAsJsonAsync(approve, new { from = new[] { new { currency = "USD", locationId = safe } } }));
        Assert.Equal(600m, Assert.Single(paid.Total).Amount);
        Assert.Equal(4400m, await BalanceAsync(finance, safe));
        Assert.Equal(CommissionStatus.Paid, (await ShareAsync(ceo, agentId, enrollmentId)).Status);
        Assert.Empty(await OwedToAsync(finance, agentId));
        Assert.Equal(0, (await ReadAsync<PayoutResult>(await ceo.PostAsJsonAsync(approve, new { }))).Count);
        Assert.Equal(4400m, await BalanceAsync(finance, safe));

        // The sale is cancelled: the 400 is owed again, as a payout to ask for from the start.
        await ReadAsync<GrantDetail>(await finance.PostAsJsonAsync($"/api/grants/sales/{sold.Grant.Sale!.Id}/cancel", new { reason = "Mistake", note = "خطأ" }));
        Assert.Equal(CommissionStatus.Due, (await ShareAsync(ceo, agentId, enrollmentId)).Status);
        Assert.Equal(400m, Assert.Single(await OwedToAsync(finance, agentId)).Balance);
    }

    [Fact]
    public async Task A_payout_says_who_took_the_money_when_it_was_not_the_agent()
    {
        var ceo = await factory.AdminAsync();
        var finance = await FinanceAsync();
        var agentId = await AgentAsync(ceo);
        var safe = await SafeAsync(factory, 5000);
        var approve = $"/api/agents/{agentId}/commissions/approve-payout";
        async Task<HashSet<Guid>> PaymentsAsync() =>
            (await ReadAsync<LocationView>(await finance.GetAsync($"/api/treasury/locations/{safe}"))).Movements.Select(m => m.Id).ToHashSet();
        async Task<MovementRow> PaidAsync(decimal share, string? actualRecipient)
        {
            await OwedShareAsync(ceo, agentId, share);
            await ReadAsync<PayoutResult>(await finance.PostAsJsonAsync($"/api/agents/{agentId}/commissions/request-payout", new { }));
            var before = await PaymentsAsync();
            await ReadAsync<PayoutResult>(
                await ceo.PostAsJsonAsync(approve, new { from = new[] { new { currency = "USD", locationId = safe } }, actualRecipient }));
            return Assert.Single((await ReadAsync<LocationView>(await finance.GetAsync($"/api/treasury/locations/{safe}"))).Movements, m => !before.Contains(m.Id));
        }

        // R07-03: the payout is the agent's. Whoever took it in hand is written when that is someone else.
        await OwedShareAsync(ceo, agentId, 100);
        var agent = Assert.Single(await OwedToAsync(finance, agentId)).PartyName;
        var taken = await PaidAsync(900, "  أخو الوكيل ");
        Assert.Equal((CashMovementKind.Payment, agent, "أخو الوكيل"), (taken.Kind, taken.Counterparty, taken.ActualRecipient));

        // Nothing written: the agent took it, as before.
        var own = await PaidAsync(500, null);
        Assert.Equal((agent, null), (own.Counterparty, own.ActualRecipient));

        // A name too long to keep is refused under its field, and nothing is paid.
        await OwedShareAsync(ceo, agentId, 300);
        await ReadAsync<PayoutResult>(await finance.PostAsJsonAsync($"/api/agents/{agentId}/commissions/request-payout", new { }));
        var count = (await PaymentsAsync()).Count;
        var tooLong = await ceo.PostAsJsonAsync(approve, new { from = new[] { new { currency = "USD", locationId = safe } }, actualRecipient = new string('ن', 201) });
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
        Assert.Contains("ctualRecipient\"", await tooLong.Content.ReadAsStringAsync());
        Assert.Equal(count, (await PaymentsAsync()).Count);
    }

    [Fact]
    public async Task A_cancelled_grant_sale_gives_back_what_was_set_against_it_from_the_commissions_page()
    {
        var ceo = await factory.AdminAsync();
        var finance = await FinanceAsync();
        var agentId = await AgentAsync(ceo);
        var enrollmentId = await OwedShareAsync(ceo, agentId, 1000);
        var debt = Assert.Single(await OwedToAsync(finance, agentId));

        // A grant sold to the agent on credit at 1000, against a document.
        var universityId = await ProgramsTests.UniversityAsync(ceo);
        var grant = (await ReadAsync<GrantDetail>(await finance.PostAsJsonAsync("/api/grants",
            new { source = "Target", universityId, currency = "USD", nominalValue = 4000, cashCost = 0, legacyRef = GrantsTests.OldRef() }), HttpStatusCode.Created)).Grant;
        await ReadAsync<GrantDetail>(await ceo.PostAsJsonAsync($"/api/grants/{grant.Id}/value", new { valuation = 700 }));
        var sale = (await ReadAsync<GrantDetail>(await ceo.PostAsJsonAsync($"/api/grants/{grant.Id}/sell", new
        {
            kind = "Deferred", buyer = "Agent", buyerId = agentId, price = 1000, directCosts = 0, documentRef = "تعهد الوكيل 9",
        }))).Grant.Sale!;
        var receivable = sale.ObligationId!.Value;

        // Later the price is set against the share from the commission's own page in the treasury: there the commission is
        // what is settled and the sale's debt is the other side.
        (await finance.PostAsync("/api/treasury/allocations", ObligationTests.Allocate(debt.Id, 1000, source: receivable))).EnsureSuccessStatusCode();
        Assert.Equal(CommissionStatus.Paid, (await ShareAsync(ceo, agentId, enrollmentId)).Status);
        Assert.Equal(0m, (await ObligationAsync(finance, receivable)).Balance);

        // The sale is cancelled and the grant is back in stock: the share is owed again in full, as a payout to ask for from
        // the start, and the agent owes nothing for the grant.
        var cancelled = await ReadAsync<GrantDetail>(await finance.PostAsJsonAsync($"/api/grants/sales/{sale.Id}/cancel",
            new { reason = "NotAdmitted", note = "لم يُقبل الطالب" }));
        Assert.Equal(Everest.Domain.Grants.GrantStatus.InStock, cancelled.Grant.Status);
        Assert.Equal(1000m, Assert.Single(await OwedToAsync(finance, agentId)).Balance);
        Assert.Equal(CommissionStatus.Due, (await ShareAsync(ceo, agentId, enrollmentId)).Status);
        Assert.Equal(ObligationStatus.Cancelled, (await ObligationAsync(finance, receivable)).Status);
    }

    [Fact]
    public async Task An_advance_to_the_agent_covers_later_commissions_without_paying_again()
    {
        var ceo = await factory.AdminAsync();
        var finance = await FinanceAsync();
        var agentId = await AgentAsync(ceo);
        var safe = await SafeAsync(factory, 30000);

        // The advance leaves the safe once and opens what the agent owes back, in one step. The CEO opens it (R05-01).
        await ReadAsync<MovementRow>(await ceo.PostAsync("/api/treasury/movements", Form(
            ("kind", "Payment"), ("fromId", safe), ("amount", 20000), ("advanceTo", "Agent"), ("advancePartyId", agentId),
            ("description", "سلفة وكيل"), ("exceptionReason", "Slip to follow"))), HttpStatusCode.Created);
        var advance = Assert.Single((await ReadAsync<ObligationsView>(
            await finance.GetAsync($"/api/treasury/obligations?direction=OwedToUs&partyKind=Agent&partyId={agentId}"))).Items);
        Assert.Equal((ObligationKind.Advance, 20000m), (advance.Kind, advance.Balance));

        // R07-04 acceptance: commissions of 1500, 2000 and 1000 set against it leave 15500, and no cash moves. Each one
        // pays a commission, so the CEO sets it, as he approves a payout (R05-01).
        var enrollments = new List<Guid>();
        foreach (var amount in new[] { 1500m, 2000m, 1000m })
        {
            enrollments.Add(await OwedShareAsync(ceo, agentId, amount));
            var debt = (await OwedToAsync(finance, agentId)).Single(o => o.Amount == amount);
            (await ceo.PostAsync("/api/treasury/allocations", ObligationTests.Allocate(debt.Id, amount, source: advance.Id))).EnsureSuccessStatusCode();
        }

        Assert.Equal(15500m, (await ObligationAsync(finance, advance.Id)).Balance);
        Assert.Equal(10000m, await BalanceAsync(finance, safe));

        // Covered in full: paid, with nothing left to ask a payout for.
        foreach (var enrollment in enrollments)
        {
            Assert.Equal(CommissionStatus.Paid, (await ShareAsync(ceo, agentId, enrollment)).Status);
        }

        Assert.Equal(0, (await ReadAsync<PayoutResult>(await finance.PostAsJsonAsync($"/api/agents/{agentId}/commissions/request-payout", new { }))).Count);

        // More than the advance has left is refused.
        await OwedShareAsync(ceo, agentId, 16000);
        var big = Assert.Single(await OwedToAsync(finance, agentId));
        Assert.Equal("exceeds", await CodeAsync(
            await ceo.PostAsync("/api/treasury/allocations", ObligationTests.Allocate(big.Id, 16000, source: advance.Id))));

        // Undone by the deputy: the commission is owed again.
        var first = (await ReadAsync<ObligationView>(await finance.GetAsync($"/api/treasury/obligations/{advance.Id}"))).Allocations.Single(a => a.Amount == 1500);
        await ReadAsync<AllocationRow>(await (await DeputyAsync()).PostAsJsonAsync($"/api/treasury/allocations/{first.Id}/reverse", new { reason = "Wrong one" }));
        Assert.Equal(CommissionStatus.Due, (await ShareAsync(ceo, agentId, enrollments[0])).Status);
    }

    [Fact]
    public async Task A_share_changed_before_anything_was_settled_replaces_what_is_owed()
    {
        var ceo = await factory.AdminAsync();
        var agentId = await AgentAsync(ceo);
        var enrollmentId = await OwedShareAsync(ceo, agentId, 1000);
        var url = $"/api/enrollments/{enrollmentId}/commission";

        await ReadAsync<EnrollmentView>(await ceo.PutAsJsonAsync(url, new { amount = new { amount = 800, currency = "USD" } }));
        Assert.Empty(await OwedToAsync(ceo, agentId));
        await ReadAsync<EnrollmentView>(await (await DeputyAsync()).PostAsync($"{url}/approve", null));
        Assert.Equal(800m, Assert.Single(await OwedToAsync(ceo, agentId)).Balance);

        // Removed with its registration: nothing is owed.
        Assert.Equal(HttpStatusCode.NoContent, (await ceo.DeleteAsync($"/api/enrollments/{enrollmentId}")).StatusCode);
        Assert.Empty(await OwedToAsync(ceo, agentId));
    }

    // ── R05-02: no share without Everest's own commission ────────────────────

    [Fact]
    public async Task A_share_is_not_approved_until_everests_own_commission_is_known()
    {
        var ceo = await factory.AdminAsync();
        var finance = await FinanceAsync();
        var agentId = await AgentAsync(ceo);

        // The route isn't chosen yet: nobody can tell whether 5000 is above what Everest gets.
        var (_, enrollmentId) = await RegisteredAsync(ceo, 6000, null, agentId);
        var url = $"/api/enrollments/{enrollmentId}/commission";
        await ReadAsync<EnrollmentView>(await ceo.PutAsJsonAsync(url, new { amount = new { amount = 5000, currency = "USD" } }));
        Assert.Equal("everest_commission_missing", await CodeAsync(await finance.PostAsync($"{url}/approve", null)));
        Assert.Equal("everest_commission_missing", await CodeAsync(await (await DeputyAsync()).PostAsync($"{url}/approve", null)));

        // A registration entered directly has no commission of Everest's: the deputy decides, not finance.
        var student = await ReadAsync<StudentProfile>(await ceo.PostAsJsonAsync("/api/students", new { firstName = "طالب", lastName = "مباشر", passportNumber = TestPapers.NewPassport(), passportCountry = "SY", agentId }), HttpStatusCode.Created);
        var direct = await ReadAsync<EnrollmentView>(await ceo.PostAsJsonAsync($"/api/students/{student.Id}/enrollments", new
        {
            universityId = await ProgramsTests.UniversityAsync(ceo), enrolledOn = "2026-10-01", program = "Law", installments = Array.Empty<object>(),
        }), HttpStatusCode.Created);
        var share = $"/api/enrollments/{direct.Id}/commission";
        await ReadAsync<EnrollmentView>(await ceo.PutAsJsonAsync(share, new { amount = new { amount = 500, currency = "USD" } }));
        Assert.False((await ShareAsync(finance, agentId, direct.Id)).CanApprove);
        Assert.Equal("deputy_only", await CodeAsync(await finance.PostAsync($"{share}/approve", null)));
        Assert.Equal(CommissionStatus.Due,
            (await ReadAsync<EnrollmentView>(await (await DeputyAsync()).PostAsync($"{share}/approve", null))).Commission!.Status);
    }

    // ── R02-04: the student's advance ────────────────────────────────────────

    [Fact]
    public async Task A_students_advance_goes_out_with_its_payment_and_stays_an_advance()
    {
        var ceo = await factory.AdminAsync();
        var finance = await FinanceAsync();
        var (_, enrollmentId) = await RegisteredAsync(ceo, 6000, null);
        var installmentId = await InstallmentAsync(ceo, enrollmentId, 1500);
        var url = $"/api/installments/{installmentId}/funding";
        var safe = await SafeAsync(factory, 1000);
        object Split(decimal advance, Guid? location = null, Guid? payment = null) => new
        {
            studentShare = 500, cashback = 0, advance, advanceDueOn = "2027-01-15", locationId = location, movementId = payment,
        };

        // The money has to come from somewhere, and from what's there.
        Assert.Equal(HttpStatusCode.BadRequest, (await finance.PutAsJsonAsync(url, Split(300))).StatusCode);
        var empty = await SafeAsync(factory, 100);
        Assert.Equal("insufficient", await CodeAsync(await finance.PutAsJsonAsync(url, Split(300, empty))));

        var split = await ReadAsync<FundingRow>(await finance.PutAsJsonAsync(url, Split(300, safe)));
        Assert.Equal((300m, 700m), (split.AdvanceOwed!.Value, split.UniversityRemaining));
        Assert.Equal(700m, await BalanceAsync(finance, safe));
        var owed = await ObligationAsync(finance, split.AdvanceObligationId!.Value);
        Assert.Equal((ObligationKind.Advance, ObligationDirection.OwedToUs, CashMovementKind.Payment), (owed.Kind, owed.Direction, owed.OriginKind!.Value));

        // Changing the rest of the split pays nothing again.
        await ReadAsync<FundingRow>(await finance.PutAsJsonAsync(url, Split(300)));
        Assert.Equal(700m, await BalanceAsync(finance, safe));

        // Removed and entered again with the payment that already went out: the safe pays once. Removing it cancels
        // the advance the student owes, which is the deputy's or the CEO's.
        Assert.Equal(HttpStatusCode.Forbidden, (await finance.DeleteAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await (await DeputyAsync()).DeleteAsync(url)).StatusCode);
        using var cash = JsonDocument.Parse(await finance.GetStringAsync($"{url}/cash"));
        Assert.Contains(cash.RootElement.GetProperty("payments").EnumerateArray(), p => p.GetProperty("id").GetGuid() == owed.OriginMovementId);
        await ReadAsync<FundingRow>(await finance.PutAsJsonAsync(url, Split(300, payment: owed.OriginMovementId)));
        Assert.Equal(700m, await BalanceAsync(finance, safe));
    }

    // ── R08-02: every payment says what it's for ─────────────────────────────

    [Fact]
    public async Task Spending_is_booked_to_a_cost_centre_or_it_pays_a_debt_or_opens_an_advance()
    {
        var ceo = await factory.AdminAsync();
        var finance = await FinanceAsync();
        var centre = await GeneralCentreAsync(finance);
        var safe = await SafeAsync(factory, 5000);
        Task<HttpResponseMessage> Pay(decimal amount, params (string, object?)[] more) => finance.PostAsync("/api/treasury/movements",
            Form([("kind", "Payment"), ("fromId", safe), ("amount", amount), ("counterparty", "مكتب"), ("exceptionReason", "Invoice to follow"), .. more]));

        Assert.Equal(HttpStatusCode.BadRequest, (await Pay(100)).StatusCode);
        var booked = await ReadAsync<MovementRow>(await Pay(100, ("costCentreId", centre), ("spendingClass", "Variable")), HttpStatusCode.Created);
        Assert.Equal(centre, booked.CostCentreId);
        // Spending already booked can't be an advance as well.
        Assert.Equal(HttpStatusCode.BadRequest, (await finance.PostAsJsonAsync("/api/treasury/obligations", new
        {
            kind = "Advance", direction = "OwedToUs", partyKind = "Other", partyName = "سائق", amount = 100, currency = "USD", reason = "x",
            originMovementId = booked.Id,
        })).StatusCode);

        // A debt the company owes is spending too, booked when it's entered. Text in the old reference doesn't change
        // that: an opening balance is dated before the books opened (see ObligationTests).
        object Debt(Guid? on, string? legacyRef = null) => new
        {
            kind = "Debt", direction = "OwedByUs", partyKind = "Other", partyName = "مطبعة", amount = 300, currency = "USD", reason = "Print",
            costCentreId = on, spendingClass = on is null ? null : "Variable", legacyRef,
        };
        Assert.Equal(HttpStatusCode.BadRequest, (await finance.PostAsJsonAsync("/api/treasury/obligations", Debt(null))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await finance.PostAsJsonAsync("/api/treasury/obligations", Debt(null, $"OLD-{Guid.NewGuid():N}"))).StatusCode);
        var debt = await ReadAsync<ObligationRow>(await finance.PostAsJsonAsync("/api/treasury/obligations", Debt(centre)), HttpStatusCode.Created);

        // The payment that pays it needs no centre of its own, settles it at once, and pays no more than is owed.
        Assert.Equal(HttpStatusCode.BadRequest,
            (await Pay(300, ("settlesId", debt.Id), ("costCentreId", centre), ("spendingClass", "Variable"))).StatusCode);
        Assert.Equal("exceeds", await CodeAsync(await Pay(400, ("settlesId", debt.Id))));
        await ReadAsync<MovementRow>(await Pay(200, ("settlesId", debt.Id)), HttpStatusCode.Created);
        Assert.Equal(100m, (await ObligationAsync(finance, debt.Id)).Balance);

        // An advance names who took it.
        Assert.Equal(HttpStatusCode.BadRequest, (await Pay(50, ("advanceTo", "Partner"))).StatusCode);
        await ReadAsync<MovementRow>(await Pay(50, ("advanceTo", "Other"), ("advancePartyName", "سائق")), HttpStatusCode.Created);
        Assert.Equal(4650m, await BalanceAsync(finance, safe));
    }
}
