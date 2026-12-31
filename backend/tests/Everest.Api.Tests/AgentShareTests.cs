using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Everest.Api.Agents;
using Everest.Api.Applications;
using Everest.Api.Commissions;
using Everest.Api.Notifications;
using Everest.Api.Sales;
using Everest.Api.Students;
using Everest.Api.Treasury;
using Everest.Domain.Notifications;
using Everest.Domain.Sales;
using Everest.Domain.Students;
using static Everest.Api.Tests.PartnersTests;

namespace Everest.Api.Tests;

/// <summary>The agent's share and its approval chain, capped by Everest's own commission (owner spec R05-01, R05-02).</summary>
[Collection(ApiCollection.Name)]
public class AgentShareTests(ApiFactory factory)
{
    private static MultipartFormDataContent Letter(string stage)
    {
        var file = new ByteArrayContent("%PDF-1.4 letter"u8.ToArray());
        file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        return new MultipartFormDataContent { { new StringContent(stage), "stage" }, { file, "file", "letter.pdf" } };
    }

    internal static object Share(decimal amount, string currency = "USD") => new { amount = new { amount, currency } };

    /// <summary>An agent of the Arab market whose account <paramref name="owner"/> looks after.</summary>
    internal static async Task<AgentProfile> AgentAsync(HttpClient owner) =>
        await ReadAsync<AgentProfile>(await owner.PostAsJsonAsync("/api/agents", new
        {
            marketId = Everest.Domain.Agents.Market.ArabId,
            fullName = $"وكيل {Guid.NewGuid():N}"[..12],
            country = "Turkey",
            city = "Istanbul",
            phone = "+90 500 000 00 00",
        }), HttpStatusCode.Created);

    /// <summary>A registration made through an application, with where Everest's commission on it and the agent's share are changed.</summary>
    internal sealed record Registered(
        Guid ApplicationId, string Code, Guid StudentId, Guid UniversityId, Guid EnrollmentId, string Everest, string Share);

    /// <summary>
    /// A student of the agent registered through an application whose route is chosen: Everest gets 1500 by the agreement
    /// (15% of the 10000 fee), or what the CEO confirmed. <paramref name="completed"/>: the student certificate is in, so
    /// an approved share is owed at once.
    /// </summary>
    internal static async Task<Registered> RegisteredAsync(ApiFactory factory, Guid agentId, decimal? confirm = null, bool completed = false)
    {
        var ceo = await factory.AdminAsync();
        var finance = await factory.NewUserAsync("Staff", position: "FinanceOfficer");
        var admissions = await factory.NewUserAsync("Staff", position: "AdmissionsOfficer");
        var universityId = await ProgramsTests.UniversityAsync(ceo);
        var partner = await InForceAsync(ceo, new { kind = "University", universityId }, Terms(15));
        var application = await ApplicationAsync(ceo, universityId, agentId: agentId);
        var appId = application.Application.Id;
        await ReadAsync<ApplicationDetail>(await ceo.PutAsJsonAsync($"/api/applications/{appId}/route", new { agreementId = partner.Versions[0].Id }));
        await ReadAsync<ApplicationDetail>(await admissions.PostAsync($"/api/applications/{appId}/stage", Letter("PreliminaryAcceptance")));
        var registered = await ReadAsync<ApplicationDetail>(await admissions.PostAsync($"/api/applications/{appId}/stage", Letter("FinalAcceptance")));
        if (completed)
        {
            await ReadAsync<ApplicationDetail>(await admissions.PostAsync($"/api/applications/{appId}/stage", Letter("Completed")));
        }

        var everest = (await finance.GetFromJsonAsync<CommissionsPage>($"/api/commissions?all=true&search={application.Application.Code}", Json))!.Items.Single();
        var everestUrl = $"/api/commissions/{everest.Id}";
        if (confirm is { } amount)
        {
            await TestMoney.ProveAsync(finance, everestUrl, "PaymentProof", "EnrollmentConfirmed");
            await ReadAsync<CommissionDetail>(await ceo.PostAsJsonAsync($"{everestUrl}/confirm", new { amount, note = "الجامعة أكدت المبلغ" }));
        }

        return new Registered(appId, application.Application.Code, application.Application.Student.Id, universityId,
            registered.EnrollmentId!.Value, everestUrl, $"/api/enrollments/{registered.EnrollmentId}/commission");
    }

    /// <summary>The owner enters the share and accounting approves it.</summary>
    internal static async Task<EnrollmentView> ApprovedShareAsync(HttpClient owner, HttpClient finance, string share, decimal amount)
    {
        await ReadAsync<EnrollmentView>(await owner.PutAsJsonAsync(share, Share(amount)));
        return await ReadAsync<EnrollmentView>(await finance.PostAsync($"{share}/approve", null));
    }

    [Fact]
    public async Task The_owner_enters_accounting_approves_and_the_share_never_goes_above_everest()
    {
        var ceo = await factory.AdminAsync();
        var finance = await factory.NewUserAsync("Staff", position: "FinanceOfficer");
        var admissions = await factory.NewUserAsync("Staff", position: "AdmissionsOfficer");
        var owner = await factory.NewUserAsync("Staff", position: "MarketManager");
        var agent = await ReadAsync<AgentProfile>(await owner.PostAsJsonAsync("/api/agents", new
        {
            marketId = Everest.Domain.Agents.Market.ArabId,
            fullName = $"وكيل {Guid.NewGuid():N}"[..12],
            country = "Turkey",
            city = "Istanbul",
            phone = "+90 500 000 00 00",
        }), HttpStatusCode.Created);

        var universityId = await ProgramsTests.UniversityAsync(ceo);
        var partner = await InForceAsync(ceo, new { kind = "University", universityId }, Terms(15));
        var application = await ApplicationAsync(ceo, universityId, agentId: agent.Id);
        var appId = application.Application.Id;
        await ReadAsync<ApplicationDetail>(await ceo.PutAsJsonAsync($"/api/applications/{appId}/route", new { agreementId = partner.Versions[0].Id }));
        await ReadAsync<ApplicationDetail>(await admissions.PostAsync($"/api/applications/{appId}/stage", Letter("PreliminaryAcceptance")));
        var registered = await ReadAsync<ApplicationDetail>(await admissions.PostAsync($"/api/applications/{appId}/stage", Letter("FinalAcceptance")));
        var share = $"/api/enrollments/{registered.EnrollmentId}/commission";

        // Everest's commission: 1500 by the agreement, confirmed at 1200.
        var everest = (await finance.GetFromJsonAsync<CommissionsPage>($"/api/commissions?all=true&search={application.Application.Code}", Json))!.Items.Single();
        var everestUrl = $"/api/commissions/{everest.Id}";
        await TestMoney.ProveAsync(finance, $"{everestUrl}", "PaymentProof", "EnrollmentConfirmed");
        await ReadAsync<CommissionDetail>(await ceo.PostAsJsonAsync($"{everestUrl}/confirm", new { amount = 1200, note = "الجامعة أكدت 1200" }));

        // Only the agent's account owner (or the deputy and the CEO) enters the share, and only they are offered it.
        Assert.Equal(HttpStatusCode.Forbidden, (await finance.PutAsJsonAsync(share, Share(500))).StatusCode);
        var studentUrl = $"/api/students/{application.Application.Student.Id}";
        foreach (var (user, may) in new[] { (finance, false), (admissions, false), (owner, true), (ceo, true) })
        {
            var profile = (await user.GetFromJsonAsync<StudentProfile>(studentUrl, Json))!;
            Assert.Equal(may, profile.CanSetCommission);
            Assert.Equal(may, profile.Enrollments.Single().CanSetCommission);
        }

        // R05-02: never above Everest's commission, and in its currency.
        var over = await owner.PutAsJsonAsync(share, Share(1300));
        Assert.Equal(HttpStatusCode.BadRequest, over.StatusCode);
        var overBody = await over.Content.ReadAsStringAsync();
        Assert.Contains("1200", overBody);
        Assert.Contains("\"cap\"", overBody);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PutAsJsonAsync(share, Share(1000, "EUR"))).StatusCode);

        var entered = await ReadAsync<EnrollmentView>(await owner.PutAsJsonAsync(share, Share(1000)));
        Assert.Equal(CommissionStatus.Entered, entered.Commission!.Status);

        // The owner can't approve; accounting can. Nobody approves what they entered themselves.
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.PostAsync($"{share}/approve", null)).StatusCode);
        await ReadAsync<EnrollmentView>(await ceo.PutAsJsonAsync(share, Share(1000)));
        Assert.Equal(HttpStatusCode.BadRequest, (await ceo.PostAsync($"{share}/approve", null)).StatusCode);
        var tab = await ReadAsync<StaffCommissions>(await finance.GetAsync($"/api/agents/{agent.Id}/commissions"));
        Assert.True(Assert.Single(tab.Rows).CanApprove);
        var approved = await ReadAsync<EnrollmentView>(await finance.PostAsync($"{share}/approve", null));
        Assert.Equal(CommissionStatus.AwaitingCertificate, approved.Commission!.Status);

        // An entered share isn't the agent's yet: the portal shows it only once approved.
        await ReadAsync<ApplicationDetail>(await admissions.PostAsync($"/api/applications/{appId}/stage", Letter("Completed")));

        // A review claim on Everest's commission holds the payout.
        var claimed = await TestMoney.ClaimAsync(finance, $"{everestUrl}", "PartnerDisputed", "الجامعة بتعترض على جزء");
        var held = await ReadAsync<PayoutResult>(await finance.PostAsJsonAsync($"/api/agents/{agent.Id}/commissions/request-payout", new { }));
        Assert.Equal((0, 1), (held.Count, held.Held));

        // Everest loses 400: the share (1000) is now 200 above it. A difference to review, never a debt.
        await ReadAsync<CommissionDetail>(await ceo.PostAsJsonAsync($"/api/commissions/claims/{claimed.Claims[0].Id}/decide",
            new { decision = "LossApproved", approvedLoss = 400, note = "خسارة معتمدة" }));
        var row = Assert.Single((await ReadAsync<StaffCommissions>(await ceo.GetAsync($"/api/agents/{agent.Id}/commissions"))).Rows);
        Assert.Equal((CommissionStatus.Due, 1000m, 200m, 800m), (row.Status, row.Amount.Amount, row.Difference!.Amount, row.EverestCommission!.Amount));
        Assert.NotNull(row.EverestReducedOn);
        held = await ReadAsync<PayoutResult>(await finance.PostAsJsonAsync($"/api/agents/{agent.Id}/commissions/request-payout", new { }));
        Assert.Equal((0, 1), (held.Count, held.Held));

        // The owner corrects it, accounting approves again, and the payout goes up to the CEO.
        await ReadAsync<EnrollmentView>(await owner.PutAsJsonAsync(share, Share(800)));
        Assert.Equal(CommissionStatus.Due, (await ReadAsync<EnrollmentView>(await finance.PostAsync($"{share}/approve", null))).Commission!.Status);
        var asked = await ReadAsync<PayoutResult>(await finance.PostAsJsonAsync($"/api/agents/{agent.Id}/commissions/request-payout", new { }));
        Assert.Equal((1, 0), (asked.Count, asked.Held));
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PutAsJsonAsync(share, Share(700))).StatusCode);
        var paid = await ReadAsync<PayoutResult>(await ceo.PostAsJsonAsync($"/api/agents/{agent.Id}/commissions/approve-payout", await TestMoney.PayoutAsync(factory)));
        Assert.Equal(800m, Assert.Single(paid.Total).Amount);
    }

    [Fact]
    public async Task The_agent_sees_a_share_only_once_accounting_approved_it()
    {
        var scenario = await AgentScenario.CreateAsync(factory);
        var admin = await factory.AdminAsync();
        var agent = await factory.NewUserAsync("Agent", scenario.AgentId);
        var before = (await agent.GetFromJsonAsync<Everest.Api.Portal.PortalCommissions>("/api/portal/commissions", Json))!;

        var student = await ReadAsync<StudentProfile>(await admin.PostAsJsonAsync("/api/students",
            new { firstName = "طالب", lastName = "الحصة", agentId = scenario.AgentId }), HttpStatusCode.Created);
        var universityId = await ProgramsTests.UniversityAsync(admin);
        var enrollment = await ReadAsync<EnrollmentView>(await admin.PostAsJsonAsync($"/api/students/{student.Id}/enrollments",
            new { universityId, enrolledOn = "2026-10-01", program = "Medicine", installments = Array.Empty<object>() }), HttpStatusCode.Created);
        await ReadAsync<EnrollmentView>(await admin.PutAsJsonAsync($"/api/enrollments/{enrollment.Id}/commission", Share(250)));

        var portal = (await agent.GetFromJsonAsync<Everest.Api.Portal.PortalCommissions>("/api/portal/commissions", Json))!;
        Assert.Equal(before.Rows.Count, portal.Rows.Count);

        // Registered directly, with no commission of Everest's to cap it: the deputy approves.
        var deputy = await factory.NewUserAsync("Admin", position: "Deputy");
        (await deputy.PostAsync($"/api/enrollments/{enrollment.Id}/commission/approve", null)).EnsureSuccessStatusCode();
        portal = (await agent.GetFromJsonAsync<Everest.Api.Portal.PortalCommissions>("/api/portal/commissions", Json))!;
        Assert.Equal(before.Rows.Count + 1, portal.Rows.Count);
    }

    [Fact]
    public async Task Accounting_takes_a_payout_request_back_so_the_share_can_be_corrected()
    {
        var ceo = await factory.AdminAsync();
        var finance = await factory.NewUserAsync("Staff", position: "FinanceOfficer");
        var owner = await factory.NewUserAsync("Staff", position: "MarketManager");
        var agent = await AgentAsync(owner);
        var registered = await RegisteredAsync(factory, agent.Id, completed: true);
        await ApprovedShareAsync(owner, finance, registered.Share, 500);
        var commissions = $"/api/agents/{agent.Id}/commissions";
        var asked = await ReadAsync<PayoutResult>(await finance.PostAsJsonAsync($"{commissions}/request-payout", new { }));
        Assert.Equal((1, 0), (asked.Count, asked.Held));

        // Asked for: the share is locked. The agent's owner doesn't ask for payouts, so doesn't take one back either.
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PutAsJsonAsync(registered.Share, Share(450))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.PostAsJsonAsync($"{commissions}/withdraw-payout", new { })).StatusCode);
        Assert.False((await ReadAsync<StaffCommissions>(await owner.GetAsync(commissions))).CanWithdrawPayout);
        Assert.True((await ReadAsync<StaffCommissions>(await finance.GetAsync(commissions))).CanWithdrawPayout);

        var back = await ReadAsync<PayoutResult>(await finance.PostAsJsonAsync($"{commissions}/withdraw-payout", new { }));
        Assert.Equal((1, 500m), (back.Count, Assert.Single(back.Total).Amount));
        var tab = await ReadAsync<StaffCommissions>(await finance.GetAsync(commissions));
        Assert.Equal(CommissionStatus.Due, Assert.Single(tab.Rows).Status);
        Assert.False(tab.CanWithdrawPayout);
        // Nothing is left for the CEO to approve, and nothing went out.
        var nothing = await ReadAsync<PayoutResult>(await ceo.PostAsJsonAsync($"{commissions}/approve-payout", await TestMoney.PayoutAsync(factory)));
        Assert.Equal(0, nothing.Count);

        // Corrected, approved again and asked for again.
        await ApprovedShareAsync(owner, finance, registered.Share, 450);
        asked = await ReadAsync<PayoutResult>(await finance.PostAsJsonAsync($"{commissions}/request-payout", new { }));
        Assert.Equal(450m, Assert.Single(asked.Total).Amount);
    }

    [Fact]
    public async Task Setting_a_commission_against_an_advance_paid_to_the_agent_is_the_ceos_to_do()
    {
        var ceo = await factory.AdminAsync();
        var finance = await factory.NewUserAsync("Staff", position: "FinanceOfficer");
        var owner = await factory.NewUserAsync("Staff", position: "MarketManager");
        var agent = await AgentAsync(owner);
        var registered = await RegisteredAsync(factory, agent.Id, completed: true);
        await ApprovedShareAsync(owner, finance, registered.Share, 500);
        var commissions = $"/api/agents/{agent.Id}/commissions";
        var debt = Assert.Single((await ReadAsync<StaffCommissions>(await finance.GetAsync(commissions))).Rows).ObligationId!.Value;

        // Finance pays the agent 500 ahead: an advance out of the safe, which nobody approves.
        var safe = await ObligationTests.SafeAsync(ceo, await ObligationTests.IdOfAsync(finance), 5000);
        await ObligationTests.MoveAsync(finance, "Payment", safe.Id, 500,
            ("advanceTo", "Agent"), ("advancePartyId", agent.Id), ("advanceDueOn", "2026-12-01"));
        var advance = (await ReadAsync<ObligationsView>(await finance.GetAsync(
            $"/api/treasury/obligations?partyKind=Agent&partyId={agent.Id}&direction=OwedToUs"))).Items.Single().Id;

        // R05-01: setting the commission against it would pay it with no payout request and no CEO. Refused either way round…
        foreach (var (target, source) in new[] { (debt, advance), (advance, debt) })
        {
            var refused = await finance.PostAsync("/api/treasury/allocations", ObligationTests.Allocate(target, 500, source: source));
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
            Assert.Equal("payout_approval", await CodeAsync(refused));
        }

        // …and finance isn't offered it on either page; the CEO is.
        foreach (var (page, other) in new[] { (debt, advance), (advance, debt) })
        {
            var forFinance = await ViewAsync(finance, page);
            Assert.DoesNotContain(forFinance.Counterparts, c => c.Id == other);
            Assert.True(forFinance.CommissionsWithheld);
            var forCeo = await ViewAsync(ceo, page);
            Assert.Contains(forCeo.Counterparts, c => c.Id == other);
            Assert.False(forCeo.CommissionsWithheld);
        }

        Assert.Equal(CommissionStatus.Due, Assert.Single((await ReadAsync<StaffCommissions>(await finance.GetAsync(commissions))).Rows).Status);

        // The CEO sets it: the advance pays the commission, and no cash goes out a second time.
        await ReadAsync<AllocationRow>(
            await ceo.PostAsync("/api/treasury/allocations", ObligationTests.Allocate(debt, 500, source: advance)), HttpStatusCode.Created);
        Assert.Equal(CommissionStatus.Paid, Assert.Single((await ReadAsync<StaffCommissions>(await finance.GetAsync(commissions))).Rows).Status);
        Assert.Equal(4500m, await TestMoney.BalanceAsync(finance, safe.Id));

        static async Task<ObligationView> ViewAsync(HttpClient client, Guid id) =>
            await ReadAsync<ObligationView>(await client.GetAsync($"/api/treasury/obligations/{id}"));
    }
}
