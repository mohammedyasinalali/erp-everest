using System.Net;
using System.Net.Http.Json;
using Everest.Api.Auth;
using Everest.Api.Delegations;
using Everest.Domain.Access;
using Everest.Domain.Treasury;
using Everest.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Everest.Api.Tests.PartnersTests;

namespace Everest.Api.Tests;

/// <summary>A manager's delegation to an employee, approved by the deputy, with a scope and an end (owner spec R11-03).</summary>
[Collection(ApiCollection.Name)]
public class DelegationsTests(ApiFactory factory)
{
    private static readonly DateTimeOffset Now = FixedTimeProvider.Now;

    private static async Task<CurrentUser> MeAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<CurrentUser>("/api/auth/me", Json))!;

    private static async Task<string?> CodeAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        return body.TryGetProperty("code", out var code) ? code.GetString() : null;
    }

    private static object Body(Guid delegateId, string[] permissions, int days = 7, string? reason = "إجازة أسبوع") =>
        new { delegateId, permissions, reason, endsAt = Now.AddDays(days) };

    [Fact]
    public async Task A_manager_lends_a_scope_the_deputy_approves_and_it_stops_at_its_end()
    {
        var ceo = await factory.AdminAsync();
        var deputy = await factory.NewUserAsync("Admin", position: "Deputy");
        var manager = await factory.NewUserAsync("Staff", position: "SalesManager");
        var consultant = await factory.NewUserAsync("Staff", position: "SalesConsultant");
        var other = await factory.NewUserAsync("Staff", position: "SalesConsultant");
        var consultantId = (await MeAsync(consultant)).Id;

        // Only a manager delegates, only what their own position holds, never what stays with the CEO, never for too long.
        Assert.Equal("managers_only", await CodeAsync(await consultant.PostAsJsonAsync("/api/delegations", Body(consultantId, ["leads.manage"]))));
        Assert.Equal(HttpStatusCode.BadRequest, (await manager.PostAsJsonAsync("/api/delegations", Body(consultantId, ["treasury.view"]))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ceo.PostAsJsonAsync("/api/delegations", Body(consultantId, ["payouts.approve"]))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await manager.PostAsJsonAsync("/api/delegations", Body(consultantId, ["grants.view"], days: 91))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await manager.PostAsJsonAsync("/api/delegations", Body(consultantId, ["grants.view"], reason: " "))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await manager.PostAsJsonAsync("/api/delegations", Body(consultantId, []))).StatusCode);
        var options = (await manager.GetFromJsonAsync<DelegationOptions>("/api/delegations/options", Json))!;
        Assert.True(options.CanRequest && !options.CanApprove);
        Assert.Contains("grants.view", options.Delegable);

        var asked = await ReadAsync<DelegationRow>(
            await manager.PostAsJsonAsync("/api/delegations", Body(consultantId, ["grants.view", "leads.all"])), HttpStatusCode.Created);
        Assert.Equal(DelegationStatus.Pending, asked.Status);
        Assert.StartsWith("DLG-", asked.Code);
        Assert.False(asked.CanDecide);

        // Nothing works before the decision, and the manager doesn't decide their own request.
        Assert.Equal(HttpStatusCode.Forbidden, (await consultant.GetAsync("/api/grants")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.PostAsJsonAsync($"/api/delegations/{asked.Id}/approve", new { })).StatusCode);
        Assert.Contains((await deputy.GetFromJsonAsync<List<DelegationRow>>("/api/delegations", Json))!, d => d.Id == asked.Id && d.CanDecide);
        Assert.DoesNotContain((await other.GetFromJsonAsync<List<DelegationRow>>("/api/delegations", Json))!, d => d.Id == asked.Id);

        var approved = await ReadAsync<DelegationRow>(await deputy.PostAsJsonAsync($"/api/delegations/{asked.Id}/approve", new { note = "موافق" }));
        Assert.True(approved.InForce);
        Assert.Equal("موافق", approved.DecisionNote);
        Assert.NotNull(approved.DecidedBy);
        Assert.Equal("already_decided", await CodeAsync(await ceo.PostAsJsonAsync($"/api/delegations/{asked.Id}/reject", new { note = "x" })));

        // In force: exactly the named scope, on the very next request.
        Assert.Equal(HttpStatusCode.OK, (await consultant.GetAsync("/api/grants")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await consultant.GetAsync("/api/grants/receipts")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await other.GetAsync("/api/grants")).StatusCode);
        var me = await MeAsync(consultant);
        Assert.Contains("grants.view", me.Permissions!);
        Assert.Equal(["grants.view", "leads.all"], me.DelegatedPermissions!.Order());
        // What was lent can't be lent on.
        Assert.Equal("managers_only", await CodeAsync(await consultant.PostAsJsonAsync("/api/delegations", Body(consultantId, ["grants.view"]))));

        // R11-03 acceptance: it ends at its time.
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<EverestDbContext>();
            await db.Database.ExecuteSqlAsync(
                $"UPDATE delegations SET starts_at = {Now.AddDays(-3)}, ends_at = {Now.AddSeconds(-1)} WHERE id = {asked.Id}");
        }

        Assert.Equal(HttpStatusCode.Forbidden, (await consultant.GetAsync("/api/grants")).StatusCode);
        Assert.Empty((await MeAsync(consultant)).DelegatedPermissions!);
        var expired = (await manager.GetFromJsonAsync<List<DelegationRow>>("/api/delegations", Json))!.Single(d => d.Id == asked.Id);
        Assert.True(expired.Expired && !expired.InForce);
    }

    [Fact]
    public async Task A_refusal_keeps_its_reason_and_a_delegation_can_be_ended_early()
    {
        var ceo = await factory.AdminAsync();
        var manager = await factory.NewUserAsync("Staff", position: "SalesManager");
        var consultant = await factory.NewUserAsync("Staff", position: "SalesConsultant");
        var consultantId = (await MeAsync(consultant)).Id;

        var first = await ReadAsync<DelegationRow>(
            await manager.PostAsJsonAsync("/api/delegations", Body(consultantId, ["grants.view"])), HttpStatusCode.Created);
        Assert.Equal(HttpStatusCode.BadRequest, (await ceo.PostAsJsonAsync($"/api/delegations/{first.Id}/reject", new { })).StatusCode);
        var refused = await ReadAsync<DelegationRow>(await ceo.PostAsJsonAsync($"/api/delegations/{first.Id}/reject", new { note = "مو ضروري" }));
        Assert.Equal((DelegationStatus.Rejected, "مو ضروري"), (refused.Status, refused.DecisionNote));
        Assert.Equal(HttpStatusCode.Forbidden, (await consultant.GetAsync("/api/grants")).StatusCode);

        var second = await ReadAsync<DelegationRow>(
            await manager.PostAsJsonAsync("/api/delegations", Body(consultantId, ["grants.view"])), HttpStatusCode.Created);
        Assert.True(int.Parse(second.Code[4..]) > int.Parse(first.Code[4..]));
        await ReadAsync<DelegationRow>(await ceo.PostAsJsonAsync($"/api/delegations/{second.Id}/approve", new { }));
        Assert.Equal(HttpStatusCode.OK, (await consultant.GetAsync("/api/grants")).StatusCode);

        // The employee can't end it for the manager; the manager can, and it stops at once.
        Assert.Equal(HttpStatusCode.Forbidden, (await consultant.PostAsync($"/api/delegations/{second.Id}/revoke", null)).StatusCode);
        var revoked = await ReadAsync<DelegationRow>(await manager.PostAsync($"/api/delegations/{second.Id}/revoke", null));
        Assert.Equal(DelegationStatus.Revoked, revoked.Status);
        Assert.NotNull(revoked.RevokedBy);
        Assert.Equal(HttpStatusCode.Forbidden, (await consultant.GetAsync("/api/grants")).StatusCode);
        Assert.Equal("already_closed", await CodeAsync(await manager.PostAsync($"/api/delegations/{second.Id}/revoke", null)));
    }

    [Fact]
    public async Task Nobody_approves_their_own_money_through_a_delegation()
    {
        var ceo = await factory.AdminAsync();
        var deputy = await factory.NewUserAsync("Admin", position: "Deputy");
        var custodian = await factory.NewUserAsync("Staff", position: "SalesConsultant");
        var custodianId = (await MeAsync(custodian)).Id;
        var custody = await TreasuryTests.LocationAsync(ceo, custodianId, 100, "Custody");

        // The deputy lends treasury supervision; the CEO approves it (the deputy is part of it).
        var asked = await ReadAsync<DelegationRow>(
            await deputy.PostAsJsonAsync("/api/delegations", Body(custodianId, ["treasury.view", "treasury.supervise"])), HttpStatusCode.Created);
        Assert.Equal("own_delegation", await CodeAsync(await deputy.PostAsJsonAsync($"/api/delegations/{asked.Id}/approve", new { })));
        await ReadAsync<DelegationRow>(await ceo.PostAsJsonAsync($"/api/delegations/{asked.Id}/approve", new { }));

        // R11-03 acceptance: with the delegation in force they still can't approve their own request.
        var funding = await TreasuryTests.MoveAsync(custodian, TreasuryTests.Form("PersonalFunding", to: custody.Id, amount: 50));
        Assert.Equal(CashMovementStatus.AwaitingApproval, funding.Status);
        var own = await custodian.PostAsync($"/api/treasury/movements/{funding.Id}/approve", null);
        Assert.Equal(HttpStatusCode.Forbidden, own.StatusCode);
        Assert.Equal("own_funding", await CodeAsync(own));
    }
}
