using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;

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
        this ApiFactory factory, string role, Guid? agentId = null, string? position = null)
    {
        var (client, _) = await factory.NewUserWithEmailAsync(role, agentId, position);
        return client;
    }

    /// <summary>A staff member who may add agents (R03-01), for tests that need agents.</summary>
    public static Task<HttpClient> NewMarketManagerAsync(this ApiFactory factory) =>
        factory.NewUserAsync("Staff", position: "ArabMarketManager");

    /// <summary>
    /// A staff member who adds agents and isn't limited to one market (the admissions manager), for tests
    /// about students that aren't about markets: a market manager only works with their market's agents' students.
    /// </summary>
    public static Task<HttpClient> NewAgentsStaffAsync(this ApiFactory factory) =>
        factory.NewUserAsync("Staff", position: "AdmissionsManager");

    public static async Task<(HttpClient Client, string Email)> NewUserWithEmailAsync(
        this ApiFactory factory, string role, Guid? agentId = null, string? position = null)
    {
        var admin = await factory.AdminAsync();
        var email = $"{role.ToLowerInvariant()}-{Guid.NewGuid():N}@everest.test";
        var created = await admin.PostAsJsonAsync(
            "/api/users", new { fullName = role, email, password = TemporaryPassword, role, agentId, position });
        created.EnsureSuccessStatusCode();
        var client = await factory.SignInAsync(email, TemporaryPassword);
        var changed = await client.PostAsJsonAsync(
            "/api/auth/change-password", new { currentPassword = TemporaryPassword, newPassword = UserPassword });
        changed.EnsureSuccessStatusCode();
        return (client, email);
    }
}
