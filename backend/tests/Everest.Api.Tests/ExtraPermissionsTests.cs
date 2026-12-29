using System.Net;
using System.Net.Http.Json;
using Everest.Api.Agents;
using Everest.Api.Auth;
using Everest.Api.Employees;
using Everest.Api.ExtraPermissions;
using Everest.Api.Payroll;
using Everest.Api.Students;
using Everest.Api.Treasury;
using Everest.Domain.Agents;
using Everest.Domain.Payroll;
using Everest.Domain.Treasury;
using Everest.Infrastructure.Identity;
using static Everest.Api.Tests.PartnersTests;

namespace Everest.Api.Tests;

/// <summary>
/// Permissions a manager gives an employee on top of their position's: at once, for good, and only what the manager's
/// own position holds.
/// </summary>
[Collection(ApiCollection.Name)]
public class ExtraPermissionsTests(ApiFactory factory)
{
    private const string Url = "/api/extra-permissions";

    private static async Task<CurrentUser> MeAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<CurrentUser>("/api/auth/me", Json))!;

    private static async Task<string?> CodeAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        return body.TryGetProperty("code", out var code) ? code.GetString() : null;
    }

    private static async Task<HttpResponseMessage> TryGiveAsync(HttpClient by, HttpClient to, params string[] permissions) =>
        await by.PostAsJsonAsync(Url, new { userId = (await MeAsync(to)).Id, permissions });

    private static async Task<List<ExtraPermissionRow>> GiveAsync(HttpClient by, HttpClient to, params string[] permissions) =>
        await ReadAsync<List<ExtraPermissionRow>>(await TryGiveAsync(by, to, permissions));

    [Fact]
    public async Task A_manager_gives_part_of_their_own_permissions_and_takes_them_back()
    {
        var manager = await factory.NewUserAsync("Staff", position: "SalesManager");
        var consultant = await factory.NewUserAsync("Staff", position: "SalesConsultant");
        var other = await factory.NewUserAsync("Staff", position: "SalesConsultant");
        Assert.Equal(HttpStatusCode.Forbidden, (await consultant.GetAsync("/api/grants")).StatusCode);

        // At once, with the permission it doesn't work without, and nobody else gets anything.
        var given = await GiveAsync(manager, consultant, "grants.sell");
        Assert.Equal(["grants.sell", "grants.view"], given.Select(p => p.Permission).Order());
        Assert.Equal(HttpStatusCode.OK, (await consultant.GetAsync("/api/grants")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await consultant.PostAsJsonAsync("/api/grants", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await other.GetAsync("/api/grants")).StatusCode);
        Assert.Contains("grants.sell", (await MeAsync(consultant)).Permissions!);
        Assert.Contains("PermissionsGranted", await consultant.GetStringAsync("/api/notifications"));
        Assert.Equal("already_held", await CodeAsync(await TryGiveAsync(manager, consultant, "grants.view", "leads.manage")));

        // Taking back the page closes what's inside it too, on the very next request.
        var view = given.Single(p => p.Permission == "grants.view");
        Assert.Equal(HttpStatusCode.NoContent, (await manager.PostAsync($"{Url}/{view.Id}/revoke", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await consultant.GetAsync("/api/grants")).StatusCode);
        Assert.DoesNotContain((await MeAsync(consultant)).Permissions!, p => p.StartsWith("grants."));
        Assert.Contains("PermissionsRevoked", await consultant.GetStringAsync("/api/notifications"));
        Assert.Equal(HttpStatusCode.NotFound, (await manager.PostAsync($"{Url}/{view.Id}/revoke", null)).StatusCode);

        // And it can be given again.
        Assert.Equal(["grants.view"], (await GiveAsync(manager, consultant, "grants.view")).Select(p => p.Permission));
    }

    [Fact]
    public async Task Nobody_gives_what_their_own_position_does_not_hold()
    {
        var ceo = await factory.AdminAsync();
        var deputy = await factory.NewUserAsync("Admin", position: "Deputy");
        var manager = await factory.NewUserAsync("Staff", position: "SalesManager");
        var marketing = await factory.NewUserAsync("Staff", position: "Marketing");
        var hospitality = await factory.NewUserAsync("Staff", position: "Hospitality");

        Assert.Equal(HttpStatusCode.BadRequest, (await TryGiveAsync(manager, marketing, "treasury.view")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await TryGiveAsync(manager, marketing)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await TryGiveAsync(manager, manager, "grants.view")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await TryGiveAsync(manager, marketing, "made.up")).StatusCode);
        // The deputy gives sensitive ones too, but not what only the CEO holds.
        Assert.Equal(HttpStatusCode.BadRequest, (await TryGiveAsync(deputy, marketing, "payouts.approve")).StatusCode);
        await GiveAsync(deputy, marketing, "treasury.supervise");
        await GiveAsync(ceo, marketing, "payouts.approve");
        Assert.Equal(HttpStatusCode.OK, (await marketing.GetAsync("/api/treasury")).StatusCode);

        // An employee gives nothing, not even what they were given, and a manager doesn't pass on what isn't their position's.
        Assert.Equal("managers_only", await CodeAsync(await TryGiveAsync(marketing, hospitality, "treasury.view")));
        Assert.Equal("managers_only", await CodeAsync(await hospitality.GetAsync(Url)));
        Assert.Equal("managers_only", await CodeAsync(await hospitality.GetAsync($"{Url}/options")));
        await GiveAsync(deputy, manager, "treasury.view");
        Assert.Equal(HttpStatusCode.BadRequest, (await TryGiveAsync(manager, hospitality, "treasury.view")).StatusCode);
        var options = await ReadAsync<GrantOptions>(await manager.GetAsync($"{Url}/options"));
        Assert.DoesNotContain(options.Permissions, p => p.Permission == "treasury.view");
        Assert.Contains(options.Permissions, p => p is { Permission: "grants.sell", Needs: "grants.view" });
        Assert.DoesNotContain(options.People, p => p.Id == MeAsync(manager).GetAwaiter().GetResult().Id);
        var agent = (await AgentScenario.CreateAsync(factory)).AgentId;
        Assert.Equal(HttpStatusCode.BadRequest,
            (await ceo.PostAsJsonAsync(Url, new { userId = agent, permissions = new[] { "grants.view" } })).StatusCode);
    }

    [Fact]
    public async Task The_deputy_takes_back_what_anyone_gave_and_managers_only_their_own()
    {
        var deputy = await factory.NewUserAsync("Admin", position: "Deputy");
        var sales = await factory.NewUserAsync("Staff", position: "SalesManager");
        var (admissions, email) = await factory.NewUserWithEmailAsync("Staff", position: "AdmissionsManager");
        var marketing = await factory.NewUserAsync("Staff", position: "Marketing");
        var marketingId = (await MeAsync(marketing)).Id;

        var grants = (await GiveAsync(sales, marketing, "grants.view")).Single();
        await GiveAsync(admissions, marketing, "services.manage");
        var mine = await ReadAsync<List<ExtraPermissionRow>>(await sales.GetAsync(Url));
        Assert.Equal(["grants.view"], mine.Where(p => p.User.Id == marketingId).Select(p => p.Permission));
        Assert.Equal(HttpStatusCode.NotFound, (await admissions.PostAsync($"{Url}/{grants.Id}/revoke", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await marketing.GetAsync("/api/grants")).StatusCode);

        // It stays when whoever gave it is gone; the deputy sees both and takes either back.
        var admissionsId = (await MeAsync(admissions)).Id;
        (await (await factory.AdminAsync()).PostAsync($"/api/users/{admissionsId}/deactivate", null)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.OK, (await marketing.GetAsync("/api/student-services")).StatusCode);
        var all = (await ReadAsync<List<ExtraPermissionRow>>(await deputy.GetAsync(Url))).Where(p => p.User.Id == marketingId).ToList();
        Assert.Equal(["grants.view", "services.manage"], all.Select(p => p.Permission).Order());
        foreach (var p in all)
        {
            Assert.Equal(HttpStatusCode.NoContent, (await deputy.PostAsync($"{Url}/{p.Id}/revoke", null)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.Forbidden, (await marketing.GetAsync("/api/grants")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await marketing.GetAsync("/api/student-services")).StatusCode);
        Assert.NotEmpty(email);
    }

    [Fact]
    public async Task Direct_students_open_to_whoever_was_given_them()
    {
        var ceo = await factory.AdminAsync();
        var hospitality = await factory.NewUserAsync("Staff", position: "Hospitality", markets: []);
        var student = await ReadAsync<StudentProfile>(await ceo.PostAsJsonAsync("/api/students", new
        {
            firstName = "مباشر", lastName = "تجربة", passportNumber = $"X{Guid.NewGuid():N}"[..12], passportCountry = "SY",
        }), HttpStatusCode.Created);
        Assert.Equal(HttpStatusCode.NotFound, (await hospitality.GetAsync($"/api/students/{student.Id}")).StatusCode);
        await GiveAsync(ceo, hospitality, "students.direct");
        Assert.Equal(HttpStatusCode.OK, (await hospitality.GetAsync($"/api/students/{student.Id}")).StatusCode);
    }

    [Fact]
    public async Task Nobody_approves_a_payout_they_asked_for()
    {
        var ceo = await factory.AdminAsync();
        var finance = await factory.NewUserAsync("Staff", position: "FinanceOfficer");
        await GiveAsync(ceo, finance, "payouts.approve");
        var agent = (await AgentScenario.CreateAsync(factory)).AgentId;
        var url = $"/api/agents/{agent}/commissions";
        async Task<bool> MayApproveAsync(HttpClient client) => (await ReadAsync<StaffCommissions>(await client.GetAsync(url))).CanApprovePayout;

        Assert.True(await MayApproveAsync(finance));
        await ReadAsync<PayoutResult>(await finance.PostAsJsonAsync($"{url}/request-payout", new { }));
        Assert.False(await MayApproveAsync(finance));
        var money = await TestMoney.PayoutAsync(factory, eur: 1000);
        var own = await finance.PostAsJsonAsync($"{url}/approve-payout", money);
        Assert.Equal((HttpStatusCode.Forbidden, "own_request"), (own.StatusCode, await CodeAsync(own)));

        // Someone else who was given it approves it.
        var second = await factory.NewUserAsync("Staff", position: "AdmissionsOfficer");
        await GiveAsync(ceo, second, "payouts.approve");
        Assert.Equal(3, (await ReadAsync<PayoutResult>(await second.PostAsJsonAsync($"{url}/approve-payout", money))).Count);
    }

    [Fact]
    public async Task Nobody_approves_their_own_pay_or_what_they_entered()
    {
        var ceo = await factory.AdminAsync();
        var deputy = await factory.NewUserAsync("Admin", position: "Deputy");
        var officer = await factory.NewUserAsync("Staff", position: "FinanceOfficer");
        await GiveAsync(ceo, officer, "payroll.approve");
        async Task<Guid> EmployeeAsync(Guid? userId) => (await ReadAsync<EmployeeProfile>(await ceo.PostAsJsonAsync("/api/employees", new
        {
            fullName = "موظف تجربة", jobTitle = "موظف", department = "Finance", phone = "+90 555 000 00 00", hiredOn = "2026-01-01",
            annualLeaveDays = 14, userId,
        }), HttpStatusCode.Created)).Id;
        async Task<ContractRow> ContractAsync(HttpClient by, Guid employee, string from) => await ReadAsync<ContractRow>(
            await by.PostAsJsonAsync($"/api/payroll/employees/{employee}/contracts",
                new { effectiveFrom = from, monthlyAmount = 1000, currency = "USD", payDelayDays = 5 }), HttpStatusCode.Created);
        var own = await EmployeeAsync((await MeAsync(officer)).Id);
        var colleague = await EmployeeAsync(null);

        // Their own pay, entered by the deputy; and a colleague's they entered themselves: neither is theirs to approve.
        var raise = await ContractAsync(deputy, own, "2026-12-01");
        var entered = await ContractAsync(officer, colleague, "2026-12-01");
        Assert.Equal((PayApproval.Pending, false), (entered.Approval, entered.CanDecide));
        foreach (var id in new[] { raise.Id, entered.Id })
        {
            var refused = await officer.PostAsJsonAsync($"/api/payroll/contracts/{id}/decide", new { approve = true });
            Assert.Equal((HttpStatusCode.Forbidden, "own_request"), (refused.StatusCode, await CodeAsync(refused)));
        }

        var fromDeputy = await ContractAsync(deputy, colleague, "2027-01-01");
        var waiting = (await ReadAsync<ApprovalsView>(await officer.GetAsync("/api/payroll/approvals"))).Contracts;
        Assert.False(waiting.Single(c => c.Contract.Id == raise.Id).Contract.CanDecide);
        Assert.True(waiting.Single(c => c.Contract.Id == fromDeputy.Id).Contract.CanDecide);
        await ReadAsync<ContractRow>(await officer.PostAsJsonAsync($"/api/payroll/contracts/{fromDeputy.Id}/decide", new { approve = true }));

        // The CEO decides on the rest. A month's item and a budget overrun follow the same rule.
        await ReadAsync<ContractRow>(await ceo.PostAsJsonAsync($"/api/payroll/contracts/{raise.Id}/decide", new { approve = true }));
        var bonus = await ReadAsync<ItemRow>(await deputy.PostAsJsonAsync("/api/payroll/items",
            new { employeeId = own, month = "2026-12-01", kind = "Overtime", amount = 50, note = "تجربة" }), HttpStatusCode.Created);
        Assert.Equal("own_request", await CodeAsync(await officer.PostAsJsonAsync($"/api/payroll/items/{bonus.Id}/decide", new { approve = true })));

        await GiveAsync(ceo, officer, "treasury.govern");
        var centre = await ReadAsync<CostCentreRow>(await ceo.PostAsJsonAsync("/api/treasury/budgets/cost-centres",
            new { code = $"T{Guid.NewGuid():N}"[..8], name = "تجربة", allocationBase = "NotAllocated" }), HttpStatusCode.Created);
        var overrun = await ReadAsync<OverrunRow>(await officer.PostAsJsonAsync("/api/treasury/budgets/overruns",
            new { costCentreId = centre.Id, month = "2026-12-01", currency = "USD", amount = 100, reason = "تجربة" }), HttpStatusCode.Created);
        Assert.Equal((OverrunStatus.Pending, false), (overrun.Status, overrun.CanDecide));
        Assert.Equal("own_request", await CodeAsync(
            await officer.PostAsJsonAsync($"/api/treasury/budgets/overruns/{overrun.Id}/decide", new { approve = true })));
        await ReadAsync<OverrunRow>(await ceo.PostAsJsonAsync($"/api/treasury/budgets/overruns/{overrun.Id}/decide", new { approve = true }));
    }

    [Fact]
    public async Task Personal_money_put_in_is_approved_by_someone_else()
    {
        var ceo = await factory.AdminAsync();
        var custodian = await factory.NewUserAsync("Staff", position: "SalesConsultant");
        var custody = await TreasuryTests.LocationAsync(ceo, (await MeAsync(custodian)).Id, 100, "Custody");
        await GiveAsync(ceo, custodian, "treasury.supervise");

        var funding = await TreasuryTests.MoveAsync(custodian, TreasuryTests.Form("PersonalFunding", to: custody.Id, amount: 50));
        Assert.Equal(CashMovementStatus.AwaitingApproval, funding.Status);
        Assert.Equal("own_funding", await CodeAsync(await custodian.PostAsync($"/api/treasury/movements/{funding.Id}/approve", null)));
    }

    [Fact]
    public async Task Whoever_was_given_accounts_manages_them_but_never_widens_their_own()
    {
        var ceo = await factory.AdminAsync();
        var (officer, email) = await factory.NewUserWithEmailAsync("Staff", position: "AdmissionsOfficer", markets: [Market.ArabId]);
        await GiveAsync(ceo, officer, "users.manage");
        var me = (await MeAsync(officer)).Id;
        Assert.Equal(HttpStatusCode.OK, (await officer.GetAsync("/api/users")).StatusCode);

        object Self(string position, params Guid[] marketIds) => new { fullName = "Staff", email, position, preferredLanguage = "ar", marketIds };
        Assert.Equal(HttpStatusCode.BadRequest, (await officer.PutAsJsonAsync($"/api/users/{me}", Self("AdmissionsOfficer", Market.ArabId, Market.IranianId))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await officer.PutAsJsonAsync($"/api/users/{me}", Self("FinanceOfficer", Market.ArabId))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await officer.PutAsJsonAsync($"/api/users/{me}", Self("AdmissionsOfficer", Market.ArabId))).StatusCode);
        // Managers' accounts stay with the CEO, and so does giving permissions.
        Assert.Equal(HttpStatusCode.Forbidden, (await officer.PostAsJsonAsync("/api/users",
            new { fullName = "x", email = $"{Guid.NewGuid():N}@everest.test", password = "check-temp-1", position = "SalesManager" })).StatusCode);
        Assert.Equal("managers_only", await CodeAsync(await TryGiveAsync(officer, ceo, "grants.view")));
    }

    [Fact]
    public void A_permission_never_comes_without_the_one_it_needs()
    {
        foreach (var position in Positions.All)
        {
            var held = Permissions.For(position.Name);
            Assert.All(held, p => Assert.Contains(p, Policies.AllPermissions));
            Assert.All(held.Select(Permissions.BaseOf).OfType<string>(), p => Assert.Contains(p, held));
            Assert.Equal(!position.IsManager, Permissions.GrantableBy(position.Name).Count == 0);
            // The founder's account stays the CEO's alone.
            Assert.DoesNotContain(Permissions.FounderAccount, Permissions.GrantableBy(position.Name));
            Assert.Equal(position.Name == Positions.Ceo, held.Contains(Permissions.FounderAccount));
        }
    }
}
