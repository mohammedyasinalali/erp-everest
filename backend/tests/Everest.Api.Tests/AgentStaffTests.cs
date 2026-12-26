using System.Net;
using System.Net.Http.Json;
using Everest.Api.Agents;
using Everest.Api.Portal;
using Everest.Domain.Agents;

namespace Everest.Api.Tests;

/// <summary>R03-01: an agent's staff, its sub-agents and its account are three separate things.</summary>
[Collection(ApiCollection.Name)]
public class AgentStaffTests(ApiFactory factory)
{
    private static object Agent(string name, Guid? marketId = null, Guid? parentId = null) => new
    {
        fullName = name, country = "Turkey", city = "Istanbul", phone = "+90 500 111 22 33", marketId, parentId,
    };

    private static string NewName() => $"وكيل {Guid.NewGuid():N}"[..16];

    private static async Task<AgentProfile> AddAsync(HttpClient client, Guid marketId, Guid? parentId = null)
    {
        var response = await client.PostAsJsonAsync("/api/agents", Agent(NewName(), marketId, parentId));
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<AgentProfile>(ProgramsTests.Json))!;
    }

    private static async Task<AgentProfile> ProfileAsync(HttpClient client, Guid id) =>
        (await client.GetFromJsonAsync<AgentProfile>($"/api/agents/{id}", ProgramsTests.Json))!;

    private static async Task RefusedParentAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("parentId", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Three_people_of_one_company_give_one_statement()
    {
        var scenario = await AgentScenario.CreateAsync(factory);
        var ceo = await factory.AdminAsync();
        var statements = new List<string>();
        for (var n = 1; n <= 3; n++)
        {
            var added = await ceo.PostAsJsonAsync(
                $"/api/agents/{scenario.AgentId}/contacts", new { fullName = $"موظف {n}", jobTitle = "المحاسبة", phone = $"+90 555 77{n}" });
            Assert.Equal(HttpStatusCode.NoContent, added.StatusCode);
            // Each signs in with an account of their own.
            var person = await factory.NewUserAsync("Agent", scenario.AgentId);
            statements.Add(await person.GetStringAsync("/api/portal/commissions"));
        }

        Assert.Single(statements.Distinct());
        var profile = await ProfileAsync(ceo, scenario.AgentId);
        Assert.Equal(["موظف 1", "موظف 2", "موظف 3"], profile.Contacts!.Select(c => c.FullName));
        Assert.Equal(3, profile.Logins!.Count);
        Assert.Equal(4, profile.CommissionCount);
        var list = (await ceo.GetFromJsonAsync<List<AgentListItem>>(
            $"/api/agents?search={Uri.EscapeDataString("+90 555 772")}", ProgramsTests.Json))!;
        Assert.Single(list, a => a.Id == scenario.AgentId);

        // Suspended, all three are out.
        var signedIn = await factory.NewUserAsync("Agent", scenario.AgentId);
        Assert.Equal(HttpStatusCode.NoContent, (await ceo.PostAsync($"/api/agents/{scenario.AgentId}/suspend", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await signedIn.GetAsync("/api/portal/commissions")).StatusCode);
    }

    [Fact]
    public async Task Only_who_manages_the_agent_changes_its_staff()
    {
        var ceo = await factory.AdminAsync();
        var agent = await AddAsync(ceo, Market.ArabId);
        var url = $"/api/agents/{agent.Id}/contacts";
        var person = new { fullName = "سعاد", phone = "+90 1" };
        foreach (var position in new[] { "SalesManager", "SalesConsultant", "FinanceOfficer", "Marketing", "Hospitality" })
        {
            var employee = await factory.NewUserAsync("Staff", position: position);
            Assert.Equal(HttpStatusCode.Forbidden, (await employee.PostAsJsonAsync("/api/agents", Agent(NewName(), Market.ArabId))).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await employee.PostAsJsonAsync(url, person)).StatusCode);
        }

        // Another market's manager doesn't even find it.
        var iranian = await factory.NewUserAsync("Staff", position: "MarketManager", markets: [Market.IranianId]);
        Assert.Equal(HttpStatusCode.NotFound, (await iranian.PostAsJsonAsync(url, person)).StatusCode);

        var manager = await factory.NewUserAsync("Staff", position: "MarketManager", markets: [Market.ArabId]);
        Assert.Equal(HttpStatusCode.NoContent, (await manager.PostAsJsonAsync(url, person)).StatusCode);
        var contact = Assert.Single((await ProfileAsync(manager, agent.Id)).Contacts!);
        Assert.Equal(HttpStatusCode.NoContent, (await manager.PutAsJsonAsync(
            $"{url}/{contact.Id}", new { fullName = "سعاد حداد", jobTitle = "القبولات", phone = "+90 2", email = "s@example.com" })).StatusCode);
        Assert.Equal(
            contact with { FullName = "سعاد حداد", JobTitle = "القبولات", Phone = "+90 2", Email = "s@example.com" },
            Assert.Single((await ProfileAsync(manager, agent.Id)).Contacts!));

        // Through another agent's address, it isn't there.
        var other = await AddAsync(ceo, Market.ArabId);
        Assert.Equal(HttpStatusCode.NotFound, (await manager.DeleteAsync($"/api/agents/{other.Id}/contacts/{contact.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await manager.DeleteAsync($"{url}/{contact.Id}")).StatusCode);
        Assert.Empty((await ProfileAsync(manager, agent.Id)).Contacts!);
    }

    [Fact]
    public async Task A_sub_agent_keeps_its_own_statement()
    {
        var main = await AgentScenario.CreateAsync(factory);
        var ceo = await factory.AdminAsync();
        var sub = await AddAsync(ceo, Market.ArabId, main.AgentId);
        Assert.Equal(main.AgentId, sub.Parent!.Id);

        var mainProfile = await ProfileAsync(ceo, main.AgentId);
        Assert.Equal(sub.Id, Assert.Single(mainProfile.SubAgents!).Id);
        Assert.Equal(4, mainProfile.CommissionCount);
        Assert.Equal(0, (await ProfileAsync(ceo, sub.Id)).CommissionCount);

        var subUser = await factory.NewUserAsync("Agent", sub.Id);
        Assert.Empty((await subUser.GetFromJsonAsync<PortalCommissions>("/api/portal/commissions", ProgramsTests.Json))!.Rows);
        var row = (await ceo.GetFromJsonAsync<List<AgentListItem>>("/api/agents", ProgramsTests.Json))!.Single(a => a.Id == sub.Id);
        Assert.Equal(main.AgentName, row.Parent!.Name);
    }

    [Fact]
    public async Task Sub_agents_go_one_level_deep()
    {
        var ceo = await factory.AdminAsync();
        var main = await AddAsync(ceo, Market.ArabId);
        var sub = await AddAsync(ceo, Market.ArabId, main.Id);

        await RefusedParentAsync(await ceo.PostAsJsonAsync("/api/agents", Agent(NewName(), Market.ArabId, sub.Id)));
        await RefusedParentAsync(await ceo.PutAsJsonAsync($"/api/agents/{main.Id}", Agent(main.FullName, parentId: main.Id)));
        var third = await AddAsync(ceo, Market.ArabId);
        await RefusedParentAsync(await ceo.PutAsJsonAsync($"/api/agents/{main.Id}", Agent(main.FullName, parentId: third.Id)));

        Assert.Equal(HttpStatusCode.OK, (await ceo.PutAsJsonAsync($"/api/agents/{sub.Id}", Agent(sub.FullName))).StatusCode);
        Assert.Null((await ProfileAsync(ceo, sub.Id)).Parent);
    }

    [Fact]
    public async Task A_main_agent_of_another_market_stays_hidden_and_stays()
    {
        var ceo = await factory.AdminAsync();
        var founders = await AddAsync(ceo, Market.FounderId);
        var sub = await AddAsync(ceo, Market.ArabId, founders.Id);
        var manager = await factory.NewUserAsync("Staff", position: "MarketManager", markets: [Market.ArabId]);

        Assert.DoesNotContain(founders.FullName, await manager.GetStringAsync($"/api/agents/{sub.Id}"));
        Assert.DoesNotContain(founders.FullName, await manager.GetStringAsync("/api/agents"));
        Assert.Equal(HttpStatusCode.OK, (await manager.PutAsJsonAsync($"/api/agents/{sub.Id}", Agent(sub.FullName))).StatusCode);
        Assert.Equal(founders.Id, (await ProfileAsync(ceo, sub.Id)).Parent!.Id);

        var mine = await AddAsync(manager, Market.ArabId);
        await RefusedParentAsync(await manager.PutAsJsonAsync($"/api/agents/{mine.Id}", Agent(mine.FullName, parentId: founders.Id)));
    }

    [Fact]
    public async Task Another_markets_agent_is_not_found_by_phone()
    {
        var ceo = await factory.AdminAsync();
        var turkmen = await AddAsync(ceo, Market.TurkmenId);
        var phone = $"+993 {Guid.NewGuid():N}"[..14];
        await ceo.PostAsJsonAsync($"/api/agents/{turkmen.Id}/contacts", new { fullName = "مراد", phone });
        await ceo.PutAsJsonAsync($"/api/agents/{turkmen.Id}", new { fullName = turkmen.FullName, country = "Turkey", city = "Istanbul", phone });
        var manager = await factory.NewUserAsync("Staff", position: "MarketManager", markets: [Market.ArabId]);

        async Task<List<AgentListItem>> FindAsync(string text) => (await manager.GetFromJsonAsync<List<AgentListItem>>(
            $"/api/agents?search={Uri.EscapeDataString(text)}", ProgramsTests.Json))!;
        Assert.Empty(await FindAsync(phone));
        Assert.True(Assert.Single(await FindAsync(turkmen.FullName)).Limited);
    }
}
