using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Everest.Api.Auth;
using Everest.Api.Delegations;
using Everest.Api.Employees;
using Everest.Api.Notifications;
using Everest.Api.Tasks;
using Everest.Domain.Access;
using Everest.Domain.Employees;
using Everest.Domain.Notifications;
using Everest.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using static Everest.Api.Tests.PartnersTests;

namespace Everest.Api.Tests;

/// <summary>
/// What an employee holds and their departure file (owner spec R09-04). The test clock is Monday 16 Nov 2026.
/// </summary>
[Collection(ApiCollection.Name)]
public class DeparturesTests(ApiFactory factory)
{
    private static readonly DateTimeOffset Now = FixedTimeProvider.Now;
    private static readonly DateOnly Today = new(2026, 11, 16);

    private static async Task<CurrentUser> MeAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<CurrentUser>("/api/auth/me", Json))!;

    private static async Task<DepartureFile> FileAsync(HttpClient client, Guid id) =>
        (await client.GetFromJsonAsync<DepartureFile>($"/api/departures/{id}", Json))!;

    /// <summary>A company account with an employee record linked to it.</summary>
    private async Task<(HttpClient Client, string Email, Guid UserId, Guid EmployeeId)> EmployeeAsync(
        HttpClient admin, string role, string position, string department = "Sales")
    {
        var (client, email) = await factory.NewUserWithEmailAsync(role, position: position);
        var userId = (await MeAsync(client)).Id;
        var employee = await ReadAsync<EmployeeProfile>(await admin.PostAsJsonAsync("/api/employees", new
        {
            fullName = $"موظف {Guid.NewGuid():N}"[..14],
            jobTitle = "موظف",
            department,
            phone = "+90 555 000 00 00",
            email = (string?)null,
            hiredOn = "2025-01-01",
            annualLeaveDays = 14,
            notes = (string?)null,
            userId,
        }), HttpStatusCode.Created);
        return (client, email, userId, employee.Id);
    }

    private static Task<HttpResponseMessage> OpenAsync(HttpClient client, Guid employeeId, DateOnly? lastDay = null) =>
        client.PostAsJsonAsync($"/api/employees/{employeeId}/departure", new { lastDay = lastDay ?? Today.AddDays(10), reason = "استقالة" });

    private static async Task<TaskRow> TaskAsync(HttpClient client, string title, Guid assigneeId) =>
        await ReadAsync<TaskRow>(await client.PostAsJsonAsync("/api/tasks", new
        {
            title, description = (string?)null, department = "Sales", assigneeId, dueOn = "2026-11-20", priority = "Normal",
            requiresApproval = false, studentId = (Guid?)null, agentId = (Guid?)null,
        }), HttpStatusCode.Created);

    private Task ExpireHandoverAsync(Guid departureId) =>
        factory.WithDbAsync(async db =>
            await db.Database.ExecuteSqlAsync($"UPDATE departures SET handover_until = {Now.AddSeconds(-1)} WHERE id = {departureId}"));

    [Fact]
    public async Task Hr_tracks_what_an_employee_holds_and_it_stays_on_record_once_given_back()
    {
        var ceo = await factory.AdminAsync();
        var (staff, _, _, employeeId) = await EmployeeAsync(ceo, "Staff", "SalesConsultant");
        var (hr, _, hrUserId, _) = await EmployeeAsync(ceo, "Staff", "Employee", "HumanResources");
        var assets = $"/api/employees/{employeeId}/assets";

        // HR and the management only; an employee doesn't open anyone's list.
        Assert.Equal(HttpStatusCode.Forbidden, (await staff.GetAsync(assets)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await hr.GetAsync($"/api/employees/{Guid.NewGuid()}/assets")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await hr.PostAsJsonAsync(assets, new { kind = "Device", name = " " })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await hr.PostAsJsonAsync(assets, new { kind = "Car", name = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await hr.PostAsJsonAsync(assets, new { kind = "Device", name = "x", givenOn = Today.AddDays(1) })).StatusCode);

        var laptop = await ReadAsync<AssetRow>(
            await hr.PostAsJsonAsync(assets, new { kind = "Device", name = "لابتوب", identifier = "SN-778", givenOn = Today.AddDays(-30) }),
            HttpStatusCode.Created);
        var portal = await ReadAsync<AssetRow>(
            await hr.PostAsJsonAsync(assets, new { kind = "Account", name = "بوابة الجامعة", identifier = "sara@uni" }), HttpStatusCode.Created);
        Assert.True(laptop.IsHeld);
        Assert.Equal(Today, portal.GivenOn);

        var changed = await ReadAsync<AssetRow>(await hr.PutAsJsonAsync(
            $"/api/employee-assets/{laptop.Id}", new { kind = "Device", name = "لابتوب Dell", identifier = "SN-778", note = "مع الشاحن" }));
        Assert.Equal(("لابتوب Dell", "مع الشاحن"), (changed.Name, changed.Note));

        // Given back: not before it was handed over, not in the future, and only once.
        var back = $"/api/employee-assets/{laptop.Id}/return";
        Assert.Equal(HttpStatusCode.BadRequest, (await hr.PostAsJsonAsync(back, new { returnedOn = Today.AddDays(-31) })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await hr.PostAsJsonAsync(back, new { returnedOn = Today.AddDays(1) })).StatusCode);
        var returned = await ReadAsync<AssetRow>(await hr.PostAsJsonAsync(back, new { note = "سليم" }));
        Assert.Equal((false, Today, "سليم", hrUserId), (returned.IsHeld, returned.ReturnedOn, returned.ReturnNote, returned.ReturnedTo!.Id));
        Assert.Equal("already_returned", await CodeAsync(await hr.PostAsJsonAsync(back, new { })));
        Assert.Equal("already_returned", await CodeAsync(
            await hr.PutAsJsonAsync($"/api/employee-assets/{laptop.Id}", new { kind = "Device", name = "x" })));

        // What they still hold comes first; what was given back stays, with who took it.
        var list = (await ceo.GetFromJsonAsync<List<AssetRow>>(assets, Json))!;
        Assert.Equal([portal.Id, laptop.Id], list.Select(a => a.Id));
        Assert.False(string.IsNullOrEmpty(list[1].ReturnedTo!.Name));
    }

    [Fact]
    public async Task A_handover_is_narrow_and_when_it_ends_the_account_is_out_even_from_an_open_session()
    {
        var ceo = await factory.AdminAsync();
        var (manager, email, managerId, employeeId) = await EmployeeAsync(ceo, "Staff", "SalesManager");
        var (hr, _, _, _) = await EmployeeAsync(ceo, "Staff", "Employee", "HumanResources");
        var colleague = await factory.NewUserAsync("Staff", position: "SalesConsultant");
        var colleagueId = (await MeAsync(colleague)).Id;

        var laptop = await ReadAsync<AssetRow>(
            await hr.PostAsJsonAsync($"/api/employees/{employeeId}/assets", new { kind = "Device", name = "لابتوب" }), HttpStatusCode.Created);
        var theirs = await TaskAsync(ceo, "متابعة عميل", managerId);
        var made = await TaskAsync(manager, "مهمة أنشأها المغادر", colleagueId);

        // HR opens the file; one at a time, and never before the hire date.
        Assert.Equal(HttpStatusCode.Forbidden, (await colleague.PostAsJsonAsync($"/api/employees/{employeeId}/departure", new { lastDay = Today })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await OpenAsync(hr, employeeId, new DateOnly(2024, 12, 31))).StatusCode);
        var file = await ReadAsync<DepartureFile>(await OpenAsync(hr, employeeId), HttpStatusCode.Created);
        Assert.Equal("departure_open", await CodeAsync(await OpenAsync(hr, employeeId)));
        Assert.Equal((DepartureStatus.Open, DepartureDecision.Pending, false), (file.Status, file.Decision, file.CanDecide));
        Assert.Equal(["decision_pending", "assets_held", "tasks_open"], file.Blockers);
        Assert.Equal(theirs.Id, Assert.Single(file.OpenTasks).Id);
        Assert.Contains("grants.view", file.HandoverOptions);

        // Until the management decides, nothing changes for the account. HR doesn't decide; the management does.
        Assert.Equal(HttpStatusCode.OK, (await manager.GetAsync("/api/leads")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await hr.PostAsJsonAsync($"/api/departures/{file.Id}/stop", new { })).StatusCode);
        Assert.True((await FileAsync(ceo, file.Id)).CanDecide);
        var early = await ceo.PostAsJsonAsync($"/api/departures/{file.Id}/complete", new { });
        Assert.Equal(HttpStatusCode.Conflict, early.StatusCode);
        Assert.Equal("not_settled", await CodeAsync(early));

        // The handover keeps only part of what the position may do, for a limited time.
        var handover = $"/api/departures/{file.Id}/handover";
        Assert.Equal(HttpStatusCode.BadRequest,
            (await ceo.PostAsJsonAsync(handover, new { until = Now.AddDays(3), permissions = new[] { "treasury.view" } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await ceo.PostAsJsonAsync(handover, new { until = Now.AddDays(31), permissions = new[] { "grants.view" } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await ceo.PostAsJsonAsync(handover, new { until = Now.AddMinutes(-1), permissions = new[] { "grants.view" } })).StatusCode);
        var decided = await ReadAsync<DepartureFile>(
            await ceo.PostAsJsonAsync(handover, new { until = Now.AddDays(3), permissions = new[] { "grants.view" }, note = "تسليم المنح" }));
        Assert.Equal((DepartureDecision.Handover, true, false), (decided.Decision, decided.InHandover, decided.AccessBlocked));
        Assert.Equal(["grants.view"], decided.HandoverPermissions);

        // Narrow, on the very next request of the session that was already open.
        Assert.Equal(HttpStatusCode.OK, (await manager.GetAsync("/api/grants")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.GetAsync("/api/leads")).StatusCode);
        var me = await MeAsync(manager);
        Assert.Equal(["grants.view"], me.Permissions!);
        Assert.Equal(Now.AddDays(3), me.HandoverUntil);

        // R09-04 acceptance: the handover's end shuts the account out, even from a link it had open before.
        await ExpireHandoverAsync(file.Id);
        Assert.Equal(HttpStatusCode.Unauthorized, (await manager.GetAsync("/api/grants")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await manager.GetAsync("/api/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await manager.GetAsync($"/api/files/{Guid.NewGuid()}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await manager.GetAsync($"/api/tasks")).StatusCode);
        var signIn = await factory.NewClient().PostAsJsonAsync("/api/auth/login", new { email, password = TestClients.UserPassword });
        Assert.Equal((HttpStatusCode.Unauthorized, "invalid_credentials"), (signIn.StatusCode, await CodeAsync(signIn)));
        var expired = await FileAsync(hr, file.Id);
        Assert.Equal((true, false), (expired.AccessBlocked, expired.InHandover));

        // It closes only when everything was given back and the open work handed over.
        var notYet = await ceo.PostAsJsonAsync($"/api/departures/{file.Id}/complete", new { });
        Assert.Equal("not_settled", await CodeAsync(notYet));
        await ReadAsync<AssetRow>(await hr.PostAsJsonAsync($"/api/employee-assets/{laptop.Id}/return", new { }));
        var reassign = $"/api/departures/{file.Id}/tasks/reassign";
        Assert.Equal(HttpStatusCode.BadRequest, (await hr.PostAsJsonAsync(reassign, new { toUserId = managerId })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await hr.PostAsJsonAsync(reassign, new { toUserId = colleagueId, taskIds = new[] { made.Id } })).StatusCode);
        var handed = await ReadAsync<DepartureFile>(await hr.PostAsJsonAsync(reassign, new { toUserId = colleagueId }));
        Assert.Empty(handed.OpenTasks);
        Assert.Empty(handed.Blockers);

        var closed = await ReadAsync<DepartureFile>(await ceo.PostAsJsonAsync($"/api/departures/{file.Id}/complete", new { note = "تمت التصفية" }));
        Assert.Equal((DepartureStatus.Completed, "تمت التصفية", false), (closed.Status, closed.SettlementNote, closed.CanDecide));
        Assert.NotNull(closed.ClosedBy);
        Assert.Equal("already_closed", await CodeAsync(await ceo.PostAsJsonAsync($"/api/departures/{file.Id}/stop", new { })));
        Assert.Equal("already_left", await CodeAsync(await OpenAsync(hr, employeeId)));

        // The employee left on their last day, the account is off for good, and their name stays on what they did.
        var profile = (await ceo.GetFromJsonAsync<EmployeeProfile>($"/api/employees/{employeeId}", Json))!;
        Assert.Equal((EmployeeStatus.Left, Today.AddDays(10)), (profile.Status, profile.LeftOn));
        Assert.False(await factory.WithDbAsync(db => db.Users.Where(u => u.Id == managerId).Select(u => u.IsActive).SingleAsync()));
        Assert.Equal(HttpStatusCode.Unauthorized, (await manager.GetAsync("/api/auth/me")).StatusCode);
        var tasks = (await ceo.GetFromJsonAsync<List<TaskRow>>("/api/tasks?view=All&filter=All", Json))!;
        Assert.Equal(managerId, tasks.Single(t => t.Id == made.Id).CreatedBy.Id);
        Assert.False(string.IsNullOrEmpty(tasks.Single(t => t.Id == made.Id).CreatedBy.Name));
        Assert.Equal(colleagueId, tasks.Single(t => t.Id == theirs.Id).Assignee!.Id);
        Assert.Contains((await hr.GetFromJsonAsync<List<DepartureRow>>("/api/departures?status=Completed", Json))!, d => d.Id == file.Id);
        Assert.DoesNotContain((await hr.GetFromJsonAsync<List<DepartureRow>>("/api/departures?status=Open", Json))!, d => d.Id == file.Id);
    }

    [Fact]
    public async Task Stopping_shuts_the_account_and_what_it_lent_at_once_and_cancelling_brings_it_back()
    {
        var ceo = await factory.AdminAsync();
        var (manager, email, _, employeeId) = await EmployeeAsync(ceo, "Staff", "SalesManager");
        var consultant = await factory.NewUserAsync("Staff", position: "SalesConsultant");
        var consultantId = (await MeAsync(consultant)).Id;

        // The manager lent part of their work before leaving.
        var lent = await ReadAsync<DelegationRow>(await manager.PostAsJsonAsync("/api/delegations", new
        {
            delegateId = consultantId, permissions = new[] { "grants.view" }, reason = "إجازة", endsAt = Now.AddDays(7),
        }), HttpStatusCode.Created);
        await ReadAsync<DelegationRow>(await ceo.PostAsJsonAsync($"/api/delegations/{lent.Id}/approve", new { }));
        Assert.Equal(HttpStatusCode.OK, (await consultant.GetAsync("/api/grants")).StatusCode);

        var file = await ReadAsync<DepartureFile>(await OpenAsync(ceo, employeeId), HttpStatusCode.Created);
        var stopped = await ReadAsync<DepartureFile>(await ceo.PostAsJsonAsync($"/api/departures/{file.Id}/stop", new { note = "فوراً" }));
        Assert.Equal((DepartureDecision.Stop, true, "فوراً"), (stopped.Decision, stopped.AccessBlocked, stopped.DecisionNote));
        Assert.NotNull(stopped.DecidedBy);

        // At once, for the open session and for a new sign-in; and nothing they lent keeps working.
        Assert.Equal(HttpStatusCode.Unauthorized, (await manager.GetAsync("/api/grants")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await factory.NewClient().PostAsJsonAsync("/api/auth/login", new { email, password = TestClients.UserPassword })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await consultant.GetAsync("/api/grants")).StatusCode);
        var delegation = (await ceo.GetFromJsonAsync<List<DelegationRow>>("/api/delegations", Json))!.Single(d => d.Id == lent.Id);
        Assert.Equal(DelegationStatus.Revoked, delegation.Status);

        // The employee stays after all: a reason is needed, and the account works as before.
        Assert.Equal(HttpStatusCode.BadRequest, (await ceo.PostAsJsonAsync($"/api/departures/{file.Id}/cancel", new { })).StatusCode);
        var cancelled = await ReadAsync<DepartureFile>(await ceo.PostAsJsonAsync($"/api/departures/{file.Id}/cancel", new { note = "سحب الاستقالة" }));
        Assert.Equal((DepartureStatus.Cancelled, false), (cancelled.Status, cancelled.AccessBlocked));
        var back = await factory.SignInAsync(email, TestClients.UserPassword);
        Assert.Equal(HttpStatusCode.OK, (await back.GetAsync("/api/leads")).StatusCode);
        Assert.Equal(EmployeeStatus.Active, (await ceo.GetFromJsonAsync<EmployeeProfile>($"/api/employees/{employeeId}", Json))!.Status);
        await ReadAsync<DepartureFile>(await OpenAsync(ceo, employeeId), HttpStatusCode.Created);
    }

    [Fact]
    public async Task A_leaving_manager_no_longer_acts_as_the_management_and_nobody_decides_their_own_departure()
    {
        var ceo = await factory.AdminAsync();
        var (deputy, _, _, employeeId) = await EmployeeAsync(ceo, "Admin", "Deputy", "Management");
        Assert.Equal(HttpStatusCode.OK, (await deputy.GetAsync("/api/employees")).StatusCode);

        // The deputy may open their own file, but the decision is someone else's.
        var file = await ReadAsync<DepartureFile>(await OpenAsync(deputy, employeeId), HttpStatusCode.Created);
        Assert.False(file.CanDecide);
        foreach (var (action, body) in new (string, object)[]
                 {
                     ("stop", new { }), ("handover", new { until = Now.AddDays(1) }), ("complete", new { }), ("cancel", new { note = "x" }),
                 })
        {
            var own = await deputy.PostAsJsonAsync($"/api/departures/{file.Id}/{action}", body);
            Assert.Equal((HttpStatusCode.Forbidden, "own_departure"), (own.StatusCode, await CodeAsync(own)));
        }

        // What stays with the management is never part of a handover.
        Assert.Equal(HttpStatusCode.BadRequest, (await ceo.PostAsJsonAsync(
            $"/api/departures/{file.Id}/handover", new { until = Now.AddDays(1), permissions = new[] { "users.manage" } })).StatusCode);
        await ReadAsync<DepartureFile>(await ceo.PostAsJsonAsync(
            $"/api/departures/{file.Id}/handover", new { until = Now.AddDays(1), permissions = new[] { "treasury.view" } }));

        // During the handover: an employee's access at most, with the named scope only.
        var me = await MeAsync(deputy);
        Assert.Equal(("Staff", false), (me.Role, me.IsHr));
        Assert.Equal(["treasury.view"], me.Permissions!);
        Assert.Equal(HttpStatusCode.OK, (await deputy.GetAsync("/api/treasury")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await deputy.GetAsync("/api/employees")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await deputy.GetAsync("/api/users")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await deputy.GetAsync($"/api/departures/{file.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await deputy.GetAsync("/api/payroll/months/2026-11")).StatusCode);

        await ExpireHandoverAsync(file.Id);
        Assert.Equal(HttpStatusCode.Unauthorized, (await deputy.GetAsync("/api/treasury")).StatusCode);
    }

    [Fact]
    public async Task Company_money_they_hold_and_a_missing_account_are_handled()
    {
        var ceo = await factory.AdminAsync();
        var (_, _, custodianId, employeeId) = await EmployeeAsync(ceo, "Staff", "SalesConsultant");
        await TreasuryTests.LocationAsync(ceo, custodianId, 0, "Custody");

        var file = await ReadAsync<DepartureFile>(await OpenAsync(ceo, employeeId), HttpStatusCode.Created);
        Assert.Single(file.CashHeld);
        await ReadAsync<DepartureFile>(await ceo.PostAsJsonAsync($"/api/departures/{file.Id}/stop", new { }));
        var blocked = await ceo.PostAsJsonAsync($"/api/departures/{file.Id}/complete", new { });
        Assert.Equal("not_settled", await CodeAsync(blocked));
        using var json = JsonDocument.Parse(await blocked.Content.ReadAsStringAsync());
        Assert.Equal(["cash_held"], json.RootElement.GetProperty("blockers").EnumerateArray().Select(b => b.GetString()));

        // An employee with no account: nothing to keep for a handover, and stopping just records the decision.
        var noLogin = await ReadAsync<EmployeeProfile>(await ceo.PostAsJsonAsync("/api/employees", new
        {
            fullName = "بلا حساب", jobTitle = "سائق", department = "Management", phone = "+90 555", email = (string?)null,
            hiredOn = "2025-01-01", annualLeaveDays = 14, notes = (string?)null, userId = (Guid?)null,
        }), HttpStatusCode.Created);
        var second = await ReadAsync<DepartureFile>(await OpenAsync(ceo, noLogin.Id, Today), HttpStatusCode.Created);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await ceo.PostAsJsonAsync($"/api/departures/{second.Id}/handover", new { until = Now.AddDays(1) })).StatusCode);
        await ReadAsync<DepartureFile>(await ceo.PostAsJsonAsync($"/api/departures/{second.Id}/stop", new { }));
        var done = await ReadAsync<DepartureFile>(await ceo.PostAsJsonAsync($"/api/departures/{second.Id}/complete", new { }));
        Assert.Equal(DepartureStatus.Completed, done.Status);
        Assert.Equal(HttpStatusCode.NotFound, (await ceo.GetAsync($"/api/departures/{Guid.NewGuid()}")).StatusCode);
    }

    private static async Task<List<NotificationDto>> ToldAsync(HttpClient client, NotificationType type) =>
        (await client.GetFromJsonAsync<NotificationsResponse>("/api/notifications", Json))!.Items.Where(n => n.Type == type).ToList();

    [Fact]
    public async Task The_right_people_are_told_and_leaving_goes_through_the_file()
    {
        var ceo = await factory.AdminAsync();
        var (leaver, _, leaverId, employeeId) = await EmployeeAsync(ceo, "Staff", "SalesConsultant");
        var (hr, _, _, _) = await EmployeeAsync(ceo, "Staff", "Employee", "HumanResources");
        var colleague = await factory.NewUserAsync("Staff", position: "SalesConsultant");
        var colleagueId = (await MeAsync(colleague)).Id;
        await TaskAsync(ceo, "متابعة", leaverId);

        // Someone with an account doesn't just "leave": the management decides on the account first.
        var direct = await ceo.PostAsJsonAsync($"/api/employees/{employeeId}/left", new { leftOn = Today });
        Assert.Equal((HttpStatusCode.Conflict, "departure_required"), (direct.StatusCode, await CodeAsync(direct)));
        var holder = await ReadAsync<EmployeeProfile>(await ceo.PostAsJsonAsync("/api/employees", new
        {
            fullName = "حامل مفتاح", jobTitle = "حارس", department = "Management", phone = "+90 555", email = (string?)null,
            hiredOn = "2025-01-01", annualLeaveDays = 14, notes = (string?)null, userId = (Guid?)null,
        }), HttpStatusCode.Created);
        await ReadAsync<AssetRow>(await ceo.PostAsJsonAsync($"/api/employees/{holder.Id}/assets", new { kind = "Key", name = "مفتاح" }), HttpStatusCode.Created);
        Assert.Equal("departure_required", await CodeAsync(await ceo.PostAsJsonAsync($"/api/employees/{holder.Id}/left", new { leftOn = Today })));

        // HR opens the file: the management is told, the employee's page points to it.
        var file = await ReadAsync<DepartureFile>(await OpenAsync(hr, employeeId), HttpStatusCode.Created);
        var link = $"/departures/{file.Id}";
        var opened = Assert.Single(await ToldAsync(ceo, NotificationType.DepartureOpened), n => n.Link == link);
        Assert.Equal("2026-11-26", opened.Data["date"]);
        Assert.Equal(file.Employee.Name, opened.Data["employee"]);
        Assert.Equal(file.Id, (await ceo.GetFromJsonAsync<EmployeeProfile>($"/api/employees/{employeeId}", Json))!.OpenDepartureId);

        // The decision: HR is told, and the employee how long their account stays.
        await ReadAsync<DepartureFile>(await ceo.PostAsJsonAsync($"{("/api" + link)}/handover", new { until = Now.AddDays(2) }));
        var decided = Assert.Single(await ToldAsync(hr, NotificationType.DepartureDecided), n => n.Link == link);
        Assert.Equal("Handover", decided.Data["decision"]);
        var mine = Assert.Single(await ToldAsync(leaver, NotificationType.DepartureDecided));
        Assert.Equal(("true", null), (mine.Data["mine"], mine.Link));
        Assert.Equal(Now.AddDays(2), DateTimeOffset.Parse(mine.Data["until"], System.Globalization.CultureInfo.InvariantCulture));

        // Whoever gets their tasks is told how many.
        await ReadAsync<DepartureFile>(await hr.PostAsJsonAsync($"/api{link}/tasks/reassign", new { toUserId = colleagueId }));
        var handed = Assert.Single(await ToldAsync(colleague, NotificationType.DepartureTasksHandedOver));
        Assert.Equal(("1", "/tasks"), (handed.Data["count"], handed.Link));
    }
}
