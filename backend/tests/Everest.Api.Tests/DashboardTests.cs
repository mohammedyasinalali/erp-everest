using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Everest.Api.Auth;
using Everest.Api.Dashboard;
using Everest.Api.Employees;
using Everest.Domain.Agents;
using Everest.Domain.Common;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Tests;

/// <summary>Its own database, so the reminder list only holds what these tests create.</summary>
public sealed class DashboardApiFactory : ApiFactory
{
    protected override string DatabaseName => "everest_api_dashboard_test";
}

/// <summary>The test clock is Monday 16 Nov 2026.</summary>
public class DashboardTests(DashboardApiFactory factory) : IClassFixture<DashboardApiFactory>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private static async Task<DashboardResponse> GetAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<DashboardResponse>("/api/dashboard", Json))!;

    [Fact]
    public async Task Admin_dashboard_has_numbers_decisions_and_reminders()
    {
        var admin = await factory.AdminAsync();
        var scenario = await AgentScenario.CreateAsync(factory);
        var ending = await factory.WithDbAsync(async db =>
        {
            var a = new Agent("مراد يلماز", "تركيا", "أنقرة", "+90");
            a.MoveTo(await db.ArabMarketAsync());
            a.SetContract(new DateOnly(2025, 1, 1), new DateOnly(2026, 11, 26));
            db.Agents.Add(a);
            await db.SaveChangesAsync();
            return a.Id;
        });

        // An employee with a login asks for leave.
        var staff = await factory.NewUserAsync("Staff");
        var me = (await staff.GetFromJsonAsync<CurrentUser>("/api/auth/me"))!;
        (await admin.PostAsJsonAsync("/api/employees", new
        {
            fullName = "سارة الأحمد", jobTitle = "قبولات", department = "Admissions", phone = "1", email = (string?)null,
            hiredOn = "2025-01-01", annualLeaveDays = 14, notes = (string?)null, userId = me.Id,
        })).EnsureSuccessStatusCode();
        var leave = (await (await staff.PostAsJsonAsync("/api/me/leave",
            new { type = "Annual", startsOn = "2026-11-23", endsOn = "2026-11-24" })).Content.ReadFromJsonAsync<LeaveRow>(Json))!;

        var dashboard = await GetAsync(admin);

        Assert.Equal(2, dashboard.Agents.Active);
        Assert.Equal(2, dashboard.Agents.MissingReceipts);            // Yusuf (never) + Rahaf (rejected)
        Assert.Equal(1, dashboard.Agents.AgentsWithMissingReceipts);
        Assert.Equal(new DashboardEmployees(1, 0), dashboard.Employees);
        Assert.Equal(new DashboardDocuments(1, 1), dashboard.Documents); // the scenario's contract; Murat ends in 10 days
        Assert.Equal(1, dashboard.Decisions.ReceiptsToReview);
        Assert.Equal(1, dashboard.Decisions.LeaveRequests);
        Assert.Equal(3, dashboard.Decisions.DueCommissions);
        Assert.Equal([new(850, Currency.USD), new(300, Currency.EUR)], dashboard.Decisions.CommissionsDue);

        // Most actionable first: leave (approvable right here), receipts to review, overdue, contracts.
        Assert.Equal(
            [ReminderKind.LeaveRequest, ReminderKind.ReceiptToReview, ReminderKind.OverdueReceipts, ReminderKind.ContractEnding],
            dashboard.Reminders.Select(r => r.Kind));
        var leaveReminder = dashboard.Reminders[0];
        Assert.Equal(leave.Id, leaveReminder.ActionId);
        Assert.Equal("سارة الأحمد", leaveReminder.Data["employee"]);
        Assert.Equal("2", leaveReminder.Data["days"]);
        Assert.Equal(scenario.AgentName, dashboard.Reminders[2].Data["agent"]);
        Assert.Equal("2", dashboard.Reminders[2].Data["count"]);
        Assert.Equal("46", dashboard.Reminders[2].Data["oldestDays"]); // due 1 Oct
        Assert.Equal($"/agents/{ending}", dashboard.Reminders[3].Link);
        Assert.Equal("10", dashboard.Reminders[3].Data["daysLeft"]);

        // Acting on the leave from the dashboard removes it.
        (await admin.PostAsJsonAsync($"/api/leave-requests/{leave.Id}/approve", new { })).EnsureSuccessStatusCode();
        Assert.DoesNotContain((await GetAsync(admin)).Reminders, r => r.Kind == ReminderKind.LeaveRequest);

        // Agents have their own portal, not this dashboard.
        var agent = await factory.NewUserAsync("Agent", scenario.AgentId);
        Assert.Equal(HttpStatusCode.Forbidden, (await agent.GetAsync("/api/dashboard")).StatusCode);
    }

    [Fact]
    public async Task Staff_see_agent_work_but_not_hr()
    {
        var staff = await factory.NewUserAsync("Staff");
        var dashboard = await GetAsync(staff);
        Assert.NotNull(dashboard.Agents);
        Assert.Null(dashboard.Employees);
        Assert.Equal(0, dashboard.Decisions.LeaveRequests);
        Assert.DoesNotContain(dashboard.Reminders, r => r.Kind == ReminderKind.LeaveRequest);
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.NewClient().GetAsync("/api/dashboard")).StatusCode);
    }

    [Fact]
    public async Task Documents_ending_soon_are_counted_and_reminded_within_what_each_user_may_see()
    {
        var before = await GetAsync(await factory.AdminAsync());
        var soon = await DocumentScenario.CompanyContractAsync(
            factory, "عقد إيجار المكتب", "شركة العقارات", DocumentScenario.Today.AddDays(1));
        await DocumentScenario.CompanyContractAsync(factory, endsOn: DocumentScenario.Today.AddDays(31));
        await DocumentScenario.CompanyContractAsync(factory, endsOn: DocumentScenario.Today.AddDays(2), archived: true);
        await DocumentScenario.EmployeeContractAsync(factory, endsOn: DocumentScenario.Today.AddDays(1));

        var admin = await GetAsync(await factory.AdminAsync());
        var staff = await GetAsync(await factory.NewUserAsync("Staff"));

        Assert.Equal(before.Documents.Total + 3, admin.Documents.Total);
        Assert.Equal(before.Documents.EndingSoon + 2, admin.Documents.EndingSoon);
        Assert.Equal(admin.Documents.Total - 1, staff.Documents.Total);
        Assert.Equal(admin.Documents.EndingSoon - 1, staff.Documents.EndingSoon);
        Assert.Equal(2, admin.Reminders.Count(r => r.Kind == ReminderKind.DocumentEnding));
        var reminder = Assert.Single(staff.Reminders, r => r.Kind == ReminderKind.DocumentEnding);
        Assert.Equal($"/documents/{soon.Id}", reminder.Link);
        Assert.Equal(("عقد إيجار المكتب", "شركة العقارات", "1"), (reminder.Data["title"], reminder.Data["party"], reminder.Data["daysLeft"]));
    }

    [Fact]
    public async Task An_agency_contract_is_reminded_once()
    {
        var scenario = await AgentScenario.CreateAsync(factory);
        await factory.WithDbAsync(async db =>
        {
            var agent = await db.Agents.SingleAsync(a => a.Id == scenario.AgentId);
            agent.SetContract(new DateOnly(2026, 1, 1), DocumentScenario.Today);
            return await db.SaveChangesAsync();
        });

        var reminders = (await GetAsync(await factory.AdminAsync())).Reminders;

        var mine = reminders.Where(r => r.Kind is ReminderKind.ContractEnding or ReminderKind.DocumentEnding)
            .Where(r => r.Data.GetValueOrDefault("agent") == scenario.AgentName || r.Data.GetValueOrDefault("party") == scenario.AgentName);
        Assert.Equal(ReminderKind.ContractEnding, Assert.Single(mine).Kind);
    }

    [Fact]
    public async Task A_busy_dashboard_still_shows_what_ends_first()
    {
        for (var i = 0; i < 9; i++)
        {
            await AgentScenario.CreateAsync(factory);
        }

        var today = await DocumentScenario.CompanyContractAsync(factory, "ينتهي اليوم", endsOn: DocumentScenario.Today);

        var reminders = (await GetAsync(await factory.AdminAsync())).Reminders;

        Assert.Equal(8, reminders.Count);
        Assert.Contains(reminders, r => r.Link == $"/documents/{today.Id}");
        Assert.Contains(reminders, r => r.Kind == ReminderKind.ReceiptToReview);
    }
}
