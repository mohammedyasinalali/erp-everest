using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Everest.Api.Auth;
using Everest.Api.Users;

namespace Everest.Api.Tests;

[Collection(ApiCollection.Name)]
public class PositionsTests(ApiFactory factory)
{
    private static readonly object AgentBody = new { marketId = Everest.Domain.Agents.Market.ArabId, fullName = "وكيل", country = "Turkey", city = "Istanbul", phone = "+90 1" };

    private static async Task<string?> CodeAsync(HttpResponseMessage response)
    {
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.TryGetProperty("code", out var code) ? code.GetString() : null;
    }

    private static async Task<UserSummary> CreateAsync(HttpClient by, string position)
    {
        var response = await by.PostAsJsonAsync("/api/users", new
        {
            fullName = position,
            email = $"{position.ToLowerInvariant()}-{Guid.NewGuid():N}@everest.test",
            password = TestClients.TemporaryPassword,
            position,
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<UserSummary>())!;
    }

    [Fact]
    public async Task Position_decides_the_role_and_what_the_account_may_do()
    {
        var admin = await factory.AdminAsync();
        var manager = await CreateAsync(admin, "AdmissionsManager");
        Assert.Equal("Staff", manager.Role);
        Assert.Equal("AdmissionsManager", manager.Position);

        var deputy = await CreateAsync(admin, "Deputy");
        Assert.Equal("Admin", deputy.Role);

        var me = (await (await factory.AdminAsync()).GetFromJsonAsync<CurrentUser>("/api/auth/me"))!;
        Assert.Equal("Ceo", me.Position);
        Assert.Contains("audit.view", me.Permissions!);

        var unknown = await admin.PostAsJsonAsync("/api/users", new
        {
            fullName = "x", email = $"x-{Guid.NewGuid():N}@everest.test", password = TestClients.TemporaryPassword,
            position = "Boss",
        });
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
        var mismatch = await admin.PostAsJsonAsync("/api/users", new
        {
            fullName = "x", email = $"x-{Guid.NewGuid():N}@everest.test", password = TestClients.TemporaryPassword,
            position = "SalesConsultant", role = "Admin",
        });
        Assert.Equal(HttpStatusCode.BadRequest, mismatch.StatusCode);
    }

    [Fact]
    public async Task Only_management_market_and_admissions_managers_add_agents()
    {
        var consultant = await factory.NewUserAsync("Staff", position: "SalesConsultant");
        Assert.Equal(HttpStatusCode.Forbidden, (await consultant.PostAsJsonAsync("/api/agents", AgentBody)).StatusCode);
        // Seeing agents is still allowed.
        Assert.Equal(HttpStatusCode.OK, (await consultant.GetAsync("/api/agents")).StatusCode);

        foreach (var position in new[] { "MarketManager", "AdmissionsManager" })
        {
            var manager = await factory.NewUserAsync("Staff", position: position);
            Assert.Equal(HttpStatusCode.Created, (await manager.PostAsJsonAsync("/api/agents", AgentBody)).StatusCode);
        }
    }

    [Fact]
    public async Task Deputy_manages_staff_accounts_but_not_managers_or_the_ceo()
    {
        var deputy = await factory.NewUserAsync("Admin", position: "Deputy");

        var employee = await CreateAsync(deputy, "SalesConsultant");
        var toManager = await deputy.PutAsJsonAsync($"/api/users/{employee.Id}", new
        {
            fullName = employee.FullName, email = employee.Email, position = "SalesManager",
        });
        Assert.Equal(HttpStatusCode.Forbidden, toManager.StatusCode);
        Assert.Equal("ceo_only", await CodeAsync(toManager));

        var asManager = await deputy.PostAsJsonAsync("/api/users", new
        {
            fullName = "x", email = $"x-{Guid.NewGuid():N}@everest.test", password = TestClients.TemporaryPassword,
            position = "AdmissionsManager",
        });
        Assert.Equal(HttpStatusCode.Forbidden, asManager.StatusCode);

        var ceoId = (await (await factory.AdminAsync()).GetFromJsonAsync<CurrentUser>("/api/auth/me"))!.Id;
        Assert.Equal(HttpStatusCode.Forbidden, (await deputy.PostAsync($"/api/users/{ceoId}/deactivate", null)).StatusCode);
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await deputy.PostAsJsonAsync($"/api/users/{ceoId}/reset-password", new { newPassword = "another-pass-1" })).StatusCode);

        // Staff accounts are the deputy's to manage.
        Assert.Equal(HttpStatusCode.NoContent, (await deputy.PostAsync($"/api/users/{employee.Id}/deactivate", null)).StatusCode);

        // Other staff can't manage accounts at all.
        var manager = await factory.NewUserAsync("Staff", position: "AdmissionsManager");
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.GetAsync("/api/users")).StatusCode);
    }

    [Fact]
    public async Task Changing_a_position_signs_the_user_out()
    {
        var admin = await factory.AdminAsync();
        var (client, email) = await factory.NewUserWithEmailAsync("Staff", position: "SalesConsultant");
        var id = (await client.GetFromJsonAsync<CurrentUser>("/api/auth/me"))!.Id;

        var changed = await admin.PutAsJsonAsync($"/api/users/{id}", new { fullName = "Staff", email, position = "SalesManager" });
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.Equal("SalesManager", (await changed.Content.ReadFromJsonAsync<UserSummary>())!.Position);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/me")).StatusCode);
    }
}
