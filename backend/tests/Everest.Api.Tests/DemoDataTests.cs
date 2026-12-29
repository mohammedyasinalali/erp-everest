using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Everest.Api.Agents;
using Everest.Api.Startup;
using Everest.Domain.Agents;
using Everest.Domain.Students;

namespace Everest.Api.Tests;

/// <summary>The development demo data loads and shows what the mockups show.</summary>
public class DemoDataTests(DemoApiFactory factory) : IClassFixture<DemoApiFactory>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    [Fact]
    public async Task Demo_data_matches_the_mockups()
    {
        var admin = await factory.AdminAsync();
        var agents = (await admin.GetFromJsonAsync<List<AgentListItem>>("/api/agents", Json))!;

        Assert.Equal(6, agents.Count);
        var ahmad = Assert.Single(agents, a => a.FullName == "أحمد العلي");
        // Yusuf (1 Oct) and Layan (1 Nov) never uploaded; Rahaf's receipt was rejected.
        Assert.Equal(3, ahmad.MissingReceipts);
        Assert.Equal(1, ahmad.PendingReview);
        Assert.Equal(AgentStatus.Suspended, Assert.Single(agents, a => a.FullName == "خالد العمر").Status);

        var installments = (await admin.GetFromJsonAsync<List<AgentInstallmentRow>>(
            $"/api/agents/{ahmad.Id}/installments", Json))!;
        Assert.Contains(installments, i => i.Status == InstallmentStatus.Rejected && i.LatestReceipt!.RejectionReason == "الصورة مو واضحة");
        foreach (var file in installments.Where(i => i.LatestReceipt is not null).Select(i => i.LatestReceipt!.File!))
        {
            Assert.True((await admin.GetAsync($"/api/files/{file.Id}")).IsSuccessStatusCode);
        }

        var docs = (await admin.GetFromJsonAsync<AgentDocumentsResponse>($"/api/agents/{ahmad.Id}/documents", Json))!;
        Assert.Equal([AgentDocumentType.BankDetails], docs.MissingRequired);

        // Ahmad's demo login works.
        await factory.SignInAsync(DemoDataSeeder.DemoAgentEmail, DemoDataSeeder.DemoAgentPassword);

        // Employees from the CEO dashboard: Sara asked for two days, two people are away today.
        var summary = (await admin.GetFromJsonAsync<Everest.Api.Employees.EmployeesSummary>("/api/employees/summary", Json))!;
        Assert.Equal(7, summary.ActiveEmployees);
        Assert.Equal(1, summary.LeftEmployees);
        Assert.Equal(2, summary.AwayToday);
        Assert.Equal(2, summary.PendingRequests);
        var sara = await factory.SignInAsync(DemoEmployeesSeeder.DemoStaffEmail, DemoEmployeesSeeder.DemoStaffPassword);
        var mine = (await sara.GetFromJsonAsync<Everest.Api.Employees.MyLeave>("/api/me/leave", Json))!;
        Assert.Equal("سارة الأحمد", mine.FullName);
        Assert.Equal(2, mine.Balance.Pending);

        // Hiba works in HR: she can manage the calendar without being an admin.
        var hiba = await factory.SignInAsync(DemoEmployeesSeeder.DemoHrEmail, DemoEmployeesSeeder.DemoHrPassword);
        var calendar = (await hiba.GetFromJsonAsync<Everest.Api.Calendar.CalendarDto>("/api/calendar", Json))!;
        Assert.True(calendar.CanEdit);
        Assert.Contains(calendar.Holidays, h => h.Name == "عيد الجمهورية");
    }

    [Fact]
    public async Task Demo_catalog_has_programs()
    {
        var agent = await factory.SignInAsync(DemoDataSeeder.DemoAgentEmail, DemoDataSeeder.DemoAgentPassword);
        var page = (await agent.GetFromJsonAsync<Everest.Api.Programs.ProgramPage>("/api/programs", Json))!;
        Assert.True(page.Total >= 25);
        Assert.Contains(page.Items, p => p.Status == Everest.Domain.Universities.ProgramStatus.QuotaFull);
        Assert.Contains(page.Items, p => p.Language == Everest.Domain.Universities.StudyLanguage.TurkishEnglish && p.LanguageNote == "70%TR-30%EN");
        Assert.All(page.Items, p => Assert.Null(p.Notes));

        var masters = (await agent.GetFromJsonAsync<Everest.Api.Programs.ProgramPage>("/api/programs?degree=Master&thesis=true", Json))!;
        Assert.NotEmpty(masters.Items);
        Assert.Equal(HttpStatusCode.OK, (await agent.GetAsync("/api/programs/pdf?degree=Bachelor&language=English&lang=ar")).StatusCode);
    }

    [Fact]
    public async Task Demo_documents_cover_every_category_and_state()
    {
        var admin = await factory.AdminAsync();
        var page = (await admin.GetFromJsonAsync<Everest.Api.Documents.DocumentPage>("/api/documents", Json))!;

        Assert.Equal(
            Enum.GetValues<Everest.Domain.Documents.DocumentCategory>().Order(), page.Items.Select(i => i.Category).Distinct().Order());
        Assert.Equal(
            Enum.GetValues<Everest.Domain.Documents.DocumentState>().Order(), page.Items.Select(i => i.State).Distinct().Order());
        var rent = Assert.Single(page.Items, i => i.Title == "عقد إيجار المكتب");
        Assert.Equal(8, rent.DaysLeft);
        var details = (await admin.GetFromJsonAsync<Everest.Api.Documents.DocumentDetails>($"/api/documents/{rent.Id}", Json))!;
        Assert.Single(details.OldVersions);
        Assert.True((await admin.GetAsync($"/api/files/{details.File!.Id}")).IsSuccessStatusCode);
    }

    [Fact]
    public async Task Demo_tasks_show_on_the_summary()
    {
        var sara = await factory.SignInAsync(DemoEmployeesSeeder.DemoStaffEmail, DemoEmployeesSeeder.DemoStaffPassword);
        var mine = (await sara.GetFromJsonAsync<List<Everest.Api.Tasks.TaskRow>>("/api/tasks", Json))!;
        Assert.True(mine.Count >= 4);
        Assert.Contains(mine, t => t.Overdue && t.Agent is not null);
        var admin = await factory.AdminAsync();
        var summary = (await admin.GetFromJsonAsync<Everest.Api.Tasks.TasksSummary>("/api/tasks/summary", Json))!;
        Assert.True(summary.Overdue >= 2);
        Assert.True(summary.AwaitingMyApproval >= 1);
    }
}
