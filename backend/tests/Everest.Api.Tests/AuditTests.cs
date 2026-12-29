using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Everest.Api.Audit;
using Everest.Api.Auth;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Tests;

[Collection(ApiCollection.Name)]
public class AuditTests(ApiFactory factory)
{
    private static async Task<List<AuditEntryDto>> LogAsync(HttpClient client, string query) =>
        (await client.GetFromJsonAsync<AuditPage>("/api/audit?" + query))!.Items;

    private static async Task<Guid> NewAgentAsync(HttpClient client, string name)
    {
        var created = await client.PostAsJsonAsync("/api/agents", new { marketId = Everest.Domain.Agents.Market.ArabId, fullName = name, country = "Turkey", city = "Istanbul", phone = "+90 1" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var json = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("id").GetGuid();
    }

    [Fact]
    public async Task Records_who_added_changed_and_opened_a_record()
    {
        var (manager, _) = await factory.NewUserWithEmailAsync("Staff", position: "MarketManager");
        var managerId = (await manager.GetFromJsonAsync<CurrentUser>("/api/auth/me"))!.Id;
        var id = await NewAgentAsync(manager, "قبل");
        var updated = await manager.PutAsJsonAsync($"/api/agents/{id}", new { fullName = "بعد", country = "Turkey", city = "Istanbul", phone = "+90 1" });
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await manager.GetAsync($"/api/agents/{id}")).StatusCode);

        var lines = await LogAsync(await factory.AdminAsync(), $"entityType=Agent&entityId={id}");
        Assert.Equal(["view", "update", "create"], lines.Select(l => l.Action));
        Assert.All(lines, l => Assert.Equal(managerId, l.UserId));
        Assert.All(lines, l => Assert.Equal("MarketManager", l.UserPosition));
        Assert.Equal("قبل", lines[2].Details!.Value.GetProperty("FullName").GetString());
        var change = lines[1].Details!.Value.GetProperty("FullName");
        Assert.Equal("قبل", change[0].GetString());
        Assert.Equal("بعد", change[1].GetString());
    }

    [Fact]
    public async Task Records_sign_ins_and_never_password_hashes()
    {
        var (client, _) = await factory.NewUserWithEmailAsync("Staff", position: "Marketing");
        var id = (await client.GetFromJsonAsync<CurrentUser>("/api/auth/me"))!.Id;
        var lines = await LogAsync(await factory.AdminAsync(), $"userId={id}");
        Assert.Contains(lines, l => l.Action == "sign_in");

        var all = await factory.WithDbAsync(db => db.AuditEntries.Where(a => a.Details != null).Select(a => a.Details!).ToListAsync());
        Assert.DoesNotContain(all, d => d.Contains("PasswordHash") || d.Contains("SecurityStamp") || d.Contains("AQAAAA"));
    }

    [Fact]
    public async Task Deputy_does_not_see_the_ceos_own_activity_and_staff_see_nothing()
    {
        var ceo = await factory.AdminAsync();
        var ceoAgent = await NewAgentAsync(ceo, "وكيل المدير");
        var deputy = await factory.NewUserAsync("Admin", position: "Deputy");
        var deputyAgent = await NewAgentAsync(deputy, "وكيل النائب");

        Assert.Empty(await LogAsync(deputy, $"entityType=Agent&entityId={ceoAgent}"));
        Assert.NotEmpty(await LogAsync(deputy, $"entityType=Agent&entityId={deputyAgent}"));
        Assert.NotEmpty(await LogAsync(ceo, $"entityType=Agent&entityId={ceoAgent}"));
        Assert.NotEmpty(await LogAsync(ceo, $"entityType=Agent&entityId={deputyAgent}"));

        var manager = await factory.NewMarketManagerAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.GetAsync("/api/audit")).StatusCode);
    }

    [Fact]
    public async Task Records_prints_and_deletes_and_what_is_opened_on_every_screen()
    {
        var ceo = await factory.AdminAsync();
        var deputy = await factory.NewUserAsync("Admin", position: "Deputy");
        var me = (await deputy.GetFromJsonAsync<CurrentUser>("/api/auth/me"))!.Id;

        // A deleted program and a deleted holiday leave what they were behind them.
        var program = await PartnersTests.ReadAsync<Everest.Api.Programs.ProgramRow>(await deputy.PostAsJsonAsync("/api/programs", new
        {
            universityId = await ProgramsTests.UniversityAsync(ceo), name = "برنامج للحذف", degree = "Bachelor", language = "English", annualFee = 1000, currency = "USD",
        }), HttpStatusCode.Created);
        Assert.Equal(HttpStatusCode.NoContent, (await deputy.DeleteAsync($"/api/programs/{program.Id}")).StatusCode);
        // One that students applied to stays.
        var applied = await PartnersTests.ApplicationAsync(ceo, await ProgramsTests.UniversityAsync(ceo));
        var used = await factory.WithDbAsync(db => db.Applications.Where(a => a.Id == applied.Application.Id).Select(a => a.ProgramId).SingleAsync());
        var refused = await deputy.DeleteAsync($"/api/programs/{used}");
        Assert.Equal((HttpStatusCode.Conflict, "in_use"), (refused.StatusCode, await PartnersTests.CodeAsync(refused)));
        var holiday = await PartnersTests.ReadAsync<Everest.Api.Calendar.HolidayDto>(
            await deputy.PostAsJsonAsync("/api/calendar/holidays", new { name = "عطلة للحذف", startsOn = "2031-05-01", endsOn = "2031-05-01" }), HttpStatusCode.Created);
        Assert.Equal(HttpStatusCode.NoContent, (await deputy.DeleteAsync($"/api/calendar/holidays/{holiday.Id}")).StatusCode);
        var deleted = await LogAsync(ceo, $"userId={me}&action=delete");
        Assert.Equal(["عطلة للحذف", "برنامج للحذف"], deleted.Select(l => l.Details!.Value.GetProperty("Name").GetString()));

        // The dashboard, a figure's details and the treasury: once, however often the open page reloads.
        foreach (var url in new[] { "/api/reports/management", "/api/reports/management", "/api/reports/management/profit", "/api/treasury", "/api/payroll/months/2026-11" })
        {
            Assert.Equal(HttpStatusCode.OK, (await deputy.GetAsync(url)).StatusCode);
        }

        // What wasn't found wasn't opened.
        Assert.Equal(HttpStatusCode.NotFound, (await deputy.GetAsync($"/api/grants/{Guid.NewGuid()}")).StatusCode);
        Assert.Equal(
            [("ManagementReport", null), ("ManagementReport", "profit"), ("PayrollMonth", "2026-11"), ("Treasury", (string?)null)],
            (await LogAsync(ceo, $"userId={me}&action=view")).Select(l => (l.EntityType!, l.EntityId)).Order());

        // R10-03: a print is told by the page: the record behind it, or the page alone.
        var id = Guid.NewGuid();
        foreach (var path in new[] { $"/payroll/payslips/{id}", "/treasury/budgets" })
        {
            Assert.Equal(HttpStatusCode.NoContent, (await deputy.PostAsJsonAsync("/api/audit/print", new { path })).StatusCode);
        }

        Assert.Equal(HttpStatusCode.BadRequest, (await deputy.PostAsJsonAsync("/api/audit/print", new { path = "/students?search=N1234567" })).StatusCode);
        var prints = await LogAsync(ceo, $"userId={me}&action=print");
        Assert.Equal([("/treasury/budgets", null), ($"/payroll/payslips/{id}", "Payslip")],
            prints.Select(l => (l.Details!.Value.GetProperty("page").GetString()!, l.EntityType)));
        Assert.Equal(id.ToString(), prints[1].EntityId);
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClient().PostAsJsonAsync("/api/audit/print", new { path = "/" })).StatusCode);

        // The log itself stays closed to everyone else, whoever they are.
        var marketing = await factory.NewUserAsync("Staff", position: "Marketing");
        Assert.Equal(HttpStatusCode.Forbidden, (await marketing.GetAsync("/api/audit")).StatusCode);
    }

    [Fact]
    public async Task The_database_refuses_to_change_or_delete_the_log()
    {
        await NewAgentAsync(await factory.AdminAsync(), "أي وكيل");
        await Assert.ThrowsAnyAsync<Exception>(() => factory.WithDbAsync(db =>
            db.Database.ExecuteSqlRawAsync("UPDATE audit_entries SET action = 'x'")));
        await Assert.ThrowsAnyAsync<Exception>(() => factory.WithDbAsync(db =>
            db.Database.ExecuteSqlRawAsync("DELETE FROM audit_entries")));
    }
}
