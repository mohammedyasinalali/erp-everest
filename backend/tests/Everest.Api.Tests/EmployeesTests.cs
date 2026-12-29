using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Everest.Api.Auth;
using Everest.Api.Employees;
using Everest.Domain.Agents;
using Everest.Domain.Employees;

namespace Everest.Api.Tests;

/// <summary>The test clock is Monday 16 Nov 2026.</summary>
[Collection(ApiCollection.Name)]
public class EmployeesTests(ApiFactory factory)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private static readonly DateOnly Today = new(2026, 11, 16);

    private static async Task<T> GetAsync<T>(HttpClient client, string url)
    {
        var response = await client.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
    }

    private static async Task<string?> CodeAsync(HttpResponseMessage response)
    {
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.TryGetProperty("code", out var code) ? code.GetString() : null;
    }

    private static object Body(string name, string department = "Admissions", int annual = 14, Guid? userId = null) => new
    {
        fullName = name,
        jobTitle = "موظف",
        department,
        phone = "+90 555 000 00 00",
        email = (string?)null,
        hiredOn = "2025-01-01",
        annualLeaveDays = annual,
        notes = (string?)null,
        userId,
    };

    private static async Task<EmployeeProfile> CreateAsync(HttpClient admin, string? name = null, string department = "Admissions", Guid? userId = null)
    {
        var response = await admin.PostAsJsonAsync("/api/employees", Body(name ?? $"موظف {Guid.NewGuid():N}"[..14], department, userId: userId));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<EmployeeProfile>(Json))!;
    }

    private static Task<HttpResponseMessage> RecordAsync(HttpClient admin, Guid id, string type, DateOnly from, DateOnly to) =>
        admin.PostAsJsonAsync($"/api/employees/{id}/leave", new { type, startsOn = from, endsOn = to, reason = "x" });

    /// <summary>A staff account linked to a new employee record, signed in.</summary>
    private async Task<(HttpClient Staff, EmployeeProfile Employee)> LinkedStaffAsync(HttpClient admin)
    {
        var staff = await factory.NewUserAsync("Staff");
        var me = (await staff.GetFromJsonAsync<CurrentUser>("/api/auth/me"))!;
        var employee = await CreateAsync(admin, userId: me.Id);
        return (staff, employee);
    }

    [Fact]
    public async Task Employees_screens_are_admin_only()
    {
        var staff = await factory.NewUserAsync("Staff");
        Assert.Equal(HttpStatusCode.Forbidden, (await staff.GetAsync("/api/employees")).StatusCode);
        // Managers review their team's leave; everyone else's list is empty.
        Assert.Empty((await staff.GetFromJsonAsync<List<PendingLeave>>("/api/leave-requests/pending"))!);
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.NewClient().GetAsync("/api/employees")).StatusCode);
    }

    [Fact]
    public async Task Creating_and_editing_employees_is_validated()
    {
        var admin = await factory.AdminAsync();
        var created = await CreateAsync(admin, "ليلى", "Finance");
        Assert.Equal(Department.Finance, created.Department);
        Assert.Equal(14, created.Balance.Allowance);

        var tooMuch = await admin.PostAsJsonAsync("/api/employees", Body("x", annual: 61));
        var noName = await admin.PostAsJsonAsync("/api/employees", Body(""));
        var badDept = await admin.PostAsJsonAsync("/api/employees", Body("x", department: "Kitchen"));
        Assert.Equal(HttpStatusCode.BadRequest, tooMuch.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, noName.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, badDept.StatusCode);

        var edited = await admin.PutAsJsonAsync($"/api/employees/{created.Id}", Body("ليلى حداد", "HumanResources", annual: 21));
        var profile = (await edited.Content.ReadFromJsonAsync<EmployeeProfile>(Json))!;
        Assert.Equal("ليلى حداد", profile.FullName);
        Assert.Equal(21, profile.Balance.Allowance);
    }

    [Fact]
    public async Task Only_company_accounts_can_be_linked_and_only_once()
    {
        var admin = await factory.AdminAsync();
        var (_, employee) = await LinkedStaffAsync(admin);
        Assert.NotNull(employee.LoginEmail);

        // Same account again
        var twice = await admin.PostAsJsonAsync("/api/employees", Body("x", userId: employee.UserId));
        Assert.Equal(HttpStatusCode.BadRequest, twice.StatusCode);

        // An agent account
        var agentId = await factory.WithDbAsync(async db =>
        {
            var a = new Agent("وكيل", "Turkey", "Istanbul", "+90");
            a.MoveTo(await db.ArabMarketAsync());
            db.Agents.Add(a);
            await db.SaveChangesAsync();
            return a.Id;
        });
        var agentUser = await factory.NewUserAsync("Agent", agentId);
        var agentMe = (await agentUser.GetFromJsonAsync<CurrentUser>("/api/auth/me"))!;
        var agentLink = await admin.PostAsJsonAsync("/api/employees", Body("x", userId: agentMe.Id));
        Assert.Equal(HttpStatusCode.BadRequest, agentLink.StatusCode);

        var available = await GetAsync<List<AvailableUser>>(admin, "/api/employees/available-users");
        Assert.DoesNotContain(available, u => u.Id == employee.UserId);
        Assert.DoesNotContain(available, u => u.Id == agentMe.Id);
    }

    [Fact]
    public async Task Admin_records_leave_that_is_approved_and_shows_as_away_today()
    {
        var admin = await factory.AdminAsync();
        var employee = await CreateAsync(admin);

        var sick = await RecordAsync(admin, employee.Id, "Sick", Today, Today.AddDays(1));
        Assert.Equal(HttpStatusCode.Created, sick.StatusCode);
        var row = (await sick.Content.ReadFromJsonAsync<LeaveRow>(Json))!;
        Assert.Equal(LeaveStatus.Approved, row.Status);
        Assert.Equal("Test Admin", row.ReviewedBy);
        Assert.Equal(2, row.WorkingDays);

        var list = await GetAsync<List<EmployeeListItem>>(admin, "/api/employees");
        var item = Assert.Single(list, e => e.Id == employee.Id);
        Assert.Equal(new AwayInfo(LeaveType.Sick, Today.AddDays(1)), item.AwayToday);

        var overlap = await RecordAsync(admin, employee.Id, "Annual", Today.AddDays(1), Today.AddDays(2));
        Assert.Equal(HttpStatusCode.Conflict, overlap.StatusCode);
        Assert.Equal("leave_overlap", await CodeAsync(overlap));

        var weekend = await RecordAsync(admin, employee.Id, "Annual", Today.AddDays(5), Today.AddDays(6));
        Assert.Equal(HttpStatusCode.BadRequest, weekend.StatusCode);
    }

    [Fact]
    public async Task Annual_balance_counts_approved_annual_working_days_this_year()
    {
        var admin = await factory.AdminAsync();
        var employee = await CreateAsync(admin);
        await RecordAsync(admin, employee.Id, "Annual", new DateOnly(2026, 7, 6), new DateOnly(2026, 7, 12)); // Mon..Sun = 5
        await RecordAsync(admin, employee.Id, "Sick", new DateOnly(2026, 8, 3), new DateOnly(2026, 8, 3));

        var profile = await GetAsync<EmployeeProfile>(admin, $"/api/employees/{employee.Id}");
        Assert.Equal(new LeaveBalance(2026, 14, 5, 0, 9), profile.Balance);
        Assert.Equal(2, profile.Leave.Count);
        Assert.Null(profile.AwayToday);
    }

    [Fact]
    public async Task Staff_ask_for_leave_and_admin_approves_it()
    {
        var admin = await factory.AdminAsync();
        var (staff, employee) = await LinkedStaffAsync(admin);

        var ask = await staff.PostAsJsonAsync("/api/me/leave",
            new { type = "Annual", startsOn = Today.AddDays(7), endsOn = Today.AddDays(8), reason = "مناسبة عائلية" });
        Assert.Equal(HttpStatusCode.Created, ask.StatusCode);
        var request = (await ask.Content.ReadFromJsonAsync<LeaveRow>(Json))!;
        Assert.Equal(LeaveStatus.Pending, request.Status);

        var mine = await GetAsync<MyLeave>(staff, "/api/me/leave");
        Assert.Equal(2, mine.Balance.Pending);
        Assert.Equal(14, mine.Balance.Remaining);

        var pending = await GetAsync<List<PendingLeave>>(admin, "/api/leave-requests/pending");
        var item = Assert.Single(pending, p => p.Id == request.Id);
        Assert.Equal(employee.FullName, item.EmployeeName);
        Assert.Equal(2, item.WorkingDays);
        Assert.Equal("مناسبة عائلية", item.Reason);

        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync($"/api/leave-requests/{request.Id}/approve", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync($"/api/leave-requests/{request.Id}/approve", new { })).StatusCode);

        mine = await GetAsync<MyLeave>(staff, "/api/me/leave");
        Assert.Equal(new LeaveBalance(2026, 14, 2, 0, 12), mine.Balance);
        Assert.Equal("Test Admin", mine.Requests.Single().ReviewedBy);
    }

    [Fact]
    public async Task Rejection_needs_a_reason_and_frees_the_days()
    {
        var admin = await factory.AdminAsync();
        var (staff, _) = await LinkedStaffAsync(admin);
        var body = new { type = "Annual", startsOn = Today.AddDays(1), endsOn = Today.AddDays(1), reason = (string?)null };
        var request = (await (await staff.PostAsJsonAsync("/api/me/leave", body)).Content.ReadFromJsonAsync<LeaveRow>(Json))!;

        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync($"/api/leave-requests/{request.Id}/reject", new { note = " " })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync($"/api/leave-requests/{request.Id}/reject", new { note = "ضغط شغل" })).StatusCode);

        var mine = await GetAsync<MyLeave>(staff, "/api/me/leave");
        Assert.Equal("ضغط شغل", mine.Requests.Single().ReviewNote);
        Assert.Equal(HttpStatusCode.Created, (await staff.PostAsJsonAsync("/api/me/leave", body)).StatusCode);
    }

    [Fact]
    public async Task My_leave_rules()
    {
        var admin = await factory.AdminAsync();
        var (staff, _) = await LinkedStaffAsync(admin);
        var (other, _) = await LinkedStaffAsync(admin);

        var past = await staff.PostAsJsonAsync("/api/me/leave", new { type = "Annual", startsOn = Today.AddDays(-1), endsOn = Today });
        Assert.Equal(HttpStatusCode.BadRequest, past.StatusCode);

        var ok = await staff.PostAsJsonAsync("/api/me/leave", new { type = "Annual", startsOn = Today.AddDays(2), endsOn = Today.AddDays(3) });
        var id = (await ok.Content.ReadFromJsonAsync<LeaveRow>(Json))!.Id;
        var overlap = await staff.PostAsJsonAsync("/api/me/leave", new { type = "Sick", startsOn = Today.AddDays(3), endsOn = Today.AddDays(4) });
        Assert.Equal(HttpStatusCode.Conflict, overlap.StatusCode);
        Assert.Equal("leave_overlap", await CodeAsync(overlap));

        // Someone else can't cancel it; the owner can.
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsync($"/api/me/leave/{id}/cancel", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await staff.PostAsync($"/api/me/leave/{id}/cancel", null)).StatusCode);
        Assert.Equal(LeaveStatus.Cancelled, (await GetAsync<MyLeave>(staff, "/api/me/leave")).Requests.Single().Status);

        // A company account without an employee record.
        var unlinked = await factory.NewUserAsync("Staff");
        var none = await unlinked.GetAsync("/api/me/leave");
        Assert.Equal(HttpStatusCode.NotFound, none.StatusCode);
        Assert.Equal("no_employee_record", await CodeAsync(none));
    }

    [Fact]
    public async Task List_summary_filters_and_leaving()
    {
        var admin = await factory.AdminAsync();
        var it = await CreateAsync(admin, $"تقني {Guid.NewGuid():N}"[..12], "IT");
        var away = await CreateAsync(admin, department: "Sales");
        await RecordAsync(admin, away.Id, "Annual", Today, Today);
        var (staff, _) = await LinkedStaffAsync(admin);
        await staff.PostAsJsonAsync("/api/me/leave", new { type = "Annual", startsOn = Today.AddDays(1), endsOn = Today.AddDays(1) });

        var summary = await GetAsync<EmployeesSummary>(admin, "/api/employees/summary");
        var all = await GetAsync<List<EmployeeListItem>>(admin, "/api/employees");
        Assert.Equal(all.Count, summary.ActiveEmployees);
        Assert.Equal(all.Count(e => e.AwayToday is not null), summary.AwayToday);
        Assert.Equal(all.Sum(e => e.PendingRequests), summary.PendingRequests);

        Assert.All(await GetAsync<List<EmployeeListItem>>(admin, "/api/employees?department=IT"), e => Assert.Equal(Department.IT, e.Department));
        Assert.Contains(await GetAsync<List<EmployeeListItem>>(admin, $"/api/employees?search={Uri.EscapeDataString(it.FullName)}"), e => e.Id == it.Id);

        // R09-04: an employee leaves through a departure, with its decision on the account; the old shortcut is gone.
        Assert.Equal(HttpStatusCode.NotFound,
            (await admin.PostAsJsonAsync($"/api/employees/{it.Id}/left", new { leftOn = "2026-11-30" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await admin.PostAsJsonAsync($"/api/employees/{it.Id}/departure", new { lastDay = "2020-01-01" })).StatusCode);
        var departure = await PartnersTests.ReadAsync<DepartureView>(
            await admin.PostAsJsonAsync($"/api/employees/{it.Id}/departure", new { lastDay = "2026-11-30" }), HttpStatusCode.Created);
        await PartnersTests.ReadAsync<DepartureView>(await admin.PostAsJsonAsync($"/api/departures/{departure.Id}/decide", new { decision = "Stop" }));
        await PartnersTests.ReadAsync<DepartureView>(await admin.PostAsJsonAsync($"/api/departures/{departure.Id}/complete", new { }));
        Assert.DoesNotContain(await GetAsync<List<EmployeeListItem>>(admin, "/api/employees"), e => e.Id == it.Id);
        Assert.Contains(await GetAsync<List<EmployeeListItem>>(admin, "/api/employees?status=Left"), e => e.Id == it.Id);
        Assert.Equal(HttpStatusCode.BadRequest, (await RecordAsync(admin, it.Id, "Annual", Today, Today)).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync($"/api/employees/{it.Id}/reinstate", null)).StatusCode);
        Assert.Contains(await GetAsync<List<EmployeeListItem>>(admin, "/api/employees"), e => e.Id == it.Id);
    }

    [Fact]
    public async Task Monthly_salary_is_saved_shown_and_can_be_cleared()
    {
        var admin = await factory.AdminAsync();
        var employee = await CreateAsync(admin);
        Assert.Null(employee.MonthlySalary);

        object Body(object? salary) => new
        {
            fullName = employee.FullName, jobTitle = "موظف", department = "Admissions", phone = "+90", email = (string?)null,
            hiredOn = "2025-01-01", annualLeaveDays = 14, notes = (string?)null, userId = (Guid?)null, monthlySalary = salary,
        };

        var saved = await admin.PutAsJsonAsync($"/api/employees/{employee.Id}", Body(new { amount = 45000, currency = "TRY" }));
        Assert.Equal(new Everest.Api.Common.MoneyDto(45000, Everest.Domain.Common.Currency.TRY),
            (await saved.Content.ReadFromJsonAsync<EmployeeProfile>(Json))!.MonthlySalary);
        Assert.Equal(new Everest.Api.Common.MoneyDto(45000, Everest.Domain.Common.Currency.TRY),
            (await GetAsync<EmployeeProfile>(admin, $"/api/employees/{employee.Id}")).MonthlySalary);

        Assert.Equal(HttpStatusCode.BadRequest,
            (await admin.PutAsJsonAsync($"/api/employees/{employee.Id}", Body(new { amount = 0, currency = "USD" }))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await admin.PutAsJsonAsync($"/api/employees/{employee.Id}", Body(new { amount = 1000.555, currency = "USD" }))).StatusCode);

        var cleared = await admin.PutAsJsonAsync($"/api/employees/{employee.Id}", Body(null));
        Assert.Null((await cleared.Content.ReadFromJsonAsync<EmployeeProfile>(Json))!.MonthlySalary);

        // Salaries are on admin-only endpoints: staff (even HR) can't read profiles.
        var staff = await factory.NewUserAsync("Staff");
        Assert.Equal(HttpStatusCode.Forbidden, (await staff.GetAsync($"/api/employees/{employee.Id}")).StatusCode);
    }
}
