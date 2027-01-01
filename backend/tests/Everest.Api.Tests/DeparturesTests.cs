using System.Net;
using System.Net.Http.Json;
using Everest.Api.Auth;
using Everest.Api.Employees;
using Everest.Api.ExtraPermissions;
using Everest.Api.Users;
using Everest.Domain.Employees;
using Everest.Domain.Notifications;
using Everest.Infrastructure.Identity;
using Everest.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Everest.Api.Tests.PartnersTests;

namespace Everest.Api.Tests;

/// <summary>What an employee holds, and their leaving: stop or a narrow, temporary handover (owner spec R09-04).</summary>
[Collection(ApiCollection.Name)]
public class DeparturesTests(ApiFactory factory)
{
    private static readonly DateTimeOffset Now = FixedTimeProvider.Now;

    private static async Task<CurrentUser> MeAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<CurrentUser>("/api/auth/me", Json))!;

    private static async Task<string?> CodeAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        return body.TryGetProperty("code", out var code) ? code.GetString() : null;
    }

    private static async Task<EmployeeProfile> EmployeeAsync(HttpClient admin, Guid? userId, string department = "Admissions") =>
        await ReadAsync<EmployeeProfile>(await admin.PostAsJsonAsync("/api/employees", new
        {
            fullName = $"موظف {Guid.NewGuid():N}"[..14],
            jobTitle = "موظف",
            department,
            phone = "+90 555 000 00 00",
            hiredOn = "2025-01-01",
            annualLeaveDays = 14,
            userId,
        }), HttpStatusCode.Created);

    private static async Task<DepartureView> OpenAsync(HttpClient admin, Guid employeeId) =>
        await ReadAsync<DepartureView>(await admin.PostAsJsonAsync($"/api/employees/{employeeId}/departure",
            new { lastDay = "2026-11-30", reason = "استقالة" }), HttpStatusCode.Created);

    [Fact]
    public async Task A_handover_keeps_a_narrow_scope_until_its_time_and_the_departure_closes_once_everything_is_back()
    {
        var ceo = await factory.AdminAsync();
        var (leaving, email) = await factory.NewUserWithEmailAsync("Staff", position: "AdmissionsManager");
        var successor = await factory.NewUserAsync("Staff", position: "AdmissionsOfficer");
        var leavingId = (await MeAsync(leaving)).Id;
        var successorId = (await MeAsync(successor)).Id;
        var employee = await EmployeeAsync(ceo, leavingId);

        // What they hold: a laptop, a key, an open task, and a permission they were given.
        var assets = $"/api/employees/{employee.Id}/assets";
        var laptop = await ReadAsync<AssetRow>(await ceo.PostAsJsonAsync(assets,
            new { kind = "Device", name = "Laptop", identifier = "SN-123", givenOn = "2025-01-02" }), HttpStatusCode.Created);
        var key = await ReadAsync<AssetRow>(await ceo.PostAsJsonAsync(assets, new { kind = "Key", name = "مفتاح المكتب" }), HttpStatusCode.Created);
        Assert.Equal(HttpStatusCode.BadRequest, (await ceo.PostAsJsonAsync(assets, new { kind = "Key", name = " " })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await leaving.GetAsync(assets)).StatusCode);
        var task = await ReadAsync<Everest.Api.Tasks.TaskRow>(await ceo.PostAsJsonAsync("/api/tasks", new
        {
            title = "متابعة ملف", department = "Admissions", assigneeId = leavingId, dueOn = "2026-11-20", priority = "Normal",
            requiresApproval = false,
        }), HttpStatusCode.Created);
        var extra = (await ReadAsync<List<ExtraPermissionRow>>(await ceo.PostAsJsonAsync("/api/extra-permissions",
            new { userId = leavingId, permissions = new[] { "treasury.view" } }))).Single();

        var opened = await OpenAsync(ceo, employee.Id);
        Assert.Equal((DepartureStatus.Open, DepartureDecision.Pending), (opened.Status, opened.Decision));
        Assert.Equal((2, 1, 1, false), (opened.Checklist.AssetsHeld.Count, opened.Checklist.OpenTasks.Count, opened.Checklist.ExtraPermissions, opened.Checklist.Settled));
        Assert.Equal("departure_open", await CodeAsync(await ceo.PostAsJsonAsync($"/api/employees/{employee.Id}/departure", new { lastDay = "2026-11-30" })));
        var url = $"/api/departures/{opened.Id}";

        // Nothing closes before the management decides on the account.
        Assert.Equal("not_decided", await CodeAsync(await ceo.PostAsJsonAsync($"{url}/complete", new { })));

        // A handover keeps only part of what the position does, for a bounded time.
        Assert.Equal(HttpStatusCode.BadRequest, (await ceo.PostAsJsonAsync($"{url}/decide",
            new { decision = "Handover", handoverUntil = Now.AddDays(3), permissions = new[] { "treasury.view" } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ceo.PostAsJsonAsync($"{url}/decide",
            new { decision = "Handover", handoverUntil = Now.AddDays(31), permissions = new[] { "services.manage" } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ceo.PostAsJsonAsync($"{url}/decide", new { decision = "Handover" })).StatusCode);
        var decided = await ReadAsync<DepartureView>(await ceo.PostAsJsonAsync($"{url}/decide",
            new { decision = "Handover", handoverUntil = Now.AddDays(3), permissions = new[] { "services.manage" }, note = "تسليم الملفات" }));
        Assert.Equal(DepartureDecision.Handover, decided.Decision);
        Assert.True(decided.AccountActive && !decided.HandoverOver);

        // The account is signed out by the decision; signed in again it holds the narrow scope only.
        leaving = await factory.SignInAsync(email, TestClients.UserPassword);
        var me = await MeAsync(leaving);
        Assert.Equal(["services.manage"], me.Permissions!);
        Assert.NotNull(me.HandoverUntil);
        Assert.Equal(HttpStatusCode.OK, (await leaving.GetAsync("/api/student-services")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await leaving.PostAsJsonAsync("/api/agents", new { })).StatusCode);

        // R09-04 acceptance: when the handover ends, nothing opens any more, even with the session they already had.
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<EverestDbContext>();
            await db.Database.ExecuteSqlAsync($"UPDATE departures SET handover_until = {Now.AddSeconds(-1)} WHERE id = {opened.Id}");
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await leaving.GetAsync("/api/student-services")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await leaving.GetAsync("/api/auth/me")).StatusCode);
        Assert.True((await ReadAsync<DepartureView>(await ceo.GetAsync($"/api/employees/{employee.Id}/departure"))).HandoverOver);

        // It closes only once everything is back and handed on.
        var unsettled = await ceo.PostAsJsonAsync($"{url}/complete", new { });
        Assert.Equal(HttpStatusCode.Conflict, unsettled.StatusCode);
        Assert.Equal("not_settled", await CodeAsync(unsettled));
        await ReadAsync<AssetRow>(await ceo.PostAsJsonAsync($"/api/employee-assets/{laptop.Id}/return", new { }));
        var lost = await ReadAsync<AssetRow>(await ceo.PostAsJsonAsync($"/api/employee-assets/{key.Id}/return", new { note = "ضاع، تبدّل القفل" }));
        Assert.Equal("ضاع، تبدّل القفل", lost.ReturnNote);
        Assert.Equal("already_returned", await CodeAsync(await ceo.PostAsJsonAsync($"/api/employee-assets/{key.Id}/return", new { })));
        Assert.Equal(HttpStatusCode.BadRequest, (await ceo.PostAsJsonAsync($"{url}/reassign-tasks", new { toUserId = leavingId })).StatusCode);
        var handed = await ReadAsync<DepartureView>(await ceo.PostAsJsonAsync($"{url}/reassign-tasks", new { toUserId = successorId }));
        Assert.True(handed.Checklist.Settled);

        var closed = await ReadAsync<DepartureView>(await ceo.PostAsJsonAsync($"{url}/complete", new { note = "تصفية نهائية" }));
        Assert.Equal((DepartureStatus.Completed, false, "تصفية نهائية"), (closed.Status, closed.AccountActive, closed.SettlementNote));
        Assert.Equal("departure_closed", await CodeAsync(await ceo.PostAsJsonAsync($"{url}/decide", new { decision = "Stop" })));

        // The employee is marked as left, what they were given ended, the task moved; their record stays for what they did.
        var profile = await ReadAsync<EmployeeProfile>(await ceo.GetAsync($"/api/employees/{employee.Id}"));
        Assert.Equal((EmployeeStatus.Left, new DateOnly(2026, 11, 30)), (profile.Status, profile.LeftOn));
        Assert.DoesNotContain((await ceo.GetFromJsonAsync<List<ExtraPermissionRow>>("/api/extra-permissions", Json))!, p => p.Id == extra.Id);
        Assert.Contains((await successor.GetFromJsonAsync<List<Everest.Api.Tasks.TaskRow>>("/api/tasks", Json))!, t => t.Id == task.Id);
        Assert.Equal(2, (await ReadAsync<List<AssetRow>>(await ceo.GetAsync(assets))).Count(a => a.ReturnedOn != null));
        Assert.Equal("already_left", await CodeAsync(await ceo.PostAsJsonAsync($"/api/employees/{employee.Id}/departure", new { lastDay = "2026-12-01" })));
    }

    [Fact]
    public async Task Stopping_the_account_ends_access_at_once_and_a_cancelled_departure_gives_it_back()
    {
        var ceo = await factory.AdminAsync();
        var deputy = await factory.NewUserAsync("Admin", position: "Deputy");
        var leaving = await factory.NewUserAsync("Staff", position: "SalesConsultant");
        var leavingId = (await MeAsync(leaving)).Id;
        var employee = await EmployeeAsync(ceo, leavingId);
        var opened = await OpenAsync(ceo, employee.Id);
        var url = $"/api/departures/{opened.Id}";

        // Only the management decides, and nobody on their own account.
        Assert.Equal(HttpStatusCode.Forbidden, (await leaving.PostAsJsonAsync($"{url}/decide", new { decision = "Stop" })).StatusCode);
        var own = await OpenAsync(ceo, (await EmployeeAsync(ceo, (await MeAsync(deputy)).Id)).Id);
        Assert.Equal("own_departure", await CodeAsync(await deputy.PostAsJsonAsync($"/api/departures/{own.Id}/decide", new { decision = "Stop" })));
        Assert.Contains((await deputy.GetFromJsonAsync<List<DepartureView>>("/api/departures", Json))!, d => d.Id == opened.Id);

        var stopped = await ReadAsync<DepartureView>(await deputy.PostAsJsonAsync($"{url}/decide", new { decision = "Stop", note = "فوري" }));
        Assert.Equal((DepartureDecision.Stop, false), (stopped.Decision, stopped.AccountActive));
        Assert.Equal(HttpStatusCode.Unauthorized, (await leaving.GetAsync("/api/auth/me")).StatusCode);

        // They stay after all: a reason is needed, and the account works again.
        Assert.Equal(HttpStatusCode.BadRequest, (await ceo.PostAsJsonAsync($"{url}/cancel", new { })).StatusCode);
        var cancelled = await ReadAsync<DepartureView>(await ceo.PostAsJsonAsync($"{url}/cancel", new { note = "تراجع عن الاستقالة" }));
        Assert.Equal((DepartureStatus.Cancelled, true), (cancelled.Status, cancelled.AccountActive));
        Assert.True((await ceo.GetFromJsonAsync<List<UserSummary>>("/api/users", Json))!.Single(u => u.Id == leavingId).IsActive);
        Assert.Equal(EmployeeStatus.Active, (await ReadAsync<EmployeeProfile>(await ceo.GetAsync($"/api/employees/{employee.Id}"))).Status);
    }

    [Fact]
    public async Task A_managers_leaving_is_the_ceos_to_handle_and_nobody_handles_their_own()
    {
        var ceo = await factory.AdminAsync();
        var deputy = await factory.NewUserAsync("Admin", position: "Deputy");
        var manager = await factory.NewUserAsync("Staff", position: "AdmissionsManager");
        var otherCeo = await factory.NewUserAsync("Admin", position: "Ceo");
        var managerRecord = await EmployeeAsync(ceo, (await MeAsync(manager)).Id);
        var ceoRecord = await EmployeeAsync(ceo, (await MeAsync(otherCeo)).Id);
        var deputyRecord = await EmployeeAsync(ceo, (await MeAsync(deputy)).Id);
        var plain = await EmployeeAsync(ceo, (await MeAsync(await factory.NewUserAsync("Staff", position: "Marketing"))).Id);
        var leaving = new { lastDay = "2026-11-30", reason = "استقالة" };
        Task<HttpResponseMessage> Open(HttpClient by, Guid employeeId) => by.PostAsJsonAsync($"/api/employees/{employeeId}/departure", leaving);
        async Task<bool> MayHandle(HttpClient by, Guid employeeId) =>
            (await ReadAsync<EmployeeProfile>(await by.GetAsync($"/api/employees/{employeeId}"))).CanHandleLeaving;

        // R11-01: what happens to a manager's account, or the CEO's, is the CEO's alone, here as on the accounts page.
        Assert.Equal("ceo_only", await CodeAsync(await Open(deputy, managerRecord.Id)));
        Assert.Equal("ceo_only", await CodeAsync(await Open(deputy, ceoRecord.Id)));
        Assert.False(await MayHandle(deputy, managerRecord.Id));
        Assert.True(await MayHandle(ceo, managerRecord.Id));
        Assert.True(await MayHandle(deputy, plain.Id));

        var opened = await OpenAsync(ceo, managerRecord.Id);
        var url = $"/api/departures/{opened.Id}";
        Assert.Equal("ceo_only", await CodeAsync(await deputy.PostAsJsonAsync($"{url}/decide", new { decision = "Stop" })));
        Assert.Equal("ceo_only", await CodeAsync(await deputy.PostAsJsonAsync($"{url}/decide",
            new { decision = "Handover", handoverUntil = Now.AddDays(3), permissions = Array.Empty<string>() })));
        Assert.Equal("ceo_only", await CodeAsync(await deputy.PostAsJsonAsync($"{url}/cancel", new { note = "تراجع" })));
        Assert.Equal(HttpStatusCode.OK, (await manager.GetAsync("/api/auth/me")).StatusCode);

        // Once the CEO stopped it, the deputy neither closes it nor gives the account back by calling it off.
        await ReadAsync<DepartureView>(await ceo.PostAsJsonAsync($"{url}/decide", new { decision = "Stop" }));
        Assert.Equal("ceo_only", await CodeAsync(await deputy.PostAsJsonAsync($"{url}/complete", new { })));
        Assert.Equal("ceo_only", await CodeAsync(await deputy.PostAsJsonAsync($"{url}/cancel", new { note = "تراجع" })));
        Assert.False((await ceo.GetFromJsonAsync<List<UserSummary>>("/api/users", Json))!.Single(u => u.Id == opened.UserId).IsActive);
        await ReadAsync<DepartureView>(await ceo.PostAsJsonAsync($"{url}/complete", new { }));

        // Nor by the back door: a departure decided on a record without an account, and the manager's account put on
        // it afterwards. The record keeps its account while its departure is open.
        var free = await factory.NewUserAsync("Staff", position: "SalesManager");
        var freeId = (await MeAsync(free)).Id;
        var empty = await EmployeeAsync(ceo, null);
        var parked = await OpenAsync(deputy, empty.Id);
        await ReadAsync<DepartureView>(await deputy.PostAsJsonAsync($"/api/departures/{parked.Id}/decide", new { decision = "Stop" }));
        var swap = await deputy.PutAsJsonAsync($"/api/employees/{empty.Id}", new
        {
            fullName = empty.FullName, jobTitle = "موظف", department = "Admissions", phone = "+90 555 000 00 00",
            hiredOn = "2025-01-01", annualLeaveDays = 14, userId = freeId,
        });
        Assert.Equal(HttpStatusCode.Conflict, swap.StatusCode);
        Assert.Equal("departure_open", await CodeAsync(swap));
        Assert.Equal(HttpStatusCode.OK, (await free.GetAsync("/api/auth/me")).StatusCode);
        // And with the account on the record first, the deputy doesn't get to start it.
        var linked = await EmployeeAsync(ceo, freeId);
        Assert.Equal("ceo_only", await CodeAsync(await Open(deputy, linked.Id)));

        // Nobody starts, decides, closes or calls off their own leaving.
        Assert.Equal("own_departure", await CodeAsync(await Open(deputy, deputyRecord.Id)));
        Assert.False(await MayHandle(deputy, deputyRecord.Id));
        var own = await OpenAsync(ceo, deputyRecord.Id);
        var mine = $"/api/departures/{own.Id}";
        var laptop = await ReadAsync<AssetRow>(await ceo.PostAsJsonAsync($"/api/employees/{deputyRecord.Id}/assets",
            new { kind = "Device", name = "Laptop" }), HttpStatusCode.Created);
        Assert.Equal("own_asset", await CodeAsync(await deputy.PostAsJsonAsync($"/api/employee-assets/{laptop.Id}/return", new { })));
        Assert.Equal("own_departure", await CodeAsync(await deputy.PostAsJsonAsync($"{mine}/decide", new { decision = "Stop" })));
        Assert.Equal("own_departure", await CodeAsync(await deputy.PostAsJsonAsync($"{mine}/cancel", new { note = "باقي" })));
        await ReadAsync<DepartureView>(await ceo.PostAsJsonAsync($"{mine}/decide",
            new { decision = "Handover", handoverUntil = Now.AddDays(3), permissions = Array.Empty<string>() }));
        Assert.Equal(DepartureStatus.Open, (await ReadAsync<DepartureView>(await ceo.GetAsync($"/api/employees/{deputyRecord.Id}/departure"))).Status);
        await ReadAsync<DepartureView>(await ceo.PostAsJsonAsync($"{mine}/cancel", new { note = "باقي بالشركة" }));
    }

    [Fact]
    public async Task A_leaving_deputy_in_a_handover_is_no_longer_the_management()
    {
        var ceo = await factory.AdminAsync();
        var (deputy, email) = await factory.NewUserWithEmailAsync("Admin", position: "Deputy");
        var record = await EmployeeAsync(ceo, (await MeAsync(deputy)).Id);
        var someone = await EmployeeAsync(ceo, null);
        var opened = await OpenAsync(ceo, record.Id);
        var url = $"/api/departures/{opened.Id}";
        Assert.Equal(("Admin", true), ((await MeAsync(deputy)).Role, (await MeAsync(deputy)).IsHr));
        Task<Everest.Api.Dashboard.DashboardResponse?> HomeAsync(HttpClient client) =>
            client.GetFromJsonAsync<Everest.Api.Dashboard.DashboardResponse>("/api/dashboard", Json);
        Assert.NotNull((await HomeAsync(deputy))!.Employees);
        // What is announced to the management, or to whoever holds a permission, reaches the deputy.
        var deputyId = (await MeAsync(deputy)).Id;
        async Task<bool> ToldOfLeavingAsync(Guid employeeId) =>
            (await deputy.GetFromJsonAsync<Everest.Api.Notifications.NotificationsResponse>("/api/notifications", Json))!.Items
                .Any(n => n.Type == NotificationType.DepartureOpened && n.Link == $"/employees/{employeeId}");
        Task<(bool Agents, bool Reports)> HoldsAsync() => factory.WithDbAsync(async db => (
            await db.HoldersOf(Permissions.ManageAgents).AnyAsync(u => u.Id == deputyId),
            await db.HoldersOf(Permissions.ViewReports).AnyAsync(u => u.Id == deputyId)));
        var before = await EmployeeAsync(ceo, null);
        await OpenAsync(ceo, before.Id);
        Assert.True(await ToldOfLeavingAsync(before.Id));
        Assert.Equal((true, true), await HoldsAsync());

        await ReadAsync<DepartureView>(await ceo.PostAsJsonAsync($"{url}/decide",
            new { decision = "Handover", handoverUntil = Now.AddDays(3), permissions = new[] { "agents.manage" } }));
        deputy = await factory.SignInAsync(email, TestClients.UserPassword);

        // R09-04: the handover leaves what the CEO named and nothing of the role: no management screens, no HR.
        var me = await MeAsync(deputy);
        Assert.Equal(["agents.manage"], me.Permissions!);
        Assert.Equal(("Staff", false), (me.Role, me.IsHr));
        Assert.Equal(HttpStatusCode.Forbidden, (await deputy.GetAsync("/api/employees")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await deputy.GetAsync($"/api/employees/{someone.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await deputy.GetAsync("/api/departures")).StatusCode);
        Assert.Empty((await deputy.GetFromJsonAsync<List<PendingLeave>>("/api/leave-requests/pending", Json))!);
        // The home page has the employees' numbers and their leave for the management only.
        Assert.Null((await HomeAsync(deputy))!.Employees);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await deputy.PostAsJsonAsync($"/api/employees/{someone.Id}/departure", new { lastDay = "2026-11-30" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await deputy.PutAsJsonAsync("/api/calendar/weekend", new { weekendDays = new[] { "Friday", "Saturday" } })).StatusCode);

        // Nor are they told what the management is told, or what goes to a permission that wasn't named.
        var after = await EmployeeAsync(ceo, null);
        await OpenAsync(ceo, after.Id);
        Assert.False(await ToldOfLeavingAsync(after.Id));
        Assert.Equal((true, false), await HoldsAsync());

        // They don't get it all back by calling off their own leaving.
        Assert.Equal(HttpStatusCode.Forbidden, (await deputy.PostAsJsonAsync($"{url}/cancel", new { note = "باقي" })).StatusCode);
        Assert.Equal(DepartureStatus.Open, (await ReadAsync<DepartureView>(await ceo.GetAsync($"/api/employees/{record.Id}/departure"))).Status);

        // What the CEO named still works, across the company as before.
        Assert.Equal(HttpStatusCode.OK, (await deputy.GetAsync("/api/agents")).StatusCode);
        await ReadAsync<DepartureView>(await ceo.PostAsJsonAsync($"{url}/cancel", new { note = "باقي بالشركة" }));
    }

    [Fact]
    public async Task In_a_handover_an_account_changes_only_what_was_named_and_its_own_things()
    {
        var ceo = await factory.AdminAsync();
        var (leaving, email) = await factory.NewUserWithEmailAsync("Staff", position: "AdmissionsOfficer");
        var record = await EmployeeAsync(ceo, (await MeAsync(leaving)).Id, department: "HumanResources");
        var details = new { firstName = "طالب", lastName = "تسليم", nationality = (string?)null, passportNumber = TestPapers.NewPassport(), passportCountry = "SY", phone = "+90 100", email = (string?)null, agentId = (Guid?)null };
        var student = await ReadAsync<Everest.Api.Students.StudentProfile>(await ceo.PostAsJsonAsync("/api/students", details), HttpStatusCode.Created);
        await factory.MakeResponsibleAsync(leaving, student.Id);
        var opened = await OpenAsync(ceo, record.Id);
        var url = $"/api/departures/{opened.Id}";
        var weekend = new { weekendDays = new[] { "Friday", "Saturday" } };
        // Before the decision the account is as it was: HR by its department.
        Assert.True((await MeAsync(leaving)).IsHr);

        async Task<HttpClient> HandoverAsync(params string[] permissions)
        {
            await ReadAsync<DepartureView>(await ceo.PostAsJsonAsync($"{url}/decide",
                new { decision = "Handover", handoverUntil = Now.AddDays(3), permissions }));
            return await factory.SignInAsync(email, TestClients.UserPassword);
        }

        // Named: changing students' details. It works, on a route that checks it inside.
        leaving = await HandoverAsync("students.edit");
        Assert.Equal(HttpStatusCode.OK, (await leaving.PutAsJsonAsync($"/api/students/{student.Id}", details with { phone = "+90 200" })).StatusCode);

        // Not named: nothing is changed, whatever the role, the department or being responsible for the student allowed.
        leaving = await HandoverAsync();
        var me = await MeAsync(leaving);
        Assert.Empty(me.Permissions!);
        Assert.False(me.IsHr);
        Assert.Equal("handover_scope", await CodeAsync(await leaving.PutAsJsonAsync($"/api/students/{student.Id}", details with { phone = "+90 300" })));
        Assert.Equal("handover_scope", await CodeAsync(await leaving.PostAsJsonAsync("/api/students", details)));
        Assert.Equal("handover_scope", await CodeAsync(await leaving.PostAsJsonAsync($"/api/students/{student.Id}/applications/batch", new { })));
        Assert.Equal("handover_scope", await CodeAsync(await leaving.PostAsJsonAsync("/api/documents", new { })));
        Assert.Equal("handover_scope", await CodeAsync(await leaving.PostAsJsonAsync("/api/tasks", new { })));
        Assert.Equal(HttpStatusCode.Forbidden, (await leaving.PutAsJsonAsync("/api/calendar/weekend", weekend)).StatusCode);
        Assert.Equal("+90 200", (await ReadAsync<Everest.Api.Students.StudentProfile>(await ceo.GetAsync($"/api/students/{student.Id}"))).Phone);

        // They still see their work, and their own things go on: attendance, leave, notifications.
        Assert.Equal(HttpStatusCode.OK, (await leaving.GetAsync($"/api/students/{student.Id}")).StatusCode);
        Assert.False((await ReadAsync<Everest.Api.Students.StudentProfile>(await leaving.GetAsync($"/api/students/{student.Id}"))).CanEdit);
        Assert.Equal(HttpStatusCode.NoContent, (await leaving.PostAsync("/api/notifications/read-all", null)).StatusCode);
        Assert.NotEqual(HttpStatusCode.Forbidden, (await leaving.PostAsync("/api/me/attendance/check-in", null)).StatusCode);
        Assert.NotEqual(HttpStatusCode.Forbidden,
            (await leaving.PostAsJsonAsync("/api/me/leave", new { type = "Annual", startsOn = "2026-11-20", endsOn = "2026-11-20" })).StatusCode);
        await ReadAsync<DepartureView>(await ceo.PostAsJsonAsync($"{url}/cancel", new { note = "باقي بالشركة" }));
    }

    private static async Task<Everest.Api.Treasury.ObligationRow> MoneyAsync(HttpClient finance, Guid userId, string direction, decimal amount) =>
        await ReadAsync<Everest.Api.Treasury.ObligationRow>(await finance.PostAsJsonAsync("/api/treasury/obligations", new
        {
            kind = "Debt",
            direction,
            partyKind = "Employee",
            partyId = userId,
            amount,
            currency = "USD",
            reason = direction == "OwedToUs" ? "سلفة على الراتب" : "مصروف دفعه من جيبه",
            costCentreId = direction == "OwedByUs" ? await TestMoney.GeneralCentreAsync(finance) : (Guid?)null,
            spendingClass = direction == "OwedByUs" ? "Variable" : null,
        }), HttpStatusCode.Created);

    [Fact]
    public async Task What_a_leaving_employee_owes_the_company_holds_the_close()
    {
        var ceo = await factory.AdminAsync();
        var deputy = await factory.NewUserAsync("Admin", position: "Deputy");
        var finance = await factory.NewUserAsync("Staff", position: "FinanceOfficer");
        var leavingId = (await MeAsync(await factory.NewUserAsync("Staff", position: "Marketing"))).Id;
        var employee = await EmployeeAsync(ceo, leavingId, "Marketing");
        var url = $"/api/departures/{(await OpenAsync(ceo, employee.Id)).Id}";
        await ReadAsync<DepartureView>(await deputy.PostAsJsonAsync($"{url}/decide", new { decision = "Stop" }));
        async Task<DepartureView> ViewAsync() => await ReadAsync<DepartureView>(await deputy.GetAsync($"/api/employees/{employee.Id}/departure"));

        // They took 300 ahead of their pay, and the company owes them 120 they paid out of their pocket.
        var taken = await MoneyAsync(finance, leavingId, "OwedToUs", 300);
        var due = await MoneyAsync(finance, leavingId, "OwedByUs", 120);

        // R09-04: the settlement shows both, and what they owe holds the close. What they are owed holds nothing.
        var list = (await ViewAsync()).Checklist;
        Assert.Equal((1, false), (list.OwesCompany, list.Settled));
        Assert.Equal((taken.Id, 300m), (list.OwedByThem!.Single().Id, list.OwedByThem!.Single().Balance));
        Assert.Equal((due.Id, 120m), (list.OwedToThem!.Single().Id, list.OwedToThem!.Single().Balance));
        var refused = await deputy.PostAsJsonAsync($"{url}/complete", new { note = "تصفية" });
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("not_settled", await CodeAsync(refused));

        // Set against what the company owes them, 180 is still theirs to pay back.
        await ReadAsync<Everest.Api.Treasury.AllocationRow>(
            await finance.PostAsync("/api/treasury/allocations", ObligationTests.Allocate(due.Id, 120, source: taken.Id)), HttpStatusCode.Created);
        list = (await ViewAsync()).Checklist;
        Assert.Equal((1, 180m, 0, false), (list.OwesCompany, list.OwedByThem!.Single().Balance, list.OwedToThem!.Count, list.Settled));
        Assert.Equal("not_settled", await CodeAsync(await deputy.PostAsJsonAsync($"{url}/complete", new { note = "تصفية" })));

        // They bring the rest: nothing holds it any more.
        var safe = await ObligationTests.SafeAsync(ceo, await ObligationTests.IdOfAsync(finance), 0);
        var receipt = await ObligationTests.MoveAsync(finance, "Receipt", safe.Id, 180);
        await ReadAsync<Everest.Api.Treasury.AllocationRow>(
            await finance.PostAsync("/api/treasury/allocations", ObligationTests.Allocate(taken.Id, 180, movement: receipt.Id)), HttpStatusCode.Created);
        list = (await ViewAsync()).Checklist;
        Assert.Equal((0, 0, true), (list.OwesCompany, list.OwedByThem!.Count, list.Settled));
        var closed = await ReadAsync<DepartureView>(await deputy.PostAsJsonAsync($"{url}/complete", new { note = "تصفية نهائية" }));
        Assert.Equal(DepartureStatus.Completed, closed.Status);
    }

    [Fact]
    public async Task Only_the_ceo_lets_an_employee_go_owing_and_the_debt_stays_in_the_treasury()
    {
        var ceo = await factory.AdminAsync();
        var deputy = await factory.NewUserAsync("Admin", position: "Deputy");
        var finance = await factory.NewUserAsync("Staff", position: "FinanceOfficer");
        var leavingId = (await MeAsync(await factory.NewUserAsync("Staff", position: "Hospitality"))).Id;
        var employee = await EmployeeAsync(ceo, leavingId);
        var url = $"/api/departures/{(await OpenAsync(ceo, employee.Id)).Id}";
        await ReadAsync<DepartureView>(await deputy.PostAsJsonAsync($"{url}/decide", new { decision = "Stop" }));
        var taken = await MoneyAsync(finance, leavingId, "OwedToUs", 300);
        var laptop = await ReadAsync<AssetRow>(await ceo.PostAsJsonAsync($"/api/employees/{employee.Id}/assets", new { kind = "Device", name = "Laptop" }),
            HttpStatusCode.Created);

        // A device still out is nobody's to wave through, and neither is the debt without a written word.
        Assert.Equal("not_settled", await CodeAsync(await ceo.PostAsJsonAsync($"{url}/complete", new { note = "اتفقنا يدفعها بعدين" })));
        await ReadAsync<AssetRow>(await ceo.PostAsJsonAsync($"/api/employee-assets/{laptop.Id}/return", new { }));
        Assert.Equal("not_settled", await CodeAsync(await ceo.PostAsJsonAsync($"{url}/complete", new { })));
        // The deputy doesn't decide that the company waits for its money.
        Assert.Equal("not_settled", await CodeAsync(await deputy.PostAsJsonAsync($"{url}/complete", new { note = "اتفقنا يدفعها بعدين" })));

        var closed = await ReadAsync<DepartureView>(await ceo.PostAsJsonAsync($"{url}/complete", new { note = "اتفقنا يدفعها على قسطين" }));
        Assert.Equal((DepartureStatus.Completed, "اتفقنا يدفعها على قسطين"), (closed.Status, closed.SettlementNote));
        // Nothing was forgiven: it is still owed, under their name.
        var still = await ReadAsync<Everest.Api.Treasury.ObligationView>(await finance.GetAsync($"/api/treasury/obligations/{taken.Id}"));
        Assert.Equal((Everest.Domain.Treasury.ObligationStatus.Open, 300m), (still.Obligation.Status, still.Obligation.Balance));
    }
}
