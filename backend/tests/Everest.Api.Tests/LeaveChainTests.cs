using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Everest.Api.Auth;
using Everest.Api.Dashboard;
using Everest.Api.Employees;
using Everest.Api.Notifications;
using Everest.Domain.Employees;
using Everest.Domain.Notifications;

namespace Everest.Api.Tests;

/// <summary>R09-01: leave goes from the employee to their manager, then the deputy, then the CEO.</summary>
[Collection(ApiCollection.Name)]
public class LeaveChainTests(ApiFactory factory)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        Assert.True(expected == response.StatusCode, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
    }

    private static async Task<string?> CodeAsync(HttpResponseMessage response)
    {
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.TryGetProperty("code", out var code) ? code.GetString() : null;
    }

    private static async Task<Guid> MeAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<CurrentUser>("/api/auth/me"))!.Id;

    private static Task<HttpResponseMessage> SaveEmployeeAsync(HttpClient admin, Guid userId, Guid? managerId, Guid? id = null)
    {
        var body = new
        {
            fullName = $"موظف {Guid.NewGuid():N}"[..14], jobTitle = "x", department = "Sales", phone = "1", email = (string?)null,
            hiredOn = "2025-01-01", annualLeaveDays = 14, notes = (string?)null, userId, managerId,
        };
        return id is { } existing ? admin.PutAsJsonAsync($"/api/employees/{existing}", body) : admin.PostAsJsonAsync("/api/employees", body);
    }

    /// <summary>A staff member linked to an employee record, reporting to <paramref name="managerId"/>.</summary>
    private async Task<(HttpClient Client, Guid EmployeeId)> EmployeeAsync(Guid? managerId, string position = "SalesConsultant", string role = "Staff")
    {
        var admin = await factory.AdminAsync();
        var client = await factory.NewUserAsync(role, position: position);
        var profile = await ReadAsync<EmployeeProfile>(await SaveEmployeeAsync(admin, await MeAsync(client), managerId), HttpStatusCode.Created);
        return (client, profile.Id);
    }

    private static async Task<LeaveRow> AskAsync(HttpClient employee, string from = "2026-12-21", string to = "2026-12-22") =>
        await ReadAsync<LeaveRow>(
            await employee.PostAsJsonAsync("/api/me/leave", new { type = "Annual", startsOn = from, endsOn = to }), HttpStatusCode.Created);

    private static async Task<List<NotificationDto>> BellAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<NotificationsResponse>("/api/notifications", Json))!.Items;

    [Fact]
    public async Task Leave_goes_from_the_manager_to_the_deputy_to_the_ceo()
    {
        var ceo = await factory.AdminAsync();
        var deputy = await factory.NewUserAsync("Admin", position: "Deputy");
        var manager = await factory.NewUserAsync("Staff", position: "SalesManager");
        var otherManager = await factory.NewUserAsync("Staff", position: "AdmissionsManager");
        var (employee, employeeId) = await EmployeeAsync(await MeAsync(manager));

        var request = await AskAsync(employee);
        Assert.Equal(LeaveStep.Manager, request.Step);
        Assert.Contains(await BellAsync(manager), n => n.Type == NotificationType.LeaveRequested && n.Link == "/my-leave");

        // The manager sees their team's request; another manager doesn't, and can't act on it.
        var waiting = Assert.Single((await manager.GetFromJsonAsync<List<PendingLeave>>("/api/leave-requests/pending", Json))!);
        Assert.Equal(request.Id, waiting.Id);
        Assert.True(waiting.CanReview);
        Assert.Empty((await otherManager.GetFromJsonAsync<List<PendingLeave>>("/api/leave-requests/pending", Json))!);
        Assert.Equal(HttpStatusCode.NotFound,
            (await otherManager.PostAsJsonAsync($"/api/leave-requests/{request.Id}/approve", new { })).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await manager.PostAsJsonAsync($"/api/leave-requests/{request.Id}/approve", new { })).StatusCode);
        var again = await manager.PostAsJsonAsync($"/api/leave-requests/{request.Id}/approve", new { });
        Assert.Equal(HttpStatusCode.Forbidden, again.StatusCode);
        Assert.Equal("not_your_step", await CodeAsync(again));

        // Management sees where it stands; the CEO can't be skipped by the deputy.
        var atDeputy = (await ceo.GetFromJsonAsync<List<PendingLeave>>("/api/leave-requests/pending", Json))!.Single(p => p.Id == request.Id);
        Assert.Equal(LeaveStep.Deputy, atDeputy.Step);
        Assert.NotNull(atDeputy.ManagerApprovedBy);
        Assert.Equal(HttpStatusCode.NoContent, (await deputy.PostAsJsonAsync($"/api/leave-requests/{request.Id}/approve", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await deputy.PostAsJsonAsync($"/api/leave-requests/{request.Id}/approve", new { })).StatusCode);

        // No effect before the CEO approves (R09-01).
        var mine = await ReadAsync<MyLeave>(await employee.GetAsync("/api/me/leave"));
        Assert.Equal(0, mine.Balance.Taken);
        Assert.Equal(LeaveStep.Ceo, mine.Requests.Single().Step);
        Assert.Empty(await BellAsync(employee));

        Assert.Equal(HttpStatusCode.NoContent, (await ceo.PostAsJsonAsync($"/api/leave-requests/{request.Id}/approve", new { })).StatusCode);
        mine = await ReadAsync<MyLeave>(await employee.GetAsync("/api/me/leave"));
        var row = mine.Requests.Single();
        Assert.Equal(LeaveStatus.Approved, row.Status);
        Assert.Null(row.Step);
        Assert.NotNull(row.ManagerApprovedBy);
        Assert.NotNull(row.DeputyApprovedBy);
        Assert.Equal(2, mine.Balance.Taken);
        Assert.Equal(NotificationType.LeaveApproved, Assert.Single(await BellAsync(employee)).Type);
        Assert.NotEqual(Guid.Empty, employeeId);
    }

    [Fact]
    public async Task A_manager_can_turn_it_down_and_that_ends_it()
    {
        var manager = await factory.NewUserAsync("Staff", position: "SalesManager");
        var (employee, _) = await EmployeeAsync(await MeAsync(manager));
        var request = await AskAsync(employee);

        Assert.Equal(HttpStatusCode.BadRequest, (await manager.PostAsJsonAsync($"/api/leave-requests/{request.Id}/reject", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,
            (await manager.PostAsJsonAsync($"/api/leave-requests/{request.Id}/reject", new { note = "ضغط شغل" })).StatusCode);

        var rejected = Assert.Single(await BellAsync(employee));
        Assert.Equal(NotificationType.LeaveRejected, rejected.Type);
        Assert.Equal("ضغط شغل", rejected.Data["note"]);
        Assert.Empty((await manager.GetFromJsonAsync<List<PendingLeave>>("/api/leave-requests/pending", Json))!);
    }

    [Fact]
    public async Task Without_a_manager_it_starts_at_the_deputy_and_the_deputys_own_leave_at_the_ceo()
    {
        var (employee, _) = await EmployeeAsync(managerId: null);
        var theirs = await AskAsync(employee);
        Assert.Equal(LeaveStep.Deputy, theirs.Step);

        var (deputy, deputyId) = await EmployeeAsync(managerId: null, position: "Deputy", role: "Admin");
        var own = await AskAsync(deputy);
        Assert.Equal(LeaveStep.Ceo, own.Step);
        var self = await deputy.PostAsJsonAsync($"/api/leave-requests/{own.Id}/approve", new { });
        Assert.Equal(HttpStatusCode.Forbidden, self.StatusCode);
        Assert.Equal("own_request", await CodeAsync(self));

        // The home page offers to approve the employee's request, and only shows their own.
        var reminders = (await ReadAsync<DashboardResponse>(await deputy.GetAsync("/api/dashboard"))).Reminders
            .Where(r => r.Kind == ReminderKind.LeaveRequest).ToList();
        Assert.Contains(reminders, r => r.ActionId == theirs.Id);
        Assert.Null(reminders.Single(r => r.Link == $"/employees/{deputyId}").ActionId);
    }

    [Fact]
    public async Task The_ceo_decides_at_any_step()
    {
        var ceo = await factory.AdminAsync();
        var manager = await factory.NewUserAsync("Staff", position: "SalesManager");
        var (employee, _) = await EmployeeAsync(await MeAsync(manager));
        var request = await AskAsync(employee);

        Assert.Equal(HttpStatusCode.NoContent, (await ceo.PostAsJsonAsync($"/api/leave-requests/{request.Id}/approve", new { })).StatusCode);
        var row = (await ReadAsync<MyLeave>(await employee.GetAsync("/api/me/leave"))).Requests.Single();
        Assert.Equal(LeaveStatus.Approved, row.Status);
        Assert.Null(row.ManagerApprovedBy);
    }

    [Fact]
    public async Task Leave_recorded_by_the_deputy_still_waits_for_the_ceo()
    {
        var ceo = await factory.AdminAsync();
        var deputy = await factory.NewUserAsync("Admin", position: "Deputy");
        var (_, employeeId) = await EmployeeAsync(managerId: null);

        var byDeputy = await ReadAsync<LeaveRow>(
            await deputy.PostAsJsonAsync($"/api/employees/{employeeId}/leave", new { type = "Sick", startsOn = "2026-11-02", endsOn = "2026-11-02" }),
            HttpStatusCode.Created);
        Assert.Equal(LeaveStatus.Pending, byDeputy.Status);
        Assert.Equal(LeaveStep.Ceo, byDeputy.Step);
        Assert.NotNull(byDeputy.DeputyApprovedBy);

        var byCeo = await ReadAsync<LeaveRow>(
            await ceo.PostAsJsonAsync($"/api/employees/{employeeId}/leave", new { type = "Sick", startsOn = "2026-11-03", endsOn = "2026-11-03" }),
            HttpStatusCode.Created);
        Assert.Equal(LeaveStatus.Approved, byCeo.Status);
    }

    [Fact]
    public async Task The_direct_manager_is_an_active_company_account_other_than_the_employee()
    {
        var admin = await factory.AdminAsync();
        var staff = await factory.NewUserAsync("Staff", position: "SalesConsultant");
        var me = await MeAsync(staff);

        var self = await SaveEmployeeAsync(admin, me, managerId: me);
        Assert.Equal(HttpStatusCode.BadRequest, self.StatusCode);
        var nobody = await SaveEmployeeAsync(admin, me, managerId: Guid.NewGuid());
        Assert.Equal(HttpStatusCode.BadRequest, nobody.StatusCode);

        var options = (await admin.GetFromJsonAsync<List<ManagerOption>>("/api/employees/managers", Json))!;
        Assert.All(options, o => Assert.NotEqual("SalesConsultant", o.Position));
        Assert.Equal(HttpStatusCode.Forbidden, (await staff.GetAsync("/api/employees/managers")).StatusCode);
    }
}
