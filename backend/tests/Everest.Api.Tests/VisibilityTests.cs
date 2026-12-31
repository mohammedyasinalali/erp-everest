using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Everest.Api.Agents;
using Everest.Api.Auth;
using Everest.Api.Sales;
using Everest.Api.Search;
using Everest.Api.Students;
using Everest.Api.Tasks;
using Everest.Api.Users;
using Everest.Domain.Agents;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Tests;

/// <summary>Who sees which students: one's own markets, and whoever one is responsible for.</summary>
[Collection(ApiCollection.Name)]
public class VisibilityTests(ApiFactory factory)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == expected, $"{response.StatusCode}: {body}");
        return JsonSerializer.Deserialize<T>(body, Json)!;
    }

    private static async Task<Guid> MeAsync(HttpClient client) => (await client.GetFromJsonAsync<CurrentUser>("/api/auth/me"))!.Id;

    private static async Task<AgentProfile> AgentAsync(HttpClient client, Guid marketId) =>
        await ReadAsync<AgentProfile>(await client.PostAsJsonAsync("/api/agents", new
        {
            fullName = $"وكيل {Guid.NewGuid():N}"[..16], country = "Turkey", city = "Istanbul", phone = "+90 500 111 22 33", marketId,
        }), HttpStatusCode.Created);

    private static async Task<StudentProfile> StudentAsync(HttpClient client, Guid? agentId = null) =>
        await ReadAsync<StudentProfile>(
            await client.PostAsJsonAsync("/api/students", new { firstName = "طالب", lastName = $"{Guid.NewGuid():N}"[..10], passportNumber = TestPapers.NewPassport(), passportCountry = "SY", agentId }),
            HttpStatusCode.Created);

    private static async Task<HttpStatusCode> OpenAsync(HttpClient client, Guid studentId) =>
        (await client.GetAsync($"/api/students/{studentId}")).StatusCode;

    private static Task<HttpResponseMessage> AssignAsync(HttpClient client, Guid studentId, Guid? userId) =>
        client.PutAsJsonAsync($"/api/students/{studentId}/responsible", new { userId });

    [Fact]
    public async Task An_employee_sees_the_students_of_their_own_markets_only()
    {
        var ceo = await factory.AdminAsync();
        var arab = await StudentAsync(ceo, (await AgentAsync(ceo, Market.ArabId)).Id);
        var turkmen = await StudentAsync(ceo, (await AgentAsync(ceo, Market.TurkmenId)).Id);
        var founder = await StudentAsync(ceo, (await AgentAsync(ceo, Market.FounderId)).Id);

        foreach (var position in new[] { "Hospitality", "Marketing", "AdmissionsOfficer", "FinanceOfficer" })
        {
            var employee = await factory.NewUserAsync("Staff", position: position, markets: [Market.ArabId]);
            var list = (await employee.GetFromJsonAsync<List<StudentListItem>>("/api/students", Json))!.Select(s => s.Id).ToList();
            Assert.Contains(arab.Id, list);
            Assert.DoesNotContain(turkmen.Id, list);
            Assert.DoesNotContain(founder.Id, list);
            Assert.Equal(HttpStatusCode.OK, await OpenAsync(employee, arab.Id));
            Assert.Equal(HttpStatusCode.NotFound, await OpenAsync(employee, turkmen.Id));
            Assert.Equal(HttpStatusCode.NotFound, await OpenAsync(employee, founder.Id));

            var hits = await employee.GetFromJsonAsync<SearchResults>($"/api/search?q={Uri.EscapeDataString(turkmen.LastName!)}", Json);
            Assert.Empty(hits!.Students);
            Assert.Equal(HttpStatusCode.NotFound, (await employee.GetAsync($"/api/documents/linked?studentId={turkmen.Id}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await employee.GetAsync($"/api/students/{turkmen.Id}/services")).StatusCode);
        }

        // Two markets, both seen; none, nothing.
        var both = await factory.NewUserAsync("Staff", position: "Hospitality", markets: [Market.ArabId, Market.TurkmenId]);
        Assert.Equal(HttpStatusCode.OK, await OpenAsync(both, arab.Id));
        Assert.Equal(HttpStatusCode.OK, await OpenAsync(both, turkmen.Id));
        var none = await factory.NewUserAsync("Staff", position: "Hospitality", markets: []);
        Assert.Empty((await none.GetFromJsonAsync<List<StudentListItem>>("/api/students", Json))!);
    }

    [Fact]
    public async Task Changing_an_accounts_markets_applies_at_once()
    {
        var ceo = await factory.AdminAsync();
        var turkmen = await StudentAsync(ceo, (await AgentAsync(ceo, Market.TurkmenId)).Id);
        var (employee, email) = await factory.NewUserWithEmailAsync("Staff", position: "Hospitality", markets: [Market.ArabId]);
        var id = await MeAsync(employee);
        Assert.Equal(HttpStatusCode.NotFound, await OpenAsync(employee, turkmen.Id));

        var saved = await ReadAsync<UserSummary>(await ceo.PutAsJsonAsync(
            $"/api/users/{id}", new { fullName = "Staff", email, position = "Hospitality", marketIds = new[] { Market.TurkmenId } }));
        Assert.Equal(Market.TurkmenId, Assert.Single(saved.Markets!).Id);
        Assert.Equal(HttpStatusCode.OK, await OpenAsync(employee, turkmen.Id));

        var accounts = (await ceo.GetFromJsonAsync<List<UserSummary>>("/api/users", Json))!;
        Assert.All(accounts, u => Assert.Equal(u.Role == "Staff", u.Markets is not null));

        // Left out, they stay.
        saved = await ReadAsync<UserSummary>(await ceo.PutAsJsonAsync($"/api/users/{id}", new { fullName = "Staff", email, position = "Hospitality" }));
        Assert.Single(saved.Markets!);
    }

    [Fact]
    public async Task A_market_manager_needs_a_market_and_never_gets_the_founders()
    {
        var ceo = await factory.AdminAsync();
        Task<HttpResponseMessage> Create(Guid[] marketIds) => ceo.PostAsJsonAsync("/api/users", new
        {
            fullName = "x", email = $"x-{Guid.NewGuid():N}@everest.test", password = TestClients.TemporaryPassword, position = "MarketManager", marketIds,
        });
        Assert.Contains("marketIds", await (await Create([])).Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.BadRequest, (await Create([Market.FounderId])).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Create([Guid.NewGuid()])).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await Create([Market.TurkmenId, Market.IranianId])).StatusCode);
    }

    [Fact]
    public async Task Direct_students_are_seen_by_sales_admissions_finance_and_management()
    {
        var ceo = await factory.AdminAsync();
        var direct = await StudentAsync(ceo);

        foreach (var position in new[] { "SalesManager", "AdmissionsManager", "AdmissionsOfficer", "FinanceOfficer" })
        {
            Assert.Equal(HttpStatusCode.OK, await OpenAsync(await factory.NewUserAsync("Staff", position: position, markets: []), direct.Id));
        }

        foreach (var position in new[] { "Hospitality", "Marketing", "SalesConsultant", "FollowUpOfficer", "Employee", "MarketManager" })
        {
            Assert.Equal(HttpStatusCode.NotFound, await OpenAsync(await factory.NewUserAsync("Staff", position: position), direct.Id));
        }
    }

    [Fact]
    public async Task The_responsible_employee_sees_the_student_and_everyone_before_them_stays_on_record()
    {
        var ceo = await factory.AdminAsync();
        var student = await StudentAsync(ceo, (await AgentAsync(ceo, Market.TurkmenId)).Id);
        var first = await factory.NewUserAsync("Staff", position: "Hospitality", markets: []);
        var second = await factory.NewUserAsync("Staff", position: "FollowUpOfficer", markets: []);
        var (firstId, secondId) = (await MeAsync(first), await MeAsync(second));
        Assert.Equal(HttpStatusCode.NotFound, await OpenAsync(first, student.Id));

        Assert.Equal(HttpStatusCode.NoContent, (await AssignAsync(ceo, student.Id, firstId)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, await OpenAsync(first, student.Id));
        Assert.Contains("StudentAssigned", await first.GetStringAsync("/api/notifications"));
        // Responsible, but not a manager: they don't pass the student on.
        Assert.Equal(HttpStatusCode.Forbidden, (await AssignAsync(first, student.Id, secondId)).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await AssignAsync(ceo, student.Id, secondId)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, await OpenAsync(first, student.Id));
        var profile = await ReadAsync<StudentProfile>(await second.GetAsync($"/api/students/{student.Id}"));
        Assert.Equal(secondId, profile.Responsible!.Id);
        Assert.False(profile.CanAssign);
        Assert.False(profile.CanOpenAgent);
        Assert.Equal([secondId, firstId], profile.Responsibles!.Select(r => r.Employee.Id));
        Assert.Null(profile.Responsibles![0].EndedAt);
        Assert.NotNull(profile.Responsibles![1].EndedAt);

        Assert.Equal(HttpStatusCode.NoContent, (await AssignAsync(ceo, student.Id, null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, await OpenAsync(second, student.Id));
        Assert.Equal(HttpStatusCode.BadRequest, (await AssignAsync(ceo, student.Id, Guid.NewGuid())).StatusCode);
    }

    [Fact]
    public async Task A_manager_assigns_only_the_students_they_see()
    {
        var ceo = await factory.AdminAsync();
        var arab = await StudentAsync(ceo, (await AgentAsync(ceo, Market.ArabId)).Id);
        var turkmen = await StudentAsync(ceo, (await AgentAsync(ceo, Market.TurkmenId)).Id);
        var manager = await factory.NewMarketManagerAsync();
        var to = await MeAsync(await factory.NewUserAsync("Staff", position: "Employee", markets: []));

        Assert.Equal(HttpStatusCode.NoContent, (await AssignAsync(manager, arab.Id, to)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await AssignAsync(manager, turkmen.Id, to)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await AssignAsync(await factory.NewUserAsync("Staff", position: "Marketing"), arab.Id, to)).StatusCode);
    }

    [Fact]
    public async Task A_direct_student_belongs_to_the_consultant_of_the_inquiry()
    {
        var consultant = await factory.NewUserAsync("Staff", position: "SalesConsultant", markets: []);
        var other = await factory.NewUserAsync("Staff", position: "SalesConsultant", markets: []);
        var salesManager = await factory.NewUserAsync("Staff", position: "SalesManager", markets: []);
        var (consultantId, otherId) = (await MeAsync(consultant), await MeAsync(other));
        var name = $"زبون {Guid.NewGuid():N}"[..14];
        var body = new { fullName = name, phone = "+90 555", source = "Broadcast" };
        var lead = await ReadAsync<LeadDetail>(await consultant.PostAsJsonAsync("/api/leads", body), HttpStatusCode.Created);
        var passport = new { passportNumber = $"P{Guid.NewGuid():N}"[..9], passportCountry = "SY" };
        var converted = await ReadAsync<LeadDetail>(await consultant.PostAsJsonAsync($"/api/leads/{lead.Id}/convert", passport));
        var studentId = converted.Student!.Id;

        Assert.Equal(HttpStatusCode.OK, await OpenAsync(consultant, studentId));
        Assert.Equal(HttpStatusCode.NotFound, await OpenAsync(other, studentId));
        Assert.Equal(HttpStatusCode.OK, await OpenAsync(salesManager, studentId));

        // Another consultant whose inquiry has the same passport is told the code, not who it is.
        var theirs = await ReadAsync<LeadDetail>(await other.PostAsJsonAsync("/api/leads", body), HttpStatusCode.Created);
        var linked = await ReadAsync<LeadDetail>(await other.PostAsJsonAsync($"/api/leads/{theirs.Id}/convert", passport));
        Assert.Null(linked.Student);
        Assert.NotNull(linked.StudentCode);
        Assert.Equal(HttpStatusCode.NotFound, await OpenAsync(other, studentId));

        // The sales manager gives the inquiry to another consultant: the student goes with it.
        await ReadAsync<LeadDetail>(await salesManager.PutAsJsonAsync(
            $"/api/leads/{lead.Id}", new { fullName = name, phone = "+90 555", source = "Broadcast", consultantId = otherId }));
        Assert.Equal(HttpStatusCode.OK, await OpenAsync(other, studentId));
        Assert.Equal(HttpStatusCode.NotFound, await OpenAsync(consultant, studentId));
        var profile = await ReadAsync<StudentProfile>(await other.GetAsync($"/api/students/{studentId}"));
        Assert.Equal([otherId, consultantId], profile.Responsibles!.Select(r => r.Employee.Id));
    }

    [Fact]
    public async Task A_consultant_who_registers_a_direct_student_is_responsible_for_them()
    {
        var consultant = await factory.NewUserAsync("Staff", position: "SalesConsultant", markets: []);
        var student = await StudentAsync(consultant);
        Assert.Equal(await MeAsync(consultant), student.Responsible!.Id);
        Assert.Equal(HttpStatusCode.OK, await OpenAsync(consultant, student.Id));
    }

    [Fact]
    public async Task Someone_elses_student_with_the_same_passport_shows_by_code_only()
    {
        var ceo = await factory.AdminAsync();
        var passport = $"Q{Guid.NewGuid():N}"[..9];
        var name = $"{Guid.NewGuid():N}"[..10];
        var body = new { firstName = "طالب", lastName = name, passportNumber = passport, passportCountry = "SY" };
        var student = await ReadAsync<StudentProfile>(await ceo.PostAsJsonAsync("/api/students", body), HttpStatusCode.Created);

        var consultant = await factory.NewUserAsync("Staff", position: "SalesConsultant", markets: []);
        var refused = await consultant.PostAsJsonAsync("/api/students", new { firstName = "x", lastName = "y", passportNumber = passport, passportCountry = "SY" });
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        var text = await refused.Content.ReadAsStringAsync();
        Assert.Contains(student.Code, text);
        Assert.DoesNotContain(student.Id.ToString(), text);
        Assert.DoesNotContain(name, text);
    }

    [Fact]
    public async Task A_task_shows_its_student_only_to_whoever_sees_them()
    {
        var ceo = await factory.AdminAsync();
        var student = await StudentAsync(ceo, (await AgentAsync(ceo, Market.TurkmenId)).Id);
        var outsider = await factory.NewUserAsync("Staff", position: "SalesManager", markets: [Market.ArabId]);
        var outsiderId = await MeAsync(outsider);
        object Task(Guid? assignee) => new
        {
            title = "متابعة", department = "Sales", priority = "Normal", assigneeId = assignee, studentId = student.Id, requiresApproval = false,
        };

        var given = await ReadAsync<TaskRow>(await ceo.PostAsJsonAsync("/api/tasks", Task(outsiderId)), HttpStatusCode.Created);
        Assert.Equal(student.Id, given.Student!.Id);
        var mine = await outsider.GetFromJsonAsync<List<TaskRow>>("/api/tasks", Json);
        Assert.Null(mine!.Single(t => t.Id == given.Id).Student);
        Assert.Equal(HttpStatusCode.BadRequest, (await outsider.PostAsJsonAsync("/api/tasks", Task(null))).StatusCode);
    }

    [Fact]
    public async Task The_management_adds_markets_and_new_agents_go_into_them()
    {
        var ceo = await factory.AdminAsync();
        var name = $"{Guid.NewGuid():N}"[..8];
        var body = new { nameAr = $"السوق {name}", nameEn = $"Market {name}", nameTr = $"Pazar {name}" };
        foreach (var position in new[] { "MarketManager", "Marketing", "AdmissionsManager" })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await (await factory.NewUserAsync("Staff", position: position)).PostAsJsonAsync("/api/markets", body)).StatusCode);
        }

        var market = await ReadAsync<MarketRow>(await ceo.PostAsJsonAsync("/api/markets", body), HttpStatusCode.Created);
        var again = await ceo.PostAsJsonAsync("/api/markets", body);
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Contains("duplicate_name", await again.Content.ReadAsStringAsync());

        // Its manager adds agents to it without choosing; two markets, and they say which.
        var manager = await factory.NewUserAsync("Staff", position: "MarketManager", markets: [market.Id]);
        var agent = new { fullName = "وكيل", country = "Turkey", city = "Istanbul", phone = "+90 1" };
        Assert.Equal(market.Id, (await ReadAsync<AgentProfile>(await manager.PostAsJsonAsync("/api/agents", agent), HttpStatusCode.Created)).Market!.Id);
        Assert.Equal(market.Id, Assert.Single((await manager.GetFromJsonAsync<List<MarketRow>>("/api/markets"))!).Id);
        var two = await factory.NewUserAsync("Staff", position: "MarketManager", markets: [market.Id, Market.ArabId]);
        Assert.Contains("marketId", await (await two.PostAsJsonAsync("/api/agents", agent)).Content.ReadAsStringAsync());

        // Closed: nothing new goes in, and its people still see what is there.
        await ReadAsync<MarketRow>(await ceo.PutAsJsonAsync($"/api/markets/{market.Id}", new { body.nameAr, body.nameEn, body.nameTr, isActive = false }));
        Assert.Equal(HttpStatusCode.BadRequest, (await manager.PostAsJsonAsync("/api/agents", agent)).StatusCode);
        Assert.Single((await manager.GetFromJsonAsync<List<AgentListItem>>("/api/agents", Json))!, a => !a.Limited);

        // The founder's stays open, and only the management knows of it.
        var founder = (await ceo.GetFromJsonAsync<List<MarketRow>>("/api/markets"))!.Single(m => m.IsFounder);
        Assert.Equal(HttpStatusCode.BadRequest, (await ceo.PutAsJsonAsync(
            $"/api/markets/{founder.Id}", new { founder.NameAr, founder.NameEn, founder.NameTr, isActive = false })).StatusCode);
        Assert.DoesNotContain((await two.GetFromJsonAsync<List<MarketRow>>("/api/markets"))!, m => m.IsFounder);
    }

    [Fact]
    public async Task Other_markets_agents_are_a_name_and_an_owner()
    {
        var ceo = await factory.AdminAsync();
        var turkmen = await AgentAsync(ceo, Market.TurkmenId);
        var founder = await AgentAsync(ceo, Market.FounderId);
        var employee = await factory.NewUserAsync("Staff", position: "Marketing", markets: [Market.ArabId]);

        var list = (await employee.GetFromJsonAsync<List<AgentListItem>>("/api/agents", Json))!;
        var row = list.Single(a => a.Id == turkmen.Id);
        Assert.True(row.Limited);
        Assert.Equal("", row.Phone);
        Assert.DoesNotContain(list, a => a.Id == founder.Id);
        Assert.Equal(HttpStatusCode.NotFound, (await employee.GetAsync($"/api/agents/{turkmen.Id}")).StatusCode);

        // The account's owner sees it and its students whatever their markets.
        var student = await StudentAsync(ceo, turkmen.Id);
        Assert.True((await ceo.PostAsJsonAsync($"/api/agents/{turkmen.Id}/transfers",
            new { toOwnerId = await MeAsync(employee), reason = "توزيع", appliesFromYear = 2027 })).IsSuccessStatusCode);
        Assert.Equal(HttpStatusCode.OK, (await employee.GetAsync($"/api/agents/{turkmen.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, await OpenAsync(employee, student.Id));
    }
}
