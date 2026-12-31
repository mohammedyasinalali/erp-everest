using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Everest.Api.Applications;
using Everest.Api.Notifications;
using Everest.Api.Students;
using Everest.Api.Treasury;
using Everest.Domain.Common;
using Everest.Domain.Notifications;
using Everest.Domain.Treasury;
using static Everest.Api.Tests.PartnersTests;

namespace Everest.Api.Tests;

/// <summary>Department budgets, cost centres and spreading the spending over registrations (owner spec R08-02).</summary>
[Collection(ApiCollection.Name)]
public class BudgetTests(ApiFactory factory)
{
    private static async Task<Guid> IdOfAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<Everest.Api.Auth.CurrentUser>("/api/auth/me", Json))!.Id;

    private static async Task<CostCentreRow> CentreAsync(HttpClient ceo, string? department, AllocationBase rule) =>
        await ReadAsync<CostCentreRow>(await ceo.PostAsJsonAsync("/api/treasury/budgets/cost-centres", new
        {
            code = $"T{Guid.NewGuid():N}"[..12],
            name = $"Centre {Guid.NewGuid():N}"[..20],
            department,
            allocationBase = rule.ToString(),
        }), HttpStatusCode.Created);

    private static async Task<LocationRow> SafeAsync(HttpClient ceo, Guid holderId, decimal opening, string currency = "USD") =>
        await ReadAsync<LocationRow>(await ceo.PostAsJsonAsync("/api/treasury/locations", new
        {
            name = $"Safe {Guid.NewGuid():N}"[..30],
            kind = "Safe",
            currency,
            holderId,
            openingBalance = opening,
            openedOn = "2026-11-16",
        }), HttpStatusCode.Created);

    private static Task<HttpResponseMessage> PayAsync(
        HttpClient client, Guid from, decimal amount, Guid? centre, string? spendingClass = "Variable", string? on = null, string? registration = null,
        decimal? usdRate = null)
    {
        var form = new MultipartFormDataContent
        {
            { new StringContent("Payment"), "kind" },
            { new StringContent(from.ToString()), "fromId" },
            { new StringContent(amount.ToString(CultureInfo.InvariantCulture)), "amount" },
            { new StringContent("مطبعة النور"), "counterparty" },
            { new StringContent("Invoice to follow"), "exceptionReason" },
        };
        void Add(string name, string? value)
        {
            if (value is not null)
            {
                form.Add(new StringContent(value), name);
            }
        }

        Add("costCentreId", centre?.ToString());
        Add("spendingClass", centre is null ? null : spendingClass);
        Add("operationOn", on);
        Add("registration", registration);
        Add("usdRate", usdRate?.ToString(CultureInfo.InvariantCulture));
        return client.PostAsync("/api/treasury/movements", form);
    }

    private static async Task<BudgetRow> RowAsync(HttpClient client, Guid centre, string month = "2026-11-01", Currency currency = Currency.USD) =>
        (await ReadAsync<BudgetMonthView>(await client.GetAsync($"/api/treasury/budgets?month={month}")))
        .Rows.Single(r => r.CostCentreId == centre && r.Currency == currency);

    [Fact]
    public async Task Spending_past_the_budget_needs_the_ceo_s_leave_first()
    {
        var ceo = await factory.AdminAsync();
        var deputy = await factory.NewUserAsync("Admin", position: "Deputy");
        var finance = await factory.NewUserAsync("Staff", position: "FinanceOfficer");
        var centre = await CentreAsync(ceo, "Marketing", AllocationBase.NotAllocated);
        var safe = await SafeAsync(ceo, await IdOfAsync(finance), 10000);

        // A payment is classed when it's booked; a centre that doesn't exist, or a code with no registration, is refused.
        Assert.Equal(HttpStatusCode.BadRequest, (await PayAsync(finance, safe.Id, 10, centre.Id, spendingClass: null)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PayAsync(finance, safe.Id, 10, Guid.NewGuid())).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PayAsync(finance, safe.Id, 10, centre.Id, registration: "EVR-99999-9")).StatusCode);

        // No budget yet: it isn't stopped, it shows as unbudgeted.
        var first = await ReadAsync<MovementRow>(await PayAsync(finance, safe.Id, 300, centre.Id, "Seasonal"), HttpStatusCode.Created);
        Assert.Equal((centre.Id, SpendingClass.Seasonal), (first.CostCentreId, first.SpendingClass));
        var unbudgeted = await RowAsync(finance, centre.Id);
        Assert.Equal((300m, true, (decimal?)null), (unbudgeted.Spent, unbudgeted.Unbudgeted, unbudgeted.Budget));

        // Finance doesn't set budgets; the deputy proposes, the CEO approves.
        var budget = new { costCentreId = centre.Id, month = "2026-11-01", currency = "USD", amount = 1000, note = "Fair season" };
        Assert.Equal(HttpStatusCode.Forbidden, (await finance.PostAsJsonAsync("/api/treasury/budgets", budget)).StatusCode);
        var proposed = await ReadAsync<BudgetRow>(await deputy.PostAsJsonAsync("/api/treasury/budgets", budget), HttpStatusCode.Created);
        Assert.Equal((null, 1000m), (proposed.Budget, proposed.Pending!.Amount));
        Assert.Equal("pending_exists", await CodeAsync(await deputy.PostAsJsonAsync("/api/treasury/budgets", budget)));
        var told = (await ceo.GetFromJsonAsync<NotificationsResponse>("/api/notifications", Json))!.Items;
        Assert.Contains(told, n => n.Type == NotificationType.BudgetApprovalNeeded && n.Data["centre"] == centre.Name);

        var decide = $"/api/treasury/budgets/{proposed.Pending.Id}/decide";
        Assert.Equal(HttpStatusCode.Forbidden, (await deputy.PostAsJsonAsync(decide, new { approve = true })).StatusCode);
        (await ceo.PostAsJsonAsync(decide, new { approve = true })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await ceo.PostAsJsonAsync(decide, new { approve = false, note = "late" })).StatusCode);
        var inForce = await RowAsync(finance, centre.Id);
        Assert.Equal((1000m, 300m, 700m, 30m, false), (inForce.Budget, inForce.Spent, inForce.Remaining, inForce.Consumption, inForce.Unbudgeted));

        // 300 + 800 passes 1000 by 100: refused, and nothing leaves the safe.
        var over = await PayAsync(finance, safe.Id, 800, centre.Id);
        Assert.Equal(HttpStatusCode.Conflict, over.StatusCode);
        Assert.Equal("over_budget", await CodeAsync(over));
        Assert.Equal(700m, (await RowAsync(finance, centre.Id)).Remaining);

        // A debt the company owes counts too: committed until it's paid.
        var debt = new
        {
            kind = "Debt", direction = "OwedByUs", partyKind = "Other", partyName = "مطبعة النور", amount = 600, currency = "USD",
            reason = "Brochures", costCentreId = centre.Id, spendingClass = "Seasonal",
        };
        var owed = await ReadAsync<ObligationRow>(await finance.PostAsJsonAsync("/api/treasury/obligations", debt), HttpStatusCode.Created);
        Assert.Equal(centre.Id, owed.CostCentreId);
        var committed = await RowAsync(finance, centre.Id);
        Assert.Equal((300m, 600m, 100m), (committed.Spent, committed.Committed, committed.Remaining));
        Assert.Equal("over_budget", await CodeAsync(await finance.PostAsJsonAsync("/api/treasury/obligations", debt)));

        // Finance asks for leave; the CEO allows 500 more.
        var ask = new { costCentreId = centre.Id, month = "2026-11-01", currency = "USD", amount = 500, reason = "Second fair" };
        Assert.Equal(HttpStatusCode.BadRequest, (await finance.PostAsJsonAsync("/api/treasury/budgets/overruns", ask with { reason = "" })).StatusCode);
        var asked = await ReadAsync<OverrunRow>(await finance.PostAsJsonAsync("/api/treasury/budgets/overruns", ask), HttpStatusCode.Created);
        Assert.Equal(OverrunStatus.Pending, asked.Status);
        Assert.Equal("over_budget", await CodeAsync(await PayAsync(finance, safe.Id, 400, centre.Id)));
        Assert.Equal(HttpStatusCode.Forbidden,
            (await deputy.PostAsJsonAsync($"/api/treasury/budgets/overruns/{asked.Id}/decide", new { approve = true })).StatusCode);
        var allowed = await ReadAsync<OverrunRow>(
            await ceo.PostAsJsonAsync($"/api/treasury/budgets/overruns/{asked.Id}/decide", new { approve = true, note = "OK for the fair" }));
        Assert.Equal(OverrunStatus.Approved, allowed.Status);
        var answer = (await finance.GetFromJsonAsync<NotificationsResponse>("/api/notifications", Json))!.Items;
        Assert.Contains(answer, n => n.Type == NotificationType.OverrunDecided && n.Data["approved"] == "true");

        await ReadAsync<MovementRow>(await PayAsync(finance, safe.Id, 400, centre.Id), HttpStatusCode.Created);
        var after = await RowAsync(finance, centre.Id);
        Assert.Equal((1500m, 1300m, 200m, false), (after.Limit!.Value, after.Used(), after.Remaining!.Value, after.Over));
        // Consumption is against the budget itself: 1300 of 1000.
        Assert.Equal(130m, after.Consumption);
        Assert.Equal((900m, 400m), (after.ByClass[SpendingClass.Seasonal], after.ByClass[SpendingClass.Variable]));
    }

    [Fact]
    public async Task A_payment_that_settles_a_booked_debt_is_never_spent_twice()
    {
        var ceo = await factory.AdminAsync();
        var finance = await factory.NewUserAsync("Staff", position: "FinanceOfficer");
        var centre = await CentreAsync(ceo, "IT", AllocationBase.NotAllocated);
        var safe = await SafeAsync(ceo, await IdOfAsync(finance), 5000);

        var owed = await ReadAsync<ObligationRow>(await finance.PostAsJsonAsync("/api/treasury/obligations", new
        {
            kind = "Debt", direction = "OwedByUs", partyKind = "Other", partyName = "Hosting", amount = 200, currency = "USD",
            reason = "Servers", costCentreId = centre.Id, spendingClass = "Fixed",
        }), HttpStatusCode.Created);
        // Booked by mistake to the same centre as well: the debt already counts it.
        var paid = await ReadAsync<MovementRow>(await PayAsync(finance, safe.Id, 200, centre.Id, "Fixed"), HttpStatusCode.Created);
        Assert.Equal(400m, (await RowAsync(finance, centre.Id)).Used());

        var allocate = new MultipartFormDataContent
        {
            { new StringContent(owed.Id.ToString()), "targetId" },
            { new StringContent(paid.Id.ToString()), "movementId" },
            { new StringContent("200"), "amount" },
        };
        (await finance.PostAsync("/api/treasury/allocations", allocate)).EnsureSuccessStatusCode();
        var row = await RowAsync(finance, centre.Id);
        Assert.Equal((200m, 0m), (row.Spent, row.Committed));
    }

    [Fact]
    public async Task Pay_owed_to_an_employee_is_fixed_spending_of_their_department()
    {
        // Seeded: every department has its centre, so payroll books from the first month.
        var ceo = await factory.AdminAsync();
        var centres = (await ceo.GetFromJsonAsync<List<CostCentreRow>>("/api/treasury/budgets/cost-centres", Json))!;
        Assert.Contains(centres, c => c.IsGeneral && c.Code == "GEN" && c.AllocationBase == AllocationBase.AllRegistrations);
        Assert.Equal(
            Enum.GetValues<Everest.Domain.Employees.Department>().Order(),
            centres.Where(c => c.Code.Length <= 3 && c.Department is not null).Select(c => c.Department!.Value).Order());
        Assert.All(centres.Where(c => c.Code.Length <= 3 && !c.IsGeneral), c => Assert.Equal(AllocationBase.NotAllocated, c.AllocationBase));

        // Only the CEO sets a centre's rule.
        var finance = await factory.NewUserAsync("Staff", position: "FinanceOfficer");
        var it = centres.Single(c => c.Code == "IT");
        Assert.Equal(HttpStatusCode.Forbidden, (await finance.PutAsJsonAsync($"/api/treasury/budgets/cost-centres/{it.Id}",
            new { name = "IT", allocationBase = "AllRegistrations" })).StatusCode);
    }

    [Fact]
    public async Task This_month_s_budgets_are_the_spending_liquidity_is_measured_against()
    {
        var ceo = await factory.AdminAsync();
        var centre = await CentreAsync(ceo, "Sales", AllocationBase.NotAllocated);
        var safe = await SafeAsync(ceo, await IdOfAsync(ceo), 9000, "TRY");
        var row = await ReadAsync<BudgetRow>(await ceo.PostAsJsonAsync("/api/treasury/budgets",
            new { costCentreId = centre.Id, month = "2026-11-01", currency = "TRY", amount = 3000 }), HttpStatusCode.Created);
        // The CEO's own budget is in force at once.
        Assert.Equal((3000m, (PendingBudget?)null), (row.Budget, row.Pending));

        var overview = (await ceo.GetFromJsonAsync<TreasuryOverview>("/api/treasury", Json))!;
        var line = overview.Liquidity.Single(l => l.Currency == Currency.TRY);
        Assert.True(line.SpendingFromBudgets);
        Assert.True(line.MonthlySpending >= 3000m);
        Assert.True(line.Available >= safe.Balance);
    }

    [Fact]
    public async Task One_budget_does_not_stand_in_for_the_monthly_spending_the_ceo_set()
    {
        var ceo = await factory.AdminAsync();
        async Task<LiquidityLine> EurAsync() =>
            (await ceo.GetFromJsonAsync<TreasuryOverview>("/api/treasury", Json))!.Liquidity.Single(l => l.Currency == Currency.EUR);

        // R08-03, the owner's example: 40,000 in cash against 25,000 a month lasts 1.6 months, under two. Other tests
        // leave euros in their safes too, so the monthly figure keeps the example's proportion to what is available.
        await SafeAsync(ceo, await IdOfAsync(ceo), 40000, "EUR");
        var available = (await EurAsync()).Available;
        var monthly = decimal.Floor(available * 25000 / 40000 * 100) / 100;
        (await ceo.PutAsJsonAsync("/api/treasury/spending", new { monthly = new { EUR = monthly } })).EnsureSuccessStatusCode();
        var line = await EurAsync();
        Assert.Equal(((decimal?)monthly, (decimal?)1.6m, true, false), (line.MonthlySpending, line.Months, line.Warning, line.SpendingFromBudgets));

        // One approved budget of 500 isn't the company's monthly burden: the card still warns.
        var centre = await CentreAsync(ceo, "Marketing", AllocationBase.NotAllocated);
        await ReadAsync<BudgetRow>(await ceo.PostAsJsonAsync("/api/treasury/budgets",
            new { costCentreId = centre.Id, month = "2026-11-01", currency = "EUR", amount = 500 }), HttpStatusCode.Created);
        line = await EurAsync();
        Assert.Equal(((decimal?)monthly, (decimal?)1.6m, true, false), (line.MonthlySpending, line.Months, line.Warning, line.SpendingFromBudgets));
    }

    [Fact]
    public async Task A_centre_without_a_budget_counts_for_what_it_really_spends()
    {
        var ceo = await factory.AdminAsync();
        async Task<decimal> MonthlyAsync()
        {
            var line = (await ceo.GetFromJsonAsync<TreasuryOverview>("/api/treasury", Json))!.Liquidity.Single(l => l.Currency == Currency.TRY);
            // Nobody sets the lira's monthly spending by hand in the tests: it's the centres' own.
            Assert.True(line.SpendingFromBudgets || line.MonthlySpending is null);
            return line.MonthlySpending ?? 0;
        }

        Task<HttpResponseMessage> BudgetAsync(Guid centre, decimal amount) => ceo.PostAsJsonAsync("/api/treasury/budgets",
            new { costCentreId = centre, month = "2026-11-01", currency = "TRY", amount });

        var safe = await SafeAsync(ceo, await IdOfAsync(ceo), 20000, "TRY");
        var budgeted = await CentreAsync(ceo, "Sales", AllocationBase.NotAllocated);
        var unbudgeted = await CentreAsync(ceo, "IT", AllocationBase.NotAllocated);
        var steady = await CentreAsync(ceo, "Documents", AllocationBase.NotAllocated);
        var before = await MonthlyAsync();

        // A centre with a budget counts for its budget, whatever it has spent of it so far.
        await ReadAsync<BudgetRow>(await BudgetAsync(budgeted.Id, 3000), HttpStatusCode.Created);
        await ReadAsync<MovementRow>(await PayAsync(ceo, safe.Id, 200, budgeted.Id, usdRate: 40), HttpStatusCode.Created);
        Assert.Equal(before + 3000, await MonthlyAsync());

        // A centre with no budget isn't free: it counts for what was booked to it (R08-03).
        await ReadAsync<MovementRow>(await PayAsync(ceo, safe.Id, 700, unbudgeted.Id, usdRate: 40), HttpStatusCode.Created);
        Assert.Equal(before + 3000 + 700, await MonthlyAsync());

        // Last month's spending stands until this month's passes it: on the first days of a month little is booked yet.
        await ReadAsync<MovementRow>(await PayAsync(ceo, safe.Id, 900, steady.Id, on: "2026-10-20", usdRate: 40), HttpStatusCode.Created);
        Assert.Equal(before + 3000 + 700 + 900, await MonthlyAsync());
        await ReadAsync<MovementRow>(await PayAsync(ceo, safe.Id, 300, steady.Id, usdRate: 40), HttpStatusCode.Created);
        Assert.Equal(before + 3000 + 700 + 900, await MonthlyAsync());
        await ReadAsync<MovementRow>(await PayAsync(ceo, safe.Id, 700, steady.Id, usdRate: 40), HttpStatusCode.Created);
        Assert.Equal(before + 3000 + 700 + 1000, await MonthlyAsync());

        // Once it has a budget, the budget is what it counts for.
        await ReadAsync<BudgetRow>(await BudgetAsync(unbudgeted.Id, 1000), HttpStatusCode.Created);
        Assert.Equal(before + 3000 + 1000 + 1000, await MonthlyAsync());
    }

    [Fact]
    public async Task Spending_is_spread_over_registrations_and_adds_back_exactly()
    {
        var ceo = await factory.AdminAsync();
        var general = await CentreAsync(ceo, null, AllocationBase.AllRegistrations);
        var agents = await CentreAsync(ceo, "Agents", AllocationBase.AgentRegistrations);
        var unruled = await CentreAsync(ceo, "Documents", AllocationBase.NotAllocated);
        var safe = await SafeAsync(ceo, await IdOfAsync(ceo), 10000);

        // Three registrations in March 2014: two through an agent, one direct.
        var agent = await AgentScenario.CreateAsync(factory);
        var universityId = await ProgramsTests.UniversityAsync(ceo);
        var registered = new List<EnrollmentView>();
        foreach (var (name, agentId) in new[] { ("أ", (Guid?)agent.AgentId), ("ب", agent.AgentId), ("ج", null) })
        {
            var student = await ReadAsync<StudentProfile>(await ceo.PostAsJsonAsync("/api/students", new { firstName = "طالب", lastName = name, passportNumber = TestPapers.NewPassport(), passportCountry = "SY", agentId }), HttpStatusCode.Created);
            registered.Add(await ReadAsync<EnrollmentView>(await ceo.PostAsJsonAsync($"/api/students/{student.Id}/enrollments",
                new { universityId, enrolledOn = "2014-03-10", program = "Medicine", installments = Array.Empty<object>() }), HttpStatusCode.Created));
        }

        // A student service, for a registration made through an application.
        var application = await ApplicationAsync(ceo, universityId);
        await ReadAsync<ApplicationDetail>(await ceo.PostAsync($"/api/applications/{application.Application.Id}/stage", Letter("PreliminaryAcceptance")));
        var final = await ReadAsync<ApplicationDetail>(await ceo.PostAsync($"/api/applications/{application.Application.Id}/stage", Letter("FinalAcceptance")));

        await ReadAsync<MovementRow>(await PayAsync(ceo, safe.Id, 100, general.Id, "Fixed", "2014-03-05"), HttpStatusCode.Created);
        await ReadAsync<MovementRow>(await PayAsync(ceo, safe.Id, 50, agents.Id, "Variable", "2014-03-06"), HttpStatusCode.Created);
        await ReadAsync<MovementRow>(await PayAsync(ceo, safe.Id, 70, unruled.Id, "Variable", "2014-03-07"), HttpStatusCode.Created);
        var service = await ReadAsync<MovementRow>(
            await PayAsync(ceo, safe.Id, 40, unruled.Id, "Variable", "2014-03-08", application.Application.Code.ToLowerInvariant()), HttpStatusCode.Created);
        Assert.Equal(final.EnrollmentId, service.EnrollmentId);

        var view = await ReadAsync<AllocationView>(await ceo.GetAsync("/api/treasury/budgets/allocation?from=2014-03-01&to=2014-03-01&currency=USD"));
        Assert.Equal((260m, 40m, 150m, 70m, true), (view.Total, view.Direct, view.Spread, view.Unallocated, view.Balanced));

        // The general 100 over all three: 33.34, 33.33, 33.33. The agents' 50 over the two through an agent.
        var rows = view.Registrations.Where(r => registered.Any(e => e.Id == r.EnrollmentId)).OrderBy(r => r.ViaAgent).ToList();
        Assert.Equal(100m, rows.Sum(r => r.General));
        Assert.All(rows, r => Assert.InRange(r.General, 33.33m, 33.34m));
        Assert.Equal((0m, 25m, 25m), (rows[0].Departments, rows[1].Departments, rows[2].Departments));

        // The student service appears once, on its own registration, even though it was registered outside the period.
        var own = view.Registrations.Single(r => r.EnrollmentId == final.EnrollmentId);
        Assert.Equal((40m, 0m, 0m, application.Application.Code), (own.Direct, own.Departments, own.General, own.Application));
        Assert.Equal(40m, view.Registrations.Sum(r => r.Direct));

        // A department with no rule yet is shown apart, never guessed.
        var apart = view.Centres.Single(c => c.CostCentreId == unruled.Id);
        Assert.Equal((110m, 40m, 0m, 70m), (apart.Total, apart.Direct, apart.Spread, apart.Unallocated));

        // Once the CEO sets its rule, it's spread too, and it still adds back.
        (await ceo.PutAsJsonAsync($"/api/treasury/budgets/cost-centres/{unruled.Id}",
            new { name = unruled.Name, allocationBase = "DirectRegistrations", isActive = true })).EnsureSuccessStatusCode();
        var ruled = await ReadAsync<AllocationView>(await ceo.GetAsync("/api/treasury/budgets/allocation?from=2014-03-01&to=2014-03-01&currency=USD"));
        Assert.Equal((0m, true), (ruled.Unallocated, ruled.Balanced));
        Assert.Equal(70m, ruled.Registrations.Single(r => r.EnrollmentId == registered[2].Id).Departments);
    }

    private static MultipartFormDataContent Letter(string stage)
    {
        var file = new ByteArrayContent("%PDF-1.4 letter"u8.ToArray());
        file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        return new MultipartFormDataContent { { new StringContent(stage), "stage" }, { file, "file", "letter.pdf" } };
    }
}

internal static class BudgetRowExtensions
{
    public static decimal Used(this BudgetRow row) => row.Spent + row.Committed;
}
