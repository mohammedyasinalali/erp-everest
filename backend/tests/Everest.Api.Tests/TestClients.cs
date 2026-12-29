using System.Net.Http.Json;
using Everest.Api.Auth;
using Everest.Domain.Agents;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Tests;

internal static class TestClients
{
    public static HttpClient NewClient(this ApiFactory factory) =>
        factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });

    public static async Task<HttpClient> SignInAsync(this ApiFactory factory, string email, string password)
    {
        var client = factory.NewClient();
        var response = await client.PostAsJsonAsync("/api/auth/login", new { email, password });
        response.EnsureSuccessStatusCode();
        return client;
    }

    public static Task<HttpClient> AdminAsync(this ApiFactory factory) =>
        factory.SignInAsync(ApiFactory.AdminEmail, ApiFactory.AdminPassword);

    public const string TemporaryPassword = "temp-password-1";
    public const string UserPassword = "user-password-1";

    /// <summary>
    /// Creates an account through the admin API and returns a signed-in client for it, after the
    /// user replaced the admin's temporary password (as the app requires on first sign-in).
    /// </summary>
    public static async Task<HttpClient> NewUserAsync(
        this ApiFactory factory, string role, Guid? agentId = null, string? position = null, Guid[]? markets = null)
    {
        var (client, _) = await factory.NewUserWithEmailAsync(role, agentId, position, markets);
        return client;
    }

    public static Task<Market> ArabMarketAsync(this EverestDbContext db) => db.Markets.SingleAsync(m => m.Id == Market.ArabId);

    /// <summary>Makes the user responsible for the student, so they see them whatever their markets.</summary>
    public static async Task MakeResponsibleAsync(this ApiFactory factory, HttpClient user, Guid studentId)
    {
        var userId = (await user.GetFromJsonAsync<CurrentUser>("/api/auth/me"))!.Id;
        var admin = await factory.AdminAsync();
        (await admin.PutAsJsonAsync($"/api/students/{studentId}/responsible", new { userId })).EnsureSuccessStatusCode();
    }

    /// <summary>A staff member who may add agents (R03-01), for tests that need agents.</summary>
    public static Task<HttpClient> NewMarketManagerAsync(this ApiFactory factory) =>
        factory.NewUserAsync("Staff", position: "MarketManager");

    /// <summary>
    /// A staff member who adds agents and works with every market (the admissions manager), for tests
    /// about students that aren't about markets: a market manager only works with their market's agents' students.
    /// </summary>
    public static Task<HttpClient> NewAgentsStaffAsync(this ApiFactory factory) =>
        factory.NewUserAsync("Staff", position: "AdmissionsManager");

    /// <summary>Someone who keeps the fees catalog (the university relations manager): universities, programs, the import.</summary>
    public static Task<HttpClient> NewCatalogKeeperAsync(this ApiFactory factory) =>
        factory.NewUserAsync("Staff", position: "UniversityRelationsManager");

    /// <summary>
    /// <paramref name="markets"/> left out: the Arab one for a market manager and all of them for other staff, for the
    /// tests that aren't about who sees what.
    /// </summary>
    public static async Task<(HttpClient Client, string Email)> NewUserWithEmailAsync(
        this ApiFactory factory, string role, Guid? agentId = null, string? position = null, Guid[]? markets = null)
    {
        var marketIds = markets ?? (role != "Staff" ? null
            : position == "MarketManager" ? [Market.ArabId]
            : [Market.ArabId, Market.IranianId, Market.TurkmenId, Market.FounderId]);
        var admin = await factory.AdminAsync();
        var email = $"{role.ToLowerInvariant()}-{Guid.NewGuid():N}@everest.test";
        var created = await admin.PostAsJsonAsync(
            "/api/users", new { fullName = role, email, password = TemporaryPassword, role, agentId, position, marketIds });
        created.EnsureSuccessStatusCode();
        var client = await factory.SignInAsync(email, TemporaryPassword);
        var changed = await client.PostAsJsonAsync(
            "/api/auth/change-password", new { currentPassword = TemporaryPassword, newPassword = UserPassword });
        changed.EnsureSuccessStatusCode();
        return (client, email);
    }
}
