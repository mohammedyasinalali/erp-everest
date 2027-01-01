using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Everest.Api.Agents;
using Everest.Api.Auth;
using Everest.Api.Employees;
using Everest.Api.Notifications;
using Everest.Domain.Notifications;
using Everest.Domain.Students;

namespace Everest.Api.Tests;

[Collection(ApiCollection.Name)]
public class NotificationsTests(ApiFactory factory)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private static async Task<NotificationsResponse> BellAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<NotificationsResponse>("/api/notifications", Json))!;

    private static MultipartFormDataContent Receipt()
    {
        var file = new ByteArrayContent("%PDF receipt"u8.ToArray());
        file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        return new MultipartFormDataContent
        {
            { new StringContent("2026-11-14"), "paidOn" },
            { new StringContent("1600"), "amount" },
            { new StringContent("USD"), "currency" },
            { file, "file", "decont.pdf" },
        };
    }

    [Fact]
    public async Task Receipt_upload_notifies_company_staff_not_the_agent()
    {
        var scenario = await AgentScenario.CreateAsync(factory);
        var agent = await factory.NewUserAsync("Agent", scenario.AgentId);
        var staff = await factory.NewUserAsync("Staff");
        var admin = await factory.AdminAsync();
        var missing = (await agent.GetFromJsonAsync<List<AgentInstallmentRow>>("/api/portal/installments", Json))!
            .Single(i => i.Status == InstallmentStatus.AwaitingReceipt);

        (await agent.PostAsync($"/api/portal/installments/{missing.Id}/receipt", Receipt())).EnsureSuccessStatusCode();

        foreach (var client in new[] { admin, staff })
        {
            var item = Assert.Single((await BellAsync(client)).Items,
                n => n.Type == NotificationType.ReceiptUploaded && n.Data["agent"] == scenario.AgentName);
            Assert.Equal("يوسف كردي", item.Data["student"]);
            Assert.Equal("1600", item.Data["amount"]);
            Assert.Equal("USD", item.Data["currency"]);
            Assert.Equal($"/agents/{scenario.AgentId}", item.Link);
            Assert.False(item.IsRead);
        }

        Assert.DoesNotContain((await BellAsync(agent)).Items, n => n.Type == NotificationType.ReceiptUploaded);
    }

    [Fact]
    public async Task Agent_hears_about_review_decisions_and_payments()
    {
        var scenario = await AgentScenario.CreateAsync(factory);
        var agent = await factory.NewUserAsync("Agent", scenario.AgentId);
        var admin = await factory.AdminAsync();

        (await admin.PostAsJsonAsync($"/api/receipts/{scenario.PendingReceiptId}/reject", new { reason = "المبلغ ناقص" }))
            .EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync($"/api/agents/{scenario.AgentId}/commissions/request-payout", new { })).EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync($"/api/agents/{scenario.AgentId}/commissions/approve-payout", await TestMoney.PayoutAsync(factory, eur: 1000)))
            .EnsureSuccessStatusCode();

        var bell = await BellAsync(agent);
        Assert.Equal(2, bell.Unread);
        var rejected = Assert.Single(bell.Items, n => n.Type == NotificationType.ReceiptRejected);
        Assert.Equal("المبلغ ناقص", rejected.Data["reason"]);
        Assert.Equal("عمر الشامي", rejected.Data["student"]);
        Assert.Equal("/portal/installments", rejected.Link);
        var paid = Assert.Single(bell.Items, n => n.Type == NotificationType.CommissionsPaid);
        Assert.Equal("3", paid.Data["count"]);
        Assert.Equal("850 USD; 300 EUR", paid.Data["total"]);
        // Newest first.
        Assert.Equal(NotificationType.CommissionsPaid, bell.Items[0].Type);
    }

    [Fact]
    public async Task Leave_over_the_annual_allowance_is_allowed_and_reviewers_are_told_by_how_much()
    {
        var admin = await factory.AdminAsync();
        var deputy = await factory.NewUserAsync("Admin", position: "Deputy");
        var staff = await factory.NewUserAsync("Staff");
        var me = (await staff.GetFromJsonAsync<CurrentUser>("/api/auth/me"))!;
        var name = $"موظف {Guid.NewGuid():N}"[..14];
        (await admin.PostAsJsonAsync("/api/employees", new
        {
            fullName = name, jobTitle = "x", department = "Sales", phone = "1", email = (string?)null,
            hiredOn = "2025-01-01", annualLeaveDays = 3, notes = (string?)null, userId = me.Id,
        })).EnsureSuccessStatusCode();

        // Mon 23 – Fri 27 Nov: 5 working days, 2 more than the 3 allowed.
        var asked = await staff.PostAsJsonAsync("/api/me/leave", new { type = "Annual", startsOn = "2026-11-23", endsOn = "2026-11-27" });
        Assert.Equal(HttpStatusCode.Created, asked.StatusCode);
        // No manager set: the request starts at the deputy's step.
        var over = Assert.Single((await BellAsync(deputy)).Items, n => n.Type == NotificationType.LeaveRequested && n.Data["employee"] == name);
        Assert.Equal("2", over.Data["overBy"]);

        // Within the allowance there's nothing to warn about.
        await staff.PostAsJsonAsync("/api/me/leave", new { type = "Sick", startsOn = "2026-11-30", endsOn = "2026-12-04" });
        var sick = Assert.Single((await BellAsync(deputy)).Items,
            n => n.Type == NotificationType.LeaveRequested && n.Data["employee"] == name && n.Data["type"] == "Sick");
        Assert.False(sick.Data.ContainsKey("overBy"));
    }

    [Fact]
    public async Task Leave_requests_go_up_the_chain_and_decisions_back_to_the_employee()
    {
        var admin = await factory.AdminAsync();
        var deputy = await factory.NewUserAsync("Admin", position: "Deputy");
        var otherStaff = await factory.NewUserAsync("Staff");
        var staff = await factory.NewUserAsync("Staff");
        var me = (await staff.GetFromJsonAsync<CurrentUser>("/api/auth/me"))!;
        var name = $"موظف {Guid.NewGuid():N}"[..14];
        (await admin.PostAsJsonAsync("/api/employees", new
        {
            fullName = name, jobTitle = "x", department = "Sales", phone = "1", email = (string?)null,
            hiredOn = "2025-01-01", annualLeaveDays = 14, notes = (string?)null, userId = me.Id,
        })).EnsureSuccessStatusCode();

        var asked = await staff.PostAsJsonAsync("/api/me/leave", new { type = "Annual", startsOn = "2026-11-23", endsOn = "2026-11-24" });
        var request = (await asked.Content.ReadFromJsonAsync<LeaveRow>(Json))!;

        var toDeputy = Assert.Single((await BellAsync(deputy)).Items,
            n => n.Type == NotificationType.LeaveRequested && n.Data["employee"] == name);
        Assert.Equal("2", toDeputy.Data["days"]);
        Assert.Equal("2026-11-23", toDeputy.Data["from"]);
        Assert.Equal("Deputy", toDeputy.Data["step"]);
        Assert.DoesNotContain((await BellAsync(otherStaff)).Items, n => n.Type == NotificationType.LeaveRequested);
        Assert.DoesNotContain((await BellAsync(admin)).Items, n => n.Type == NotificationType.LeaveRequested && n.Data["employee"] == name);

        // The deputy's approval passes it to the CEO; the employee hears only the final answer.
        (await deputy.PostAsJsonAsync($"/api/leave-requests/{request.Id}/approve", new { })).EnsureSuccessStatusCode();
        Assert.Single((await BellAsync(admin)).Items,
            n => n.Type == NotificationType.LeaveRequested && n.Data["employee"] == name && n.Data["step"] == "Ceo");
        Assert.Empty((await BellAsync(staff)).Items);

        (await admin.PostAsJsonAsync($"/api/leave-requests/{request.Id}/approve", new { })).EnsureSuccessStatusCode();
        var decision = Assert.Single((await BellAsync(staff)).Items);
        Assert.Equal(NotificationType.LeaveApproved, decision.Type);
        Assert.Equal("/my-leave", decision.Link);
    }

    [Fact]
    public async Task Reading_marks_one_or_all_and_only_your_own()
    {
        var scenario = await AgentScenario.CreateAsync(factory);
        var agent = await factory.NewUserAsync("Agent", scenario.AgentId);
        var admin = await factory.AdminAsync();
        await admin.PostAsJsonAsync($"/api/receipts/{scenario.PendingReceiptId}/confirm", new { });
        await admin.PostAsJsonAsync($"/api/agents/{scenario.AgentId}/commissions/request-payout", new { });
        await admin.PostAsJsonAsync($"/api/agents/{scenario.AgentId}/commissions/approve-payout", await TestMoney.PayoutAsync(factory, eur: 1000));

        var bell = await BellAsync(agent);
        Assert.Equal(2, bell.Unread);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsync($"/api/notifications/{bell.Items[0].Id}/read", null)).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await agent.PostAsync($"/api/notifications/{bell.Items[0].Id}/read", null)).StatusCode);
        bell = await BellAsync(agent);
        Assert.Equal(1, bell.Unread);
        Assert.True(bell.Items[0].IsRead);

        Assert.Equal(HttpStatusCode.NoContent, (await agent.PostAsync("/api/notifications/read-all", null)).StatusCode);
        Assert.Equal(0, (await BellAsync(agent)).Unread);
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.NewClient().GetAsync("/api/notifications")).StatusCode);
    }

    [Fact]
    public async Task Deactivated_staff_get_nothing()
    {
        var scenario = await AgentScenario.CreateAsync(factory);
        var agent = await factory.NewUserAsync("Agent", scenario.AgentId);
        var (staff, _) = await factory.NewUserWithEmailAsync("Staff");
        var staffId = (await staff.GetFromJsonAsync<CurrentUser>("/api/auth/me"))!.Id;
        var admin = await factory.AdminAsync();
        await admin.PostAsync($"/api/users/{staffId}/deactivate", null);

        var missing = (await agent.GetFromJsonAsync<List<AgentInstallmentRow>>("/api/portal/installments", Json))!
            .Single(i => i.Status == InstallmentStatus.AwaitingReceipt);
        (await agent.PostAsync($"/api/portal/installments/{missing.Id}/receipt", Receipt())).EnsureSuccessStatusCode();

        var count = await factory.WithDbAsync(db => Task.FromResult(db.Notifications.Count(n => n.UserId == staffId)));
        Assert.Equal(0, count);
    }

    [Fact]
    public async Task An_instant_alert_is_dated_like_any_other_notice_and_listed_in_its_turn()
    {
        var ceo = await factory.AdminAsync();
        var deputy = await factory.NewUserAsync("Admin", position: "Deputy");
        var deputyId = (await deputy.GetFromJsonAsync<CurrentUser>("/api/auth/me", Json))!.Id;
        var started = DateTimeOffset.UtcNow.AddMinutes(-1);

        // An ordinary notice first: a task given to the deputy.
        var title = $"Task {Guid.NewGuid():N}"[..20];
        (await ceo.PostAsJsonAsync("/api/tasks", new
        {
            title, description = (string?)null, department = "Agents", assigneeId = deputyId, dueOn = "2026-11-20", priority = "Normal", requiresApproval = false,
        })).EnsureSuccessStatusCode();

        // R12-03: then an agreement comes into force, which alerts the management at once.
        var university = await ProgramsTests.UniversityAsync(ceo);
        var partner = await PartnersTests.InForceAsync(ceo, new { kind = "University", universityId = university }, PartnersTests.Terms(12));

        var bell = (await BellAsync(deputy)).Items;
        var alert = Assert.Single(bell, n => n.Type == NotificationType.Alert && n.Link == $"/partners/{partner.Id}");
        // The alert is saved with its time. With none it says it is two thousand years old, sorts under every other
        // notice, and falls off the bell for good once there are enough of them.
        Assert.True(alert.CreatedAt >= started, $"The alert is dated {alert.CreatedAt:O}.");
        var task = Assert.Single(bell, n => n.Type == NotificationType.TaskAssigned && n.Data["title"] == title);
        Assert.True(bell.IndexOf(alert) < bell.IndexOf(task), "The alert came after the task, so it is listed above it.");

        // The kept alert has its time too.
        var kept = await factory.WithDbAsync(db => Task.FromResult(db.Alerts.Single(a => a.Link == $"/partners/{partner.Id}")));
        Assert.True(kept.CreatedAt >= started, $"The kept alert is dated {kept.CreatedAt:O}.");
    }
}
