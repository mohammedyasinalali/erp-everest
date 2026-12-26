using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ClosedXML.Excel;
using Everest.Api.Agents;
using Everest.Api.Audit;
using Everest.Api.Auth;
using Everest.Api.Students;
using Everest.Domain.Agents;

namespace Everest.Api.Tests;

/// <summary>R11-04: tables as files, within what the user sees, stamped, without phones or passports, and logged.</summary>
[Collection(ApiCollection.Name)]
public class ExportTests(ApiFactory factory)
{
    private static readonly string[] Tables = ["students", "agents", "applications"];

    private static async Task<(AgentProfile Agent, StudentProfile Student)> SceneAsync(HttpClient ceo, Guid marketId)
    {
        var agent = await ceo.PostAsJsonAsync("/api/agents", new
        {
            fullName = $"وكيل {Guid.NewGuid():N}"[..16], country = "Turkey", city = "Istanbul", phone = "+90 555 000 77 88", marketId,
        });
        Assert.Equal(HttpStatusCode.Created, agent.StatusCode);
        var profile = (await agent.Content.ReadFromJsonAsync<AgentProfile>(TestJson))!;
        var student = await ceo.PostAsJsonAsync("/api/students", new
        {
            firstName = "=1+1", lastName = $"{Guid.NewGuid():N}"[..10], agentId = profile.Id, phone = "+90 555 123 99 11",
            passportNumber = $"P{Guid.NewGuid():N}"[..9], passportCountry = "SY",
        });
        Assert.True(student.StatusCode == HttpStatusCode.Created, await student.Content.ReadAsStringAsync());
        return (profile, (await student.Content.ReadFromJsonAsync<StudentProfile>(TestJson))!);
    }

    private static JsonSerializerOptions TestJson => ProgramsTests.Json;

    private static async Task<List<string>> CellsAsync(HttpClient client, string path)
    {
        var response = await client.GetAsync($"/api/exports/{path}");
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        using var book = new XLWorkbook(await response.Content.ReadAsStreamAsync());
        return book.Worksheets.Single().CellsUsed().Select(c => c.GetFormattedString()).ToList();
    }

    [Fact]
    public async Task An_employee_cannot_export_all_students()
    {
        foreach (var position in new[] { "SalesConsultant", "AdmissionsOfficer", "FinanceOfficer", "Marketing", "Hospitality", "Employee" })
        {
            var employee = await factory.NewUserAsync("Staff", position: position);
            foreach (var table in Tables)
            {
                Assert.Equal(HttpStatusCode.Forbidden, (await employee.GetAsync($"/api/exports/{table}.xlsx")).StatusCode);
            }
        }
    }

    [Fact]
    public async Task A_market_managers_file_leaves_out_the_other_markets()
    {
        var ceo = await factory.AdminAsync();
        var arab = await SceneAsync(ceo, Market.ArabId);
        var turkmen = await SceneAsync(ceo, Market.TurkmenId);
        var manager = await factory.NewUserAsync("Staff", position: "MarketManager", markets: [Market.ArabId]);

        var students = await CellsAsync(manager, "students.xlsx");
        Assert.Contains(arab.Student.Code, students);
        Assert.DoesNotContain(turkmen.Student.Code, students);
        var agents = await CellsAsync(manager, "agents.xlsx");
        Assert.Contains(arab.Agent.FullName, agents);
        Assert.DoesNotContain(turkmen.Agent.FullName, agents);

        foreach (var management in new[] { ceo, await factory.NewUserAsync("Admin", position: "Deputy") })
        {
            Assert.Contains(turkmen.Student.Code, await CellsAsync(management, "students.xlsx"));
        }
    }

    [Fact]
    public async Task A_given_permission_exports_only_what_they_see()
    {
        var ceo = await factory.AdminAsync();
        var arab = await SceneAsync(ceo, Market.ArabId);
        var turkmen = await SceneAsync(ceo, Market.TurkmenId);
        var marketing = await factory.NewUserAsync("Staff", position: "Marketing", markets: [Market.TurkmenId]);
        var userId = (await marketing.GetFromJsonAsync<CurrentUser>("/api/auth/me"))!.Id;
        var given = await ceo.PostAsJsonAsync("/api/extra-permissions", new { userId, permissions = new[] { "data.export" } });
        Assert.True(given.IsSuccessStatusCode, await given.Content.ReadAsStringAsync());

        var students = await CellsAsync(marketing, "students.xlsx");
        Assert.Contains(turkmen.Student.Code, students);
        Assert.DoesNotContain(arab.Student.Code, students);
    }

    [Fact]
    public async Task The_file_says_where_it_comes_from_and_hides_phones_and_passports()
    {
        var ceo = await factory.AdminAsync();
        var (agent, student) = await SceneAsync(ceo, Market.ArabId);
        var manager = await factory.NewUserAsync("Staff", position: "MarketManager", markets: [Market.ArabId]);
        var me = (await manager.GetFromJsonAsync<CurrentUser>("/api/auth/me"))!;

        var search = Uri.EscapeDataString(student.PassportNumber!);
        var cells = await CellsAsync(manager, $"students.xlsx?lang=en&filter=MissingPapers&search={search}");
        Assert.Contains("Everest ERP · Students", cells);
        Assert.Contains($"Exported by: {me.FullName}", cells);
        Assert.Contains("Exported at: 2026-11-16 12:00 (Istanbul time)", cells);
        // The search found them by passport, but neither it nor the phone is written.
        Assert.DoesNotContain(cells, c => c.Contains(student.PassportNumber!) || c.Contains("123 99 11"));
        Assert.DoesNotContain(await CellsAsync(manager, "agents.xlsx"), c => c.Contains("000 77 88"));

        var all = await CellsAsync(manager, $"students.xlsx?search={search}");
        // Text that looks like a formula stays text.
        Assert.Contains(student.FullName, all);
        Assert.StartsWith("=1+1", student.FullName);
        Assert.Contains(agent.FullName, all);

        var log = (await ceo.GetFromJsonAsync<AuditPage>($"/api/audit?userId={me.Id}&action=export"))!.Items;
        Assert.Equal(3, log.Count);
        Assert.Equal(["Student", "Agent", "Student"], log.Select(l => l.EntityType));
        Assert.Equal(1, log[0].Details!.Value.GetProperty("rows").GetInt32());
        Assert.DoesNotContain(student.PassportNumber!, log[0].Details!.Value.ToString());
    }

    [Theory]
    [InlineData("ar", "الطلبات")]
    [InlineData("tr", "Başvurular")]
    public async Task Every_table_opens_in_the_readers_language(string lang, string title)
    {
        var ceo = await factory.AdminAsync();
        foreach (var table in Tables)
        {
            Assert.NotEmpty(await CellsAsync(ceo, $"{table}.xlsx?lang={lang}"));
        }

        Assert.Contains($"Everest ERP · {title}", await CellsAsync(ceo, $"applications.xlsx?lang={lang}"));
    }
}
