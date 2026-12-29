using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Everest.Api.Search;

namespace Everest.Api.Tests;

[Collection(ApiCollection.Name)]
public class SearchTests(ApiFactory factory)
{
    private static async Task<SearchResults> SearchAsync(HttpClient client, string q)
    {
        var response = await client.GetAsync($"/api/search?q={Uri.EscapeDataString(q)}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<SearchResults>(ProgramsTests.Json))!;
    }

    [Fact]
    public async Task Finds_students_agents_programs_and_universities()
    {
        var staff = await factory.NewAgentsStaffAsync();
        var tag = Guid.NewGuid().ToString("N")[..8];
        var agent = await staff.PostAsJsonAsync("/api/agents", new
        {
            marketId = Everest.Domain.Agents.Market.ArabId,
            fullName = $"Agent {tag}", country = "Turkey", city = "Istanbul", phone = "+90 500", email = (string?)null,
            contractStartsOn = (string?)null, contractEndsOn = (string?)null, notes = (string?)null,
        });
        Assert.Equal(HttpStatusCode.Created, agent.StatusCode);
        var student = await staff.PostAsJsonAsync("/api/students", new
        {
            firstName = "Student", lastName = tag, nationality = (string?)null, passportNumber = $"P{tag}", passportCountry = "TR", phone = (string?)null,
            email = (string?)null, agentId = (Guid?)null,
        });
        Assert.Equal(HttpStatusCode.Created, student.StatusCode);
        var universityId = await ProgramsTests.UniversityAsync(staff);
        await ProgramsTests.CreateAsync(staff, ProgramsTests.Body(universityId, name: $"Dentistry {tag}"));

        var results = await SearchAsync(staff, tag.ToUpperInvariant());
        Assert.Equal($"Student {tag}", Assert.Single(results.Students).Title);
        Assert.Equal($"Agent {tag}", Assert.Single(results.Agents).Title);
        var program = Assert.Single(results.Programs);
        Assert.Equal($"Dentistry {tag}", program.Title);
        Assert.Equal(Everest.Domain.Universities.Degree.Bachelor, program.Degree);
        Assert.Null(results.Employees);

        // Passport numbers find students too.
        Assert.Single((await SearchAsync(staff, $"P{tag}")).Students);
    }

    [Fact]
    public async Task Short_queries_return_nothing_and_results_are_capped()
    {
        var staff = await factory.NewAgentsStaffAsync();
        var empty = await SearchAsync(staff, " a ");
        Assert.Empty(empty.Students);
        Assert.Empty(empty.Agents);

        var tag = Guid.NewGuid().ToString("N")[..8];
        var universityId = await ProgramsTests.UniversityAsync(staff);
        for (var i = 0; i < 8; i++)
        {
            await ProgramsTests.CreateAsync(staff, ProgramsTests.Body(universityId, name: $"Bulk {tag} {i}"));
        }

        Assert.Equal(5, (await SearchAsync(staff, tag)).Programs.Count);
    }

    [Fact]
    public async Task Only_admins_find_employees_and_agents_cannot_search()
    {
        var admin = await factory.AdminAsync();
        var tag = Guid.NewGuid().ToString("N")[..8];
        var created = await admin.PostAsJsonAsync("/api/employees", new
        {
            fullName = $"Employee {tag}", jobTitle = "x", department = "Admissions", phone = "+90", email = (string?)null,
            hiredOn = "2025-01-01", annualLeaveDays = 14, notes = (string?)null, userId = (Guid?)null,
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        Assert.Equal($"Employee {tag}", Assert.Single((await SearchAsync(admin, tag)).Employees!).Title);
        var staff = await factory.NewAgentsStaffAsync();
        Assert.Null((await SearchAsync(staff, tag)).Employees);

        using var agentJson = JsonDocument.Parse(await (await admin.PostAsJsonAsync("/api/agents", new
        {
            marketId = Everest.Domain.Agents.Market.ArabId,
            fullName = "وكيل", country = "Turkey", city = "Istanbul", phone = "+90 500", email = (string?)null,
            contractStartsOn = (string?)null, contractEndsOn = (string?)null, notes = (string?)null,
        })).Content.ReadAsStringAsync());
        var agent = await factory.NewUserAsync("Agent", agentJson.RootElement.GetProperty("id").GetGuid());
        Assert.Equal(HttpStatusCode.Forbidden, (await agent.GetAsync("/api/search?q=abc")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await agent.GetAsync("/api/nav/counts")).StatusCode);
    }

    [Fact]
    public async Task Nav_counts_follow_receipts_and_leave()
    {
        var admin = await factory.AdminAsync();
        var before = (await admin.GetFromJsonAsync<NavCounts>("/api/nav/counts", ProgramsTests.Json))!;
        Assert.NotNull(before.LeaveRequests);

        // One agent with a pending receipt and installments missing a receipt.
        await AgentScenario.CreateAsync(factory);
        var after = (await admin.GetFromJsonAsync<NavCounts>("/api/nav/counts", ProgramsTests.Json))!;
        Assert.Equal(before.ReceiptsToReview + 1, after.ReceiptsToReview);
        Assert.True(after.StudentsMissingReceipts >= before.StudentsMissingReceipts + 2);

        var staff = await factory.NewAgentsStaffAsync();
        Assert.Null((await staff.GetFromJsonAsync<NavCounts>("/api/nav/counts", ProgramsTests.Json))!.LeaveRequests);
    }
}
