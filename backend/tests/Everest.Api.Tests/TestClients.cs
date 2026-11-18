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

    /// <summary>Creates an account through the admin API and returns a signed-in client for it.</summary>
    public static async Task<HttpClient> NewUserAsync(this ApiFactory factory, string role, Guid? agentId = null)
    {
        var admin = await factory.AdminAsync();
        var email = $"{role.ToLowerInvariant()}-{Guid.NewGuid():N}@everest.test";
        const string password = "user-password-1";
        var created = await admin.PostAsJsonAsync("/api/users", new { fullName = role, email, password, role, agentId });
        created.EnsureSuccessStatusCode();
        return await factory.SignInAsync(email, password);
    }
}
