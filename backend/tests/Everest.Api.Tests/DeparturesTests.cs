using System.Net;
using System.Net.Http.Json;
using Everest.Api.Auth;
using Everest.Api.Employees;
using Everest.Api.ExtraPermissions;
using Everest.Api.Users;
using Everest.Domain.Employees;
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

    private static async Task<EmployeeProfile> EmployeeAsync(HttpClient admin, Guid? userId) =>
        await ReadAsync<EmployeeProfile>(await admin.PostAsJsonAsync("/api/employees", new
        {
            fullName = $"موظف {Guid.NewGuid():N}"[..14],
            jobTitle = "موظف",
            department = "Admissions",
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
    public async Task Starting_a_departure_is_a_permission_the_management_gives_and_takes_back_at_any_time()
    {
        var ceo = await factory.AdminAsync();
        var hr = await factory.NewUserAsync("Staff", position: "Employee");
        var hrId = (await MeAsync(hr)).Id;
        var first = await EmployeeAsync(ceo, null);
        var second = await EmployeeAsync(ceo, null);
        var open = new { lastDay = "2026-11-30", reason = "استقالة" };

        // Without it: no list and no start.
        Assert.DoesNotContain("departures.open", (await MeAsync(hr)).Permissions ?? []);
        Assert.Equal(HttpStatusCode.Forbidden, (await hr.GetAsync("/api/departures/candidates")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await hr.PostAsJsonAsync($"/api/employees/{first.Id}/departure", open)).StatusCode);

        // Given: it works on the very next request, with no new sign-in.
        var given = (await ReadAsync<List<ExtraPermissionRow>>(await ceo.PostAsJsonAsync("/api/extra-permissions",
            new { userId = hrId, permissions = new[] { "departures.open" } }), HttpStatusCode.OK)).Single();
        Assert.Contains("departures.open", (await MeAsync(hr)).Permissions ?? []);
        var candidates = (await hr.GetFromJsonAsync<List<DepartureCandidate>>("/api/departures/candidates", Json))!;
        Assert.Contains(candidates, c => c.Id == first.Id && c.Name == first.FullName);
        var opened = await ReadAsync<DepartureView>(await hr.PostAsJsonAsync($"/api/employees/{first.Id}/departure", open), HttpStatusCode.Created);
        Assert.Equal((hrId, DepartureDecision.Pending), (opened.OpenedBy.Id, opened.Decision));

        // One in progress is no longer offered, and the rest of the file stays with the management.
        candidates = (await hr.GetFromJsonAsync<List<DepartureCandidate>>("/api/departures/candidates", Json))!;
        Assert.DoesNotContain(candidates, c => c.Id == first.Id);
        Assert.Contains(candidates, c => c.Id == second.Id);
        Assert.Equal(HttpStatusCode.Forbidden, (await hr.GetAsync("/api/departures")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await hr.GetAsync($"/api/employees/{first.Id}/assets")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await hr.PostAsJsonAsync($"/api/departures/{opened.Id}/decide", new { decision = "Stop" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await hr.PostAsJsonAsync($"/api/departures/{opened.Id}/cancel", new { })).StatusCode);

        // Taken back: closed at once.
        Assert.Equal(HttpStatusCode.NoContent, (await ceo.PostAsync($"/api/extra-permissions/{given.Id}/revoke", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await hr.GetAsync("/api/departures/candidates")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await hr.PostAsJsonAsync($"/api/employees/{second.Id}/departure", open)).StatusCode);

        // A manager who doesn't hold it can't give it.
        var manager = await factory.NewUserAsync("Staff", position: "AdmissionsManager");
        Assert.Equal(HttpStatusCode.BadRequest, (await manager.PostAsJsonAsync("/api/extra-permissions",
            new { userId = hrId, permissions = new[] { "departures.open" } })).StatusCode);
    }
}
