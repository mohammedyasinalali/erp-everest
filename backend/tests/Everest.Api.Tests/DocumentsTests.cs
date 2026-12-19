using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Everest.Api.Documents;
using Everest.Domain.Agents;
using Everest.Domain.Documents;
using Everest.Domain.Employees;
using Everest.Domain.Files;
using Everest.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Tests;

/// <summary>The test clock is Monday 16 Nov 2026.</summary>
[Collection(ApiCollection.Name)]
public class DocumentsTests(ApiFactory factory)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private static readonly DateOnly Today = DocumentScenario.Today;

    private static string Tag() => Guid.NewGuid().ToString("N")[..10];

    private static async Task<T> GetAsync<T>(HttpClient client, string url)
    {
        var response = await client.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
    }

    private static Task<DocumentPage> ListAsync(HttpClient client, string query) =>
        GetAsync<DocumentPage>(client, $"/api/documents?{query}");

    [Fact]
    public async Task List_puts_what_needs_attention_first()
    {
        var tag = Tag();
        foreach (var (name, end) in new (string, int?)[]
                 {
                     ("open", null), ("active", 60), ("ended", -5), ("soon-later", 20), ("soon-first", 3), ("today", 0),
                 })
        {
            await DocumentScenario.CompanyContractAsync(
                factory, $"{name} {tag}", endsOn: end is { } days ? Today.AddDays(days) : null);
        }

        var page = await ListAsync(await factory.AdminAsync(), $"search={tag}");

        Assert.Equal(
            ["today", "soon-first", "soon-later", "ended", "active", "open"],
            page.Items.Select(i => i.Title.Split(' ')[0]));
        Assert.Equal(DocumentState.EndingSoon, page.Items[0].State);
        Assert.Equal(0, page.Items[0].DaysLeft);
        Assert.Equal(DocumentState.Ended, page.Items[3].State);
        Assert.Null(page.Items[5].DaysLeft);
    }

    [Theory]
    [InlineData(DocumentState.EndingSoon, "soon")]
    [InlineData(DocumentState.Ended, "ended")]
    [InlineData(DocumentState.Active, "active")]
    [InlineData(DocumentState.Open, "open")]
    public async Task List_filters_by_state(DocumentState state, string expected)
    {
        var tag = Tag();
        foreach (var (name, end) in new (string, int?)[] { ("soon", 30), ("ended", -1), ("active", 31), ("open", null) })
        {
            await DocumentScenario.CompanyContractAsync(
                factory, $"{name} {tag}", endsOn: end is { } days ? Today.AddDays(days) : null);
        }

        var page = await ListAsync(await factory.AdminAsync(), $"search={tag}&state={state}");

        Assert.StartsWith(expected, Assert.Single(page.Items).Title);
        Assert.Equal(1, page.Total);
    }

    [Fact]
    public async Task List_is_paged_by_24()
    {
        var tag = Tag();
        for (var i = 0; i < 25; i++)
        {
            await DocumentScenario.CompanyContractAsync(factory, $"عقد {tag} {i:00}");
        }

        var admin = await factory.AdminAsync();
        var first = await ListAsync(admin, $"search={tag}");
        var second = await ListAsync(admin, $"search={tag}&page=2");
        var beyond = await ListAsync(admin, $"search={tag}&page=9");

        Assert.Equal((24, 25, 1, 24), (first.Items.Count, first.Total, first.Page, first.PageSize));
        Assert.Single(second.Items);
        Assert.Equal(25, first.Items.Concat(second.Items).Select(i => i.Id).Distinct().Count());
        Assert.Empty(beyond.Items);
        Assert.Equal(25, beyond.Total);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-3")]
    [InlineData("2147483647")]
    public async Task Odd_page_numbers_do_not_break_the_list(string page) =>
        Assert.True((await (await factory.AdminAsync()).GetAsync($"/api/documents?page={page}")).IsSuccessStatusCode);

    [Theory]
    [InlineData("احمد")]
    [InlineData("أحمد")]
    [InlineData("جامعه")]
    [InlineData("جامعة  أحمد")]
    public async Task Search_ignores_arabic_spelling_and_word_order(string words)
    {
        var tag = Tag();
        await DocumentScenario.CompanyContractAsync(factory, $"أحمد {tag}", party: "جامعةُ آيدن");

        var page = await ListAsync(await factory.AdminAsync(), $"search={Uri.EscapeDataString($"{words} {tag}")}");

        Assert.Single(page.Items);
    }

    [Theory]
    [InlineData("%")]
    [InlineData("_")]
    [InlineData("\\")]
    public async Task Search_wildcards_are_plain_characters(string wildcard)
    {
        var tag = Tag();
        await DocumentScenario.CompanyContractAsync(factory, $"عادي {tag}");
        await DocumentScenario.CompanyContractAsync(factory, $"خصم 50{wildcard} {tag}");

        var page = await ListAsync(await factory.AdminAsync(), $"search={Uri.EscapeDataString($"{wildcard} {tag}")}");

        Assert.StartsWith("خصم", Assert.Single(page.Items).Title);
    }

    [Fact]
    public async Task Employee_contracts_are_invisible_outside_human_resources()
    {
        var tag = Tag();
        var contract = await DocumentScenario.EmployeeContractAsync(factory, $"عقد {tag}");
        var hr = (await DocumentScenario.StaffInAsync(factory, Department.HumanResources)).Client;
        var other = (await DocumentScenario.StaffInAsync(factory, Department.Documents)).Client;

        Assert.Equal(1, (await ListAsync(hr, $"search={tag}")).Total);
        Assert.Equal(HttpStatusCode.OK, (await hr.GetAsync($"/api/documents/{contract.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await hr.GetAsync("/api/documents/parties?category=Employee")).StatusCode);

        var hidden = await ListAsync(other, $"search={tag}&category=Employee");
        Assert.Equal((0, 0), (hidden.Items.Count, hidden.Total));
        Assert.Equal(0, (await ListAsync(other, $"search={tag}")).Total);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/api/documents/{contract.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync("/api/documents/parties?category=Employee")).StatusCode);
    }

    [Fact]
    public async Task Agents_have_no_access()
    {
        var agent = await factory.NewUserAsync("Agent", (await AgentScenario.CreateAsync(factory)).AgentId);

        Assert.Equal(HttpStatusCode.Forbidden, (await agent.GetAsync("/api/documents")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await agent.GetAsync("/api/documents/parties?category=Agent")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.NewClient().GetAsync("/api/documents")).StatusCode);
    }

    [Fact]
    public async Task Archived_documents_are_listed_for_admins_only_when_asked()
    {
        var tag = Tag();
        var saved = await DocumentScenario.CompanyContractAsync(factory, $"عقد {tag}", archived: true);
        var admin = await factory.AdminAsync();
        var staff = await factory.NewUserAsync("Staff");

        Assert.Equal(0, (await ListAsync(admin, $"search={tag}")).Total);
        Assert.Equal(1, (await ListAsync(admin, $"search={tag}&archived=true")).Total);
        Assert.Equal(0, (await ListAsync(staff, $"search={tag}&archived=true")).Total);
        Assert.Equal(HttpStatusCode.NotFound, (await staff.GetAsync($"/api/documents/{saved.Id}")).StatusCode);
        Assert.True((await GetAsync<DocumentDetails>(admin, $"/api/documents/{saved.Id}")).Archived);
    }

    [Fact]
    public async Task Details_show_the_current_file_and_old_versions()
    {
        var saved = await DocumentScenario.CompanyContractAsync(factory, endsOn: Today.AddDays(5));
        var newFile = await DocumentScenario.AddVersionAsync(factory, saved.Id);

        var details = await GetAsync<DocumentDetails>(await factory.AdminAsync(), $"/api/documents/{saved.Id}");

        Assert.Equal(newFile, details.File!.Id);
        Assert.Equal("Test Admin", details.UploadedBy);
        Assert.Equal(DocumentState.Open, details.Item.State);
        var old = Assert.Single(details.OldVersions);
        Assert.Equal(saved.FileId, old.File!.Id);
        Assert.Equal(Today.AddDays(5), old.EndsOn);
    }

    [Fact]
    public async Task Agent_papers_appear_with_their_old_copies()
    {
        var scenario = await AgentScenario.CreateAsync(factory);
        await factory.WithDbAsync(async db =>
        {
            var agent = await db.Agents.SingleAsync(a => a.Id == scenario.AgentId);
            agent.SetContract(new DateOnly(2026, 1, 1), Today.AddDays(10));
            db.Add(new AgentDocument(
                agent, AgentDocumentType.AgencyContract, "عقد جديد", new StoredFile("new.pdf", "application/pdf", 10, $"test/{Guid.NewGuid()}")));
            return await db.SaveChangesAsync();
        });
        var admin = await factory.AdminAsync();

        var item = Assert.Single((await ListAsync(admin, $"search={Uri.EscapeDataString(scenario.AgentName)}")).Items);
        Assert.Equal(("agent", DocumentCategory.Agent, "عقد جديد", 10), (item.Source, item.Category, item.Title, item.DaysLeft));

        var details = await GetAsync<DocumentDetails>(admin, $"/api/documents/agent/{item.Id}");
        Assert.Null(details.UploadedBy);
        Assert.Equal(AgentDocumentType.AgencyContract, details.AgentDocumentType);
        Assert.Equal(scenario.AgentId, details.PartyId);
        Assert.Null(Assert.Single(details.OldVersions).StartsOn);
    }

    [Fact]
    public async Task A_link_to_an_old_agent_paper_shows_the_current_one()
    {
        var scenario = await AgentScenario.CreateAsync(factory);
        var old = await factory.WithDbAsync(async db =>
        {
            var first = await db.AgentDocuments.SingleAsync(d => d.AgentId == scenario.AgentId);
            var agent = await db.Agents.SingleAsync(a => a.Id == scenario.AgentId);
            db.Add(new AgentDocument(
                agent, AgentDocumentType.AgencyContract, "عقد جديد", new StoredFile("new.pdf", "application/pdf", 10, $"test/{Guid.NewGuid()}")));
            await db.SaveChangesAsync();
            return first;
        });
        var admin = await factory.AdminAsync();

        var details = await GetAsync<DocumentDetails>(admin, $"/api/documents/agent/{old.Id}");

        Assert.Equal("عقد جديد", details.Item.Title);
        Assert.Equal(old.FileId, Assert.Single(details.OldVersions).File!.Id);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/api/documents/agent/{Guid.NewGuid()}")).StatusCode);
    }

    [Fact]
    public async Task Parties_are_offered_for_linked_categories_only()
    {
        var scenario = await AgentScenario.CreateAsync(factory);
        var staff = await factory.NewUserAsync("Staff");

        Assert.Contains(
            await GetAsync<List<PartyOption>>(staff, "/api/documents/parties?category=Agent"), p => p.Id == scenario.AgentId);
        Assert.NotEmpty(await GetAsync<List<PartyOption>>(staff, "/api/documents/parties?category=University"));
        Assert.Empty(await GetAsync<List<PartyOption>>(staff, "/api/documents/parties?category=Company"));
    }
}
