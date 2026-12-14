using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Everest.Api.Auth;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Everest.Api.Tests;

/// <summary>The API as in production: management and accounting must use two-step sign-in.</summary>
public sealed class TwoFactorApiFactory : ApiFactory
{
    protected override string DatabaseName => "everest_api_2fa_test";

    protected override bool RequireTwoFactor => true;
}

public class TwoFactorTests(TwoFactorApiFactory factory) : IClassFixture<TwoFactorApiFactory>
{
    private static readonly SemaphoreSlim CeoSetup = new(1, 1);
    private static string? _ceoKey;

    private HttpClient NewClient() => factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });

    private static async Task<string?> CodeAsync(HttpResponseMessage response)
    {
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.TryGetProperty("code", out var code) ? code.GetString() : null;
    }

    /// <summary>Turns two-step sign-in on for the signed-in user; returns the key and the recovery codes.</summary>
    private static async Task<(string Key, RecoveryCodes Codes)> EnableAsync(HttpClient client)
    {
        var setup = (await (await client.PostAsync("/api/auth/two-factor/setup", null)).Content.ReadFromJsonAsync<TwoFactorSetup>())!;
        Assert.StartsWith("otpauth://totp/Everest", setup.AuthenticatorUri);
        var enabled = await client.PostAsJsonAsync("/api/auth/two-factor/enable", new { code = Totp.Code(setup.SharedKey) });
        Assert.Equal(HttpStatusCode.OK, enabled.StatusCode);
        return (setup.SharedKey, (await enabled.Content.ReadFromJsonAsync<RecoveryCodes>())!);
    }

    private async Task<HttpClient> SignInWithCodeAsync(string email, string password, string key)
    {
        var client = NewClient();
        var first = await client.PostAsJsonAsync("/api/auth/login", new { email, password });
        Assert.Equal(HttpStatusCode.Unauthorized, first.StatusCode);
        Assert.Equal("two_factor_required", await CodeAsync(first));
        var second = await client.PostAsJsonAsync("/api/auth/login/two-factor", new { code = Totp.Code(key) });
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        return client;
    }

    /// <summary>The seeded CEO, with two-step sign-in set up once for all tests here.</summary>
    private async Task<HttpClient> CeoAsync()
    {
        await CeoSetup.WaitAsync();
        try
        {
            if (_ceoKey is null)
            {
                var client = await factory.SignInAsync(ApiFactory.AdminEmail, ApiFactory.AdminPassword);
                (_ceoKey, _) = await EnableAsync(client);
                return client;
            }
        }
        finally
        {
            CeoSetup.Release();
        }

        return await SignInWithCodeAsync(ApiFactory.AdminEmail, ApiFactory.AdminPassword, _ceoKey);
    }

    private async Task<(HttpClient Client, string Email)> NewAccountAsync(HttpClient ceo, string position)
    {
        var email = $"{position.ToLowerInvariant()}-{Guid.NewGuid():N}@everest.test";
        var created = await ceo.PostAsJsonAsync("/api/users", new
        {
            fullName = position, email, password = TestClients.TemporaryPassword, position,
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var client = await factory.SignInAsync(email, TestClients.TemporaryPassword);
        var changed = await client.PostAsJsonAsync("/api/auth/change-password", new
        {
            currentPassword = TestClients.TemporaryPassword, newPassword = TestClients.UserPassword,
        });
        Assert.Equal(HttpStatusCode.NoContent, changed.StatusCode);
        return (client, email);
    }

    [Fact]
    public async Task Management_must_set_up_two_step_sign_in_before_using_the_app()
    {
        var ceo = await CeoAsync();
        var (deputy, _) = await NewAccountAsync(ceo, "Deputy");

        var me = (await deputy.GetFromJsonAsync<CurrentUser>("/api/auth/me"))!;
        Assert.True(me.MustSetUpTwoFactor);
        var blocked = await deputy.GetAsync("/api/agents");
        Assert.Equal(HttpStatusCode.Forbidden, blocked.StatusCode);
        Assert.Equal("two_factor_setup_required", await CodeAsync(blocked));

        // A wrong code doesn't turn it on.
        await deputy.PostAsync("/api/auth/two-factor/setup", null);
        var wrong = await deputy.PostAsJsonAsync("/api/auth/two-factor/enable", new { code = "000000" });
        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);

        var (_, codes) = await EnableAsync(deputy);
        Assert.Equal(10, codes.Codes.Count);
        Assert.Equal(HttpStatusCode.OK, (await deputy.GetAsync("/api/agents")).StatusCode);
        Assert.False((await deputy.GetFromJsonAsync<CurrentUser>("/api/auth/me"))!.MustSetUpTwoFactor);

        // Required for the position: they can't turn it off themselves.
        var off = await deputy.PostAsJsonAsync("/api/auth/two-factor/disable", new { code = "000000" });
        Assert.Equal(HttpStatusCode.Conflict, off.StatusCode);
        Assert.Equal("two_factor_required_for_position", await CodeAsync(off));
    }

    [Fact]
    public async Task Other_staff_are_not_asked_but_may_turn_it_on_and_off()
    {
        var ceo = await CeoAsync();
        var (staff, email) = await NewAccountAsync(ceo, "SalesConsultant");
        Assert.Equal(HttpStatusCode.OK, (await staff.GetAsync("/api/students")).StatusCode);

        var (key, _) = await EnableAsync(staff);
        var again = await SignInWithCodeAsync(email, TestClients.UserPassword, key);
        var off = await again.PostAsJsonAsync("/api/auth/two-factor/disable", new { code = Totp.Code(key) });
        Assert.Equal(HttpStatusCode.NoContent, off.StatusCode);

        // Password alone is enough again.
        var plain = NewClient();
        var login = await plain.PostAsJsonAsync("/api/auth/login", new { email, password = TestClients.UserPassword });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
    }

    [Fact]
    public async Task Second_step_checks_the_code_and_a_recovery_code_works_once()
    {
        var ceo = await CeoAsync();
        var (staff, email) = await NewAccountAsync(ceo, "Marketing");
        var (_, codes) = await EnableAsync(staff);

        var client = NewClient();
        await client.PostAsJsonAsync("/api/auth/login", new { email, password = TestClients.UserPassword });
        // Not signed in between the two steps.
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/me")).StatusCode);

        var wrong = await client.PostAsJsonAsync("/api/auth/login/two-factor", new { code = "123456" });
        Assert.Equal("invalid_code", await CodeAsync(wrong));

        var recovery = codes.Codes[0];
        var ok = await client.PostAsJsonAsync("/api/auth/login/two-factor", new { code = recovery, isRecoveryCode = true });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/students")).StatusCode);

        var other = NewClient();
        await other.PostAsJsonAsync("/api/auth/login", new { email, password = TestClients.UserPassword });
        var reused = await other.PostAsJsonAsync("/api/auth/login/two-factor", new { code = recovery, isRecoveryCode = true });
        Assert.Equal("invalid_code", await CodeAsync(reused));
    }

    [Fact]
    public async Task Second_step_without_the_first_is_refused()
    {
        var response = await NewClient().PostAsJsonAsync("/api/auth/login/two-factor", new { code = "123456" });
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("two_factor_expired", await CodeAsync(response));
    }

    [Fact]
    public async Task Ceo_can_reset_a_lost_authenticator()
    {
        var ceo = await CeoAsync();
        var (staff, email) = await NewAccountAsync(ceo, "FinanceOfficer");
        await EnableAsync(staff);
        var id = (await staff.GetFromJsonAsync<CurrentUser>("/api/auth/me"))!.Id;

        var reset = await ceo.PostAsync($"/api/users/{id}/reset-two-factor", null);
        Assert.Equal(HttpStatusCode.NoContent, reset.StatusCode);

        // Their sessions ended; at the next sign-in the password is enough, and accounting must set it up again.
        Assert.Equal(HttpStatusCode.Unauthorized, (await staff.GetAsync("/api/auth/me")).StatusCode);
        var client = await factory.SignInAsync(email, TestClients.UserPassword);
        Assert.True((await client.GetFromJsonAsync<CurrentUser>("/api/auth/me"))!.MustSetUpTwoFactor);
    }
}
