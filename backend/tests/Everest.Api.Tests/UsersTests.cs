using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Everest.Api.Auth;
using Everest.Api.Users;
using Everest.Domain.Agents;

namespace Everest.Api.Tests;

[Collection(ApiCollection.Name)]
public class UsersTests(ApiFactory factory)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private static string NewEmail(string prefix) => $"{prefix}-{Guid.NewGuid():N}@everest.test";

    private static async Task<UserSummary> CreateAsync(HttpClient admin, string role, Guid? agentId = null, string? email = null)
    {
        var response = await admin.PostAsJsonAsync("/api/users", new
        {
            fullName = "مستخدم تجريبي",
            email = email ?? NewEmail(role.ToLowerInvariant()),
            password = TestClients.TemporaryPassword,
            role,
            agentId,
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<UserSummary>())!;
    }

    private static async Task<HttpResponseMessage> LoginAsync(HttpClient client, string email, string password) =>
        await client.PostAsJsonAsync("/api/auth/login", new { email, password });

    private static async Task<string?> CodeAsync(HttpResponseMessage response)
    {
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.TryGetProperty("code", out var code) ? code.GetString() : null;
    }

    private async Task<Guid> NewAgentAsync(string name = "وكيل بدون حساب") =>
        await factory.WithDbAsync(async db =>
        {
            var agent = new Agent(name, "Turkey", "Istanbul", "+90");
            agent.MoveTo(await db.ArabMarketAsync());
            db.Agents.Add(agent);
            await db.SaveChangesAsync();
            return agent.Id;
        });

    [Fact]
    public async Task List_shows_role_linked_agent_and_status()
    {
        var admin = await factory.AdminAsync();
        var agentId = await NewAgentAsync("أحمد العلي");
        var created = await CreateAsync(admin, "Agent", agentId);

        var users = (await admin.GetFromJsonAsync<List<UserSummary>>("/api/users"))!;
        var row = Assert.Single(users, u => u.Id == created.Id);
        Assert.Equal("Agent", row.Role);
        Assert.Equal("أحمد العلي", row.AgentName);
        Assert.True(row.IsActive);
        Assert.True(row.MustChangePassword);
        Assert.Null(row.LockedUntil);
        Assert.Contains(users, u => u.Email == ApiFactory.AdminEmail && u.Role == "Admin" && !u.MustChangePassword);

        var staff = await factory.NewUserAsync("Staff");
        Assert.Equal(HttpStatusCode.Forbidden, (await staff.GetAsync("/api/users")).StatusCode);
    }

    [Fact]
    public async Task Agent_picker_says_how_many_accounts_each_agent_has()
    {
        var admin = await factory.AdminAsync();
        var free = await NewAgentAsync();
        var taken = await NewAgentAsync();
        await CreateAsync(admin, "Agent", taken);

        var available = (await admin.GetFromJsonAsync<List<AvailableAgent>>("/api/users/available-agents", Json))!;
        Assert.Equal(0, available.Single(a => a.Id == free).Logins);
        Assert.Equal(1, available.Single(a => a.Id == taken).Logins);
    }

    [Fact]
    public async Task New_users_must_choose_their_own_password_before_anything_else()
    {
        var admin = await factory.AdminAsync();
        var email = NewEmail("staff");
        await CreateAsync(admin, "Staff", email: email);

        var client = factory.NewClient();
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(client, email, TestClients.TemporaryPassword)).StatusCode);
        var me = (await client.GetFromJsonAsync<CurrentUser>("/api/auth/me"))!;
        Assert.True(me.MustChangePassword);

        var blocked = await client.GetAsync("/api/agents");
        Assert.Equal(HttpStatusCode.Forbidden, blocked.StatusCode);
        Assert.Equal("password_change_required", await CodeAsync(blocked));

        var same = await client.PostAsJsonAsync("/api/auth/change-password",
            new { currentPassword = TestClients.TemporaryPassword, newPassword = TestClients.TemporaryPassword });
        Assert.Equal(HttpStatusCode.BadRequest, same.StatusCode);

        var changed = await client.PostAsJsonAsync("/api/auth/change-password",
            new { currentPassword = TestClients.TemporaryPassword, newPassword = "my-own-password-9" });
        Assert.Equal(HttpStatusCode.NoContent, changed.StatusCode);

        // Same session, now unblocked.
        Assert.False((await client.GetFromJsonAsync<CurrentUser>("/api/auth/me"))!.MustChangePassword);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/agents")).StatusCode);
    }

    [Fact]
    public async Task Admin_can_edit_name_email_language_and_switch_staff_to_admin()
    {
        var admin = await factory.AdminAsync();
        var (staffClient, _) = await factory.NewUserWithEmailAsync("Staff");
        var staffId = (await staffClient.GetFromJsonAsync<CurrentUser>("/api/auth/me"))!.Id;
        var newEmail = NewEmail("renamed");

        var response = await admin.PutAsJsonAsync($"/api/users/{staffId}",
            new { fullName = "سارة الأحمد", email = newEmail, role = "Admin", preferredLanguage = "tr" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var updated = (await response.Content.ReadFromJsonAsync<UserSummary>())!;
        Assert.Equal("سارة الأحمد", updated.FullName);
        Assert.Equal(newEmail, updated.Email);
        Assert.Equal("Admin", updated.Role);
        Assert.Equal("tr", updated.PreferredLanguage);

        // Role changed: the old session (with the old role) ends; signing in with the new email works.
        Assert.Equal(HttpStatusCode.Unauthorized, (await staffClient.GetAsync("/api/auth/me")).StatusCode);
        var again = await factory.SignInAsync(newEmail, TestClients.UserPassword);
        Assert.Equal(HttpStatusCode.OK, (await again.GetAsync("/api/users")).StatusCode);
    }

    [Fact]
    public async Task Role_changes_are_limited()
    {
        var admin = await factory.AdminAsync();
        var adminId = (await admin.GetFromJsonAsync<CurrentUser>("/api/auth/me"))!.Id;
        var agentUser = await CreateAsync(admin, "Agent", await NewAgentAsync());
        var staff = await CreateAsync(admin, "Staff");

        async Task<HttpStatusCode> Put(Guid id, string role, string email) =>
            (await admin.PutAsJsonAsync($"/api/users/{id}", new { fullName = "x", email, role, preferredLanguage = "ar" })).StatusCode;

        Assert.Equal(HttpStatusCode.BadRequest, await Put(agentUser.Id, "Staff", agentUser.Email));
        Assert.Equal(HttpStatusCode.BadRequest, await Put(staff.Id, "Agent", staff.Email));
        Assert.Equal(HttpStatusCode.BadRequest, await Put(staff.Id, "Owner", staff.Email));
        Assert.Equal(HttpStatusCode.BadRequest, await Put(adminId, "Staff", ApiFactory.AdminEmail));
        // Someone else's email is taken.
        Assert.Equal(HttpStatusCode.BadRequest, await Put(staff.Id, "Staff", ApiFactory.AdminEmail));
        Assert.Equal(HttpStatusCode.NotFound, await Put(Guid.NewGuid(), "Staff", NewEmail("x")));
    }

    [Fact]
    public async Task Resetting_a_password_ends_sessions_unlocks_and_forces_a_new_password()
    {
        var admin = await factory.AdminAsync();
        var (client, email) = await factory.NewUserWithEmailAsync("Staff");
        var id = (await client.GetFromJsonAsync<CurrentUser>("/api/auth/me"))!.Id;

        // Lock the account with wrong passwords.
        for (var i = 0; i < 5; i++)
        {
            await LoginAsync(factory.NewClient(), email, "wrong-password-1");
        }

        var users = (await admin.GetFromJsonAsync<List<UserSummary>>("/api/users"))!;
        Assert.NotNull(users.Single(u => u.Id == id).LockedUntil);

        var weak = await admin.PostAsJsonAsync($"/api/users/{id}/reset-password", new { newPassword = "short" });
        Assert.Equal(HttpStatusCode.BadRequest, weak.StatusCode);

        var reset = await admin.PostAsJsonAsync($"/api/users/{id}/reset-password", new { newPassword = "fresh-temp-pass2" });
        Assert.Equal(HttpStatusCode.NoContent, reset.StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(factory.NewClient(), email, TestClients.UserPassword)).StatusCode);
        var fresh = factory.NewClient();
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(fresh, email, "fresh-temp-pass2")).StatusCode);
        Assert.True((await fresh.GetFromJsonAsync<CurrentUser>("/api/auth/me"))!.MustChangePassword);

        var row = (await admin.GetFromJsonAsync<List<UserSummary>>("/api/users"))!.Single(u => u.Id == id);
        Assert.Null(row.LockedUntil);
    }

    [Fact]
    public async Task Resetting_a_password_and_unlocking_an_account_are_written_to_the_activity_log()
    {
        var ceo = await factory.AdminAsync();
        var deputy = await factory.NewUserAsync("Admin", position: "Deputy");
        var deputyId = (await deputy.GetFromJsonAsync<CurrentUser>("/api/auth/me"))!.Id;
        var (_, email) = await factory.NewUserWithEmailAsync("Staff");
        var id = (await ceo.GetFromJsonAsync<List<UserSummary>>("/api/users"))!.Single(u => u.Email == email).Id;
        async Task<List<Everest.Api.Audit.AuditEntryDto>> LogAsync(string action) =>
            (await ceo.GetFromJsonAsync<Everest.Api.Audit.AuditPage>($"/api/audit?entityType=User&entityId={id}&action={action}"))!.Items;

        // R10-03: whoever resets a password could sign in as that person, so the log says who did it and when.
        Assert.Equal(HttpStatusCode.BadRequest, (await deputy.PostAsJsonAsync($"/api/users/{id}/reset-password", new { newPassword = "short" })).StatusCode);
        Assert.Empty(await LogAsync("password_reset"));
        Assert.Equal(HttpStatusCode.NoContent,
            (await deputy.PostAsJsonAsync($"/api/users/{id}/reset-password", new { newPassword = "fresh-temp-pass2" })).StatusCode);
        var reset = Assert.Single(await LogAsync("password_reset"));
        Assert.Equal((deputyId, "Deputy"), (reset.UserId, reset.UserPosition));
        // The line names the account and nothing of the password.
        Assert.Equal(email, reset.Details!.Value.GetProperty("account").GetString());
        Assert.DoesNotContain("fresh-temp-pass2", System.Text.Json.JsonSerializer.Serialize(reset));

        Assert.Equal(HttpStatusCode.NoContent, (await deputy.PostAsync($"/api/users/{id}/unlock", null)).StatusCode);
        var unlocked = Assert.Single(await LogAsync("account_unlocked"));
        Assert.Equal((deputyId, email), (unlocked.UserId, unlocked.Details!.Value.GetProperty("account").GetString()));
    }

    [Fact]
    public async Task Admin_cannot_reset_their_own_password_here()
    {
        var admin = await factory.AdminAsync();
        var me = (await admin.GetFromJsonAsync<CurrentUser>("/api/auth/me"))!;
        var response = await admin.PostAsJsonAsync($"/api/users/{me.Id}/reset-password", new { newPassword = "another-pass-3" });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Unlock_lets_a_locked_user_sign_in_again()
    {
        var admin = await factory.AdminAsync();
        var (client, email) = await factory.NewUserWithEmailAsync("Staff");
        var id = (await client.GetFromJsonAsync<CurrentUser>("/api/auth/me"))!.Id;
        for (var i = 0; i < 5; i++)
        {
            await LoginAsync(factory.NewClient(), email, "wrong-password-1");
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(factory.NewClient(), email, TestClients.UserPassword)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync($"/api/users/{id}/unlock", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(factory.NewClient(), email, TestClients.UserPassword)).StatusCode);
    }
}
