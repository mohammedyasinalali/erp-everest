using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Everest.Api.Auth;
using Everest.Api.Users;
using Everest.Domain.Agents;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Everest.Api.Tests;

[Collection(ApiCollection.Name)]
public class AuthTests(ApiFactory factory)
{
    private HttpClient NewClient() => factory.NewClient();

    private static string NewEmail(string prefix) => $"{prefix}-{Guid.NewGuid():N}@everest.test";

    private static async Task<HttpResponseMessage> LoginAsync(HttpClient client, string email, string password) =>
        await client.PostAsJsonAsync("/api/auth/login", new { email, password });

    private async Task<HttpClient> AdminAsync()
    {
        var client = NewClient();
        (await LoginAsync(client, ApiFactory.AdminEmail, ApiFactory.AdminPassword)).EnsureSuccessStatusCode();
        return client;
    }

    private async Task<Guid> CreateAgentAsync()
    {
        return await factory.WithDbAsync(async db =>
        {
            var agent = new Agent("رامي حداد", "Turkey", "Gaziantep", "+90 555 000 00 00");
            agent.MoveTo(await db.ArabMarketAsync());
            db.Agents.Add(agent);
            await db.SaveChangesAsync();
            return agent.Id;
        });
    }

    private static async Task<string?> ErrorCodeAsync(HttpResponseMessage response)
    {
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.TryGetProperty("code", out var code) ? code.GetString() : null;
    }

    [Fact]
    public async Task Seeded_admin_can_sign_in_and_read_their_profile()
    {
        var client = NewClient();
        var login = await LoginAsync(client, ApiFactory.AdminEmail, ApiFactory.AdminPassword);

        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var cookie = Assert.Single(login.Headers.GetValues("Set-Cookie"), c => c.StartsWith("everest.auth="));
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);

        var me = await client.GetFromJsonAsync<CurrentUser>("/api/auth/me");
        Assert.Equal("Admin", me!.Role);
        Assert.Equal("Test Admin", me.FullName);
    }

    [Fact]
    public async Task Wrong_password_and_unknown_email_get_the_same_answer()
    {
        var wrongPassword = await LoginAsync(NewClient(), ApiFactory.AdminEmail, "not-the-password1");
        var unknownEmail = await LoginAsync(NewClient(), NewEmail("nobody"), "whatever-password1");

        Assert.Equal(HttpStatusCode.Unauthorized, wrongPassword.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, unknownEmail.StatusCode);
        Assert.Equal("invalid_credentials", await ErrorCodeAsync(wrongPassword));
        Assert.Equal("invalid_credentials", await ErrorCodeAsync(unknownEmail));
    }

    [Theory]
    [InlineData("GET", "/api/auth/me")]
    [InlineData("GET", "/api/users")]
    [InlineData("POST", "/api/auth/change-password")]
    public async Task Endpoints_require_sign_in(string method, string url)
    {
        var response = await NewClient().SendAsync(new HttpRequestMessage(new HttpMethod(method), url)
        {
            Content = method == "POST" ? JsonContent.Create(new { }) : null,
        });
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Logout_ends_the_session()
    {
        var client = await AdminAsync();
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync("/api/auth/logout", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/me")).StatusCode);
    }

    [Fact]
    public async Task Staff_can_sign_in_but_cannot_manage_users()
    {
        var admin = await AdminAsync();
        var email = NewEmail("staff");
        var created = await admin.PostAsJsonAsync("/api/users",
            new { fullName = "سارة", email, password = "staff-password-1", role = "Staff" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        var staff = NewClient();
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(staff, email, "staff-password-1")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await staff.GetAsync("/api/users")).StatusCode);
    }

    [Fact]
    public async Task Agent_account_is_linked_to_its_agent()
    {
        var admin = await AdminAsync();
        var agentId = await CreateAgentAsync();
        var email = NewEmail("agent");

        var created = await admin.PostAsJsonAsync("/api/users",
            new { fullName = "رامي حداد", email, password = "agent-password-1", role = "Agent", agentId });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        var agent = NewClient();
        await LoginAsync(agent, email, "agent-password-1");
        var me = await agent.GetFromJsonAsync<CurrentUser>("/api/auth/me");
        Assert.Equal("Agent", me!.Role);
        Assert.Equal(agentId, me.AgentId);
        Assert.Equal(HttpStatusCode.Forbidden, (await agent.GetAsync("/api/users")).StatusCode);
    }

    [Fact]
    public async Task Agent_accounts_need_a_valid_agent()
    {
        var admin = await AdminAsync();
        var agentId = await CreateAgentAsync();

        var noAgent = await admin.PostAsJsonAsync("/api/users",
            new { fullName = "x", email = NewEmail("a"), password = "agent-password-1", role = "Agent" });
        var unknownAgent = await admin.PostAsJsonAsync("/api/users",
            new { fullName = "x", email = NewEmail("a"), password = "agent-password-1", role = "Agent", agentId = Guid.NewGuid() });
        var staffWithAgent = await admin.PostAsJsonAsync("/api/users",
            new { fullName = "x", email = NewEmail("s"), password = "staff-password-1", role = "Staff", agentId });
        var first = await admin.PostAsJsonAsync("/api/users",
            new { fullName = "x", email = NewEmail("a"), password = "agent-password-1", role = "Agent", agentId });
        var second = await admin.PostAsJsonAsync("/api/users",
            new { fullName = "x", email = NewEmail("a"), password = "agent-password-1", role = "Agent", agentId });

        Assert.Equal(HttpStatusCode.BadRequest, noAgent.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, unknownAgent.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, staffWithAgent.StatusCode);
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        // Another of the agent's staff.
        Assert.Equal(HttpStatusCode.Created, second.StatusCode);
    }

    [Fact]
    public async Task Invalid_user_requests_are_rejected()
    {
        var admin = await AdminAsync();

        var badRole = await admin.PostAsJsonAsync("/api/users",
            new { fullName = "x", email = NewEmail("r"), password = "some-password-1", role = "Owner" });
        var weakPassword = await admin.PostAsJsonAsync("/api/users",
            new { fullName = "x", email = NewEmail("w"), password = "short", role = "Staff" });
        var badEmail = await admin.PostAsJsonAsync("/api/users",
            new { fullName = "x", email = "not-an-email", password = "some-password-1", role = "Staff" });
        var duplicate = await admin.PostAsJsonAsync("/api/users",
            new { fullName = "x", email = ApiFactory.AdminEmail, password = "some-password-1", role = "Staff" });

        Assert.Equal(HttpStatusCode.BadRequest, badRole.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, weakPassword.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, badEmail.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, duplicate.StatusCode);
    }

    [Fact]
    public async Task Suspended_agents_cannot_sign_in()
    {
        var admin = await AdminAsync();
        var agentId = await CreateAgentAsync();
        var email = NewEmail("agent");
        await admin.PostAsJsonAsync("/api/users",
            new { fullName = "x", email, password = "agent-password-1", role = "Agent", agentId });

        await factory.WithDbAsync(async db =>
        {
            var agent = await db.Agents.SingleAsync(a => a.Id == agentId);
            agent.Suspend();
            return await db.SaveChangesAsync();
        });

        var login = await LoginAsync(NewClient(), email, "agent-password-1");
        Assert.Equal(HttpStatusCode.Unauthorized, login.StatusCode);
    }

    [Fact]
    public async Task Deactivated_users_cannot_sign_in_until_reactivated()
    {
        var admin = await AdminAsync();
        var email = NewEmail("staff");
        var created = await admin.PostAsJsonAsync("/api/users",
            new { fullName = "x", email, password = "staff-password-1", role = "Staff" });
        var user = await created.Content.ReadFromJsonAsync<UserSummary>();

        await admin.PostAsync($"/api/users/{user!.Id}/deactivate", null);
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(NewClient(), email, "staff-password-1")).StatusCode);

        await admin.PostAsync($"/api/users/{user.Id}/activate", null);
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(NewClient(), email, "staff-password-1")).StatusCode);
    }

    [Fact]
    public async Task A_stopped_account_stops_at_once_on_every_device()
    {
        // As in production: a session is read again from the accounts once a minute, and the tests' clock never moves.
        using var production = factory.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
            s.Configure<SecurityStampValidatorOptions>(o => o.ValidationInterval = TimeSpan.FromMinutes(1))));
        HttpClient Device() => production.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        var admin = Device();
        (await LoginAsync(admin, ApiFactory.AdminEmail, ApiFactory.AdminPassword)).EnsureSuccessStatusCode();
        var email = NewEmail("staff");
        var created = await admin.PostAsJsonAsync("/api/users",
            new { fullName = "x", email, password = "staff-password-1", role = "Staff", position = "Hospitality" });
        var user = await created.Content.ReadFromJsonAsync<UserSummary>();
        var (phone, computer) = (Device(), Device());
        (await LoginAsync(phone, email, "staff-password-1")).EnsureSuccessStatusCode();
        (await phone.PostAsJsonAsync("/api/auth/change-password", new { currentPassword = "staff-password-1", newPassword = "staff-password-2" }))
            .EnsureSuccessStatusCode();
        (await LoginAsync(computer, email, "staff-password-2")).EnsureSuccessStatusCode();
        foreach (var device in new[] { phone, computer })
        {
            Assert.Equal(HttpStatusCode.OK, (await device.GetAsync("/api/notifications")).StatusCode);
        }

        // R11-01: the next request from either device is refused, not the one a minute later.
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync($"/api/users/{user!.Id}/deactivate", null)).StatusCode);
        foreach (var device in new[] { phone, computer })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await device.GetAsync("/api/notifications")).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await device.GetAsync("/api/auth/me")).StatusCode);
        }

        // Whoever stopped it goes on working.
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/api/auth/me")).StatusCode);
    }

    [Fact]
    public async Task Admin_cannot_deactivate_themselves()
    {
        var admin = await AdminAsync();
        var me = await admin.GetFromJsonAsync<CurrentUser>("/api/auth/me");
        var response = await admin.PostAsync($"/api/users/{me!.Id}/deactivate", null);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Account_locks_after_five_wrong_passwords()
    {
        var admin = await AdminAsync();
        var email = NewEmail("lock");
        await admin.PostAsJsonAsync("/api/users",
            new { fullName = "x", email, password = "right-password-1", role = "Staff" });

        for (var i = 0; i < 5; i++)
        {
            await LoginAsync(NewClient(), email, "wrong-password-1");
        }

        var response = await LoginAsync(NewClient(), email, "right-password-1");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("locked_out", await ErrorCodeAsync(response));
    }

    [Fact]
    public async Task Unknown_emails_lock_like_real_accounts_so_lockout_reveals_nothing()
    {
        var email = NewEmail("ghost");
        for (var i = 0; i < 5; i++)
        {
            Assert.Equal("invalid_credentials", await ErrorCodeAsync(await LoginAsync(NewClient(), email, "wrong-password-1")));
        }

        var response = await LoginAsync(NewClient(), email, "wrong-password-1");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("locked_out", await ErrorCodeAsync(response));

        // Case and spaces don't give a fresh set of attempts.
        Assert.Equal("locked_out", await ErrorCodeAsync(await LoginAsync(NewClient(), $" {email.ToUpperInvariant()} ", "x-password-1")));
    }

    [Fact]
    public async Task Remember_me_keeps_the_session_for_14_days()
    {
        var remembered = await NewClient().PostAsJsonAsync("/api/auth/login",
            new { email = ApiFactory.AdminEmail, password = ApiFactory.AdminPassword, rememberMe = true });
        var cookie = Assert.Single(remembered.Headers.GetValues("Set-Cookie"), c => c.StartsWith("everest.auth="));
        var expires = DateTimeOffset.Parse(cookie.Split(';').Select(p => p.Trim())
            .Single(p => p.StartsWith("expires=", StringComparison.OrdinalIgnoreCase))["expires=".Length..]);
        Assert.InRange(expires - FixedTimeProvider.Now, TimeSpan.FromDays(13.9), TimeSpan.FromDays(60));

        // Without it, the cookie ends with the browser (and the 8-hour session).
        var session = await LoginAsync(NewClient(), ApiFactory.AdminEmail, ApiFactory.AdminPassword);
        var sessionCookie = Assert.Single(session.Headers.GetValues("Set-Cookie"), c => c.StartsWith("everest.auth="));
        Assert.DoesNotContain("expires=", sessionCookie, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task User_can_change_their_password_and_stay_signed_in()
    {
        var admin = await AdminAsync();
        var email = NewEmail("pw");
        await admin.PostAsJsonAsync("/api/users",
            new { fullName = "x", email, password = "first-password-1", role = "Staff" });
        var client = NewClient();
        await LoginAsync(client, email, "first-password-1");

        var wrong = await client.PostAsJsonAsync("/api/auth/change-password",
            new { currentPassword = "nope-password-1", newPassword = "second-password-2" });
        var ok = await client.PostAsJsonAsync("/api/auth/change-password",
            new { currentPassword = "first-password-1", newPassword = "second-password-2" });

        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, ok.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(NewClient(), email, "first-password-1")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(NewClient(), email, "second-password-2")).StatusCode);
    }
}
