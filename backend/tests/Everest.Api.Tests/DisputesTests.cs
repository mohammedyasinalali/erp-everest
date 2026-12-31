using System.Net;
using System.Net.Http.Json;
using Everest.Api.Agents;
using Everest.Api.Applications;
using Everest.Api.Auth;
using Everest.Api.Disputes;
using Everest.Api.Students;
using Everest.Api.Treasury;
using Everest.Domain.Applications;
using Everest.Domain.Students;
using Everest.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Everest.Api.Tests.PartnersTests;

namespace Everest.Api.Tests;

/// <summary>Two sources claiming one application (owner spec R03-03).</summary>
[Collection(ApiCollection.Name)]
public class DisputesTests(ApiFactory factory)
{
    private static async Task<Guid> MeAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<CurrentUser>("/api/auth/me"))!.Id;

    private static async Task<string?> CodeAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        return body.TryGetProperty("code", out var code) ? code.GetString() : null;
    }

    private static async Task<AgentProfile> AgentAsync(HttpClient owner) =>
        await ReadAsync<AgentProfile>(await owner.PostAsJsonAsync("/api/agents", new
        {
            marketId = Everest.Domain.Agents.Market.ArabId,
            fullName = $"وكيل {Guid.NewGuid():N}"[..12],
            country = "Turkey",
            city = "Istanbul",
            phone = "+90 500 000 00 00",
        }), HttpStatusCode.Created);

    [Fact]
    public async Task Two_agents_on_one_registration_stop_the_commission_until_management_picks_one()
    {
        var ceo = await factory.AdminAsync();
        var finance = await factory.NewUserAsync("Staff", position: "FinanceOfficer");
        var admissions = await factory.NewUserAsync("Staff", position: "AdmissionsOfficer");
        var salesManager = await factory.NewUserAsync("Staff", position: "SalesManager");
        var owner = await factory.NewUserAsync("Staff", position: "MarketManager");
        var first = await AgentAsync(owner);
        var second = await AgentAsync(owner);

        var universityId = await ProgramsTests.UniversityAsync(ceo);
        var partner = await InForceAsync(ceo, new { kind = "University", universityId }, Terms(15));
        var application = await ApplicationAsync(ceo, universityId, agentId: first.Id);
        var appId = application.Application.Id;
        await ReadAsync<ApplicationDetail>(await ceo.PutAsJsonAsync($"/api/applications/{appId}/route", new { agreementId = partner.Versions[0].Id }));
        await ReadAsync<ApplicationDetail>(await admissions.PostAsync($"/api/applications/{appId}/stage", SalesTests.Letter("PreliminaryAcceptance")));
        var registered = await ReadAsync<ApplicationDetail>(await admissions.PostAsync($"/api/applications/{appId}/stage", SalesTests.Letter("FinalAcceptance")));
        var share = $"/api/enrollments/{registered.EnrollmentId}/commission";
        await ReadAsync<EnrollmentView>(await owner.PutAsJsonAsync(share, new { amount = new { amount = 500m, currency = "USD" } }));

        // Marketing can't put a dispute on record; admissions can.
        var marketing = await factory.NewUserAsync("Staff", position: "Marketing");
        var claim = new { claimantKind = "Agent", claimantId = second.Id, submittedOn = "2026-10-01", evidence = "إيميل بالجواز", incumbentSubmittedOn = "2026-10-20" };
        Assert.Equal(HttpStatusCode.Forbidden, (await marketing.PostAsJsonAsync($"/api/applications/{appId}/disputes", claim)).StatusCode);
        var future = await admissions.PostAsJsonAsync($"/api/applications/{appId}/disputes", claim with { submittedOn = "2026-12-01" });
        Assert.Equal(HttpStatusCode.BadRequest, future.StatusCode);
        var same = await admissions.PostAsJsonAsync($"/api/applications/{appId}/disputes", claim with { claimantId = first.Id });
        Assert.Equal(HttpStatusCode.BadRequest, same.StatusCode);

        var opened = await ReadAsync<DisputeView>(await admissions.PostAsJsonAsync($"/api/applications/{appId}/disputes", claim), HttpStatusCode.Created);
        Assert.Equal((DisputeStatus.Open, DisputeAuthority.Management, 2), (opened.Status, opened.Authority, opened.Claims.Count));
        var challenger = opened.Claims.Single(c => !c.IsIncumbent);
        Assert.Equal((second.Id, challenger.Id), (challenger.Claimant.Id, opened.SuggestedClaimId));
        Assert.False(opened.CanResolve);

        // R03-03 acceptance: the disputed commission is neither approved nor paid.
        var approve = await finance.PostAsync($"{share}/approve", null);
        Assert.Equal(HttpStatusCode.Conflict, approve.StatusCode);
        Assert.Equal("source_disputed", await CodeAsync(approve));

        // An agent is involved: the sales manager can't settle it; the CEO sees it in their list.
        Assert.DoesNotContain((await salesManager.GetFromJsonAsync<List<DisputeView>>("/api/disputes", Json))!, d => d.Id == opened.Id);
        var notYours = await salesManager.PostAsJsonAsync($"/api/disputes/{opened.Id}/resolve", new { winnerClaimId = challenger.Id, decision = "x" });
        Assert.Equal(HttpStatusCode.Forbidden, notYours.StatusCode);
        Assert.Contains((await ceo.GetFromJsonAsync<List<DisputeView>>("/api/disputes", Json))!, d => d.Id == opened.Id && d.CanResolve);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await ceo.PostAsJsonAsync($"/api/disputes/{opened.Id}/resolve", new { winnerClaimId = challenger.Id })).StatusCode);

        // The earlier papers win: the application moves to the second agent and the first one's share is gone.
        var resolved = await ReadAsync<DisputeView>(await ceo.PostAsJsonAsync($"/api/disputes/{opened.Id}/resolve",
            new { winnerClaimId = challenger.Id, decision = "أوراقه وصلت قبل بـ 19 يوم" }));
        Assert.Equal((DisputeStatus.Resolved, challenger.Id), (resolved.Status, resolved.WinnerClaimId));
        Assert.NotNull(resolved.ResolvedBy);
        var after = await ReadAsync<ApplicationDetail>(await ceo.GetAsync($"/api/applications/{appId}"));
        Assert.Equal(second.Id, after.Application.Agent!.Id);
        var enrollment = await ReadAsync<StudentProfile>(await ceo.GetAsync($"/api/students/{application.Application.Student.Id}"));
        Assert.Null(enrollment.Enrollments.Single().Commission);

        var again = await ceo.PostAsJsonAsync($"/api/disputes/{opened.Id}/resolve", new { winnerClaimId = challenger.Id, decision = "x" });
        Assert.Equal("dispute_settled", await CodeAsync(again));
        var history = await ReadAsync<List<DisputeView>>(await admissions.GetAsync($"/api/applications/{appId}/disputes"));
        Assert.Single(history);
    }

    /// <summary>The second agent's claim on the application, with earlier papers than the agent on it.</summary>
    private static async Task<(DisputeView Dispute, Guid ChallengerClaimId)> ClaimAsync(HttpClient admissions, Guid applicationId, Guid agentId)
    {
        var opened = await ReadAsync<DisputeView>(await admissions.PostAsJsonAsync($"/api/applications/{applicationId}/disputes", new
        {
            claimantKind = "Agent", claimantId = agentId, submittedOn = "2026-10-01", evidence = "إيميل بالجواز", incumbentSubmittedOn = "2026-10-20",
        }), HttpStatusCode.Created);
        return (opened, opened.Claims.Single(c => !c.IsIncumbent).Id);
    }

    private static Task<HttpResponseMessage> SettleAsync(HttpClient management, Guid disputeId, Guid winnerClaimId) =>
        management.PostAsJsonAsync($"/api/disputes/{disputeId}/resolve", new { winnerClaimId, decision = "أوراقه وصلت قبل بـ 19 يوم" });

    [Fact]
    public async Task The_winner_of_a_dispute_gets_the_registrations_share_and_their_owner_enters_it()
    {
        var ceo = await factory.AdminAsync();
        var admissions = await factory.NewUserAsync("Staff", position: "AdmissionsOfficer");
        var loserOwner = await factory.NewUserAsync("Staff", position: "MarketManager");
        var winnerOwner = await factory.NewUserAsync("Staff", position: "MarketManager");
        var loser = await AgentAsync(loserOwner);
        var winner = await AgentAsync(winnerOwner);
        // Each agent has their own terms (R05-01): 300 for the one on the student's file, 500 for the other.
        await ReadAsync<List<AgentRateRow>>(await loserOwner.PostAsJsonAsync($"/api/agents/{loser.Id}/rates",
            new { kind = "Fixed", value = 300, currency = "USD", startsOn = "2026-01-01" }));
        await ReadAsync<List<AgentRateRow>>(await winnerOwner.PostAsJsonAsync($"/api/agents/{winner.Id}/rates",
            new { kind = "Fixed", value = 500, currency = "USD", startsOn = "2026-01-01" }));
        var registered = await AgentShareTests.RegisteredAsync(factory, loser.Id);

        var (dispute, challenger) = await ClaimAsync(admissions, registered.ApplicationId, winner.Id);
        await ReadAsync<DisputeView>(await SettleAsync(ceo, dispute.Id, challenger));

        // The registration came through the second agent: the first one's owner no longer enters a share on it…
        var refused = await loserOwner.PutAsJsonAsync(registered.Share, AgentShareTests.Share(300));
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal("agent_owner_only", await CodeAsync(refused));
        // …and only the second one's owner is offered it, with that agent's own terms.
        var studentUrl = $"/api/students/{registered.StudentId}";
        var notOffered = (await loserOwner.GetFromJsonAsync<StudentProfile>(studentUrl, Json))!.Enrollments.Single();
        Assert.False(notOffered.CanSetCommission);
        var offered = (await winnerOwner.GetFromJsonAsync<StudentProfile>(studentUrl, Json))!.Enrollments.Single();
        Assert.True(offered.CanSetCommission);
        // The page names the agent the share is for, who is no longer the one on the student's file.
        Assert.Equal((winner.Id, winner.Id), (notOffered.ShareAgent!.Id, offered.ShareAgent!.Id));
        Assert.Equal(500m, offered.Agreed!.Amount!.Amount);

        // 500 is what the winner's table gives, so no reason is asked, and the share is theirs.
        var entered = await ReadAsync<EnrollmentView>(await winnerOwner.PutAsJsonAsync(registered.Share, AgentShareTests.Share(500)));
        Assert.Equal((winner.Id, CommissionStatus.Entered), (entered.Commission!.Agent.Id, entered.Commission.Status));
        Assert.Empty((await ReadAsync<StaffCommissions>(await ceo.GetAsync($"/api/agents/{loser.Id}/commissions"))).Rows);
        Assert.Single((await ReadAsync<StaffCommissions>(await ceo.GetAsync($"/api/agents/{winner.Id}/commissions"))).Rows);

        // The first confirmed payment counts in the book of the winner's account owner (R03-04).
        var plan = await ReadAsync<EnrollmentView>(await ceo.PostAsJsonAsync($"/api/enrollments/{registered.EnrollmentId}/installments",
            new { amount = 1500, currency = "USD", dueOn = "2026-12-01" }), HttpStatusCode.Created);
        var payment = await ceo.PostAsync($"/api/installments/{plan.Installments.Single().Id}/payment",
            TestMoney.Form(("paidOn", "2026-11-10"), ("amount", 1500), ("currency", "USD")).WithPdf("receipt.pdf"));
        Assert.Equal(HttpStatusCode.OK, payment.StatusCode);
        var credited = await factory.WithServicesAsync(async services =>
            (await services.GetRequiredService<EverestDbContext>().Enrollments.AsNoTracking().SingleAsync(e => e.Id == registered.EnrollmentId))
            .CreditedOwnerId);
        Assert.Equal(await MeAsync(winnerOwner), credited);
    }

    [Fact]
    public async Task A_dispute_after_the_payout_was_asked_for_is_settled_and_takes_the_request_back()
    {
        var ceo = await factory.AdminAsync();
        var admissions = await factory.NewUserAsync("Staff", position: "AdmissionsOfficer");
        var finance = await factory.NewUserAsync("Staff", position: "FinanceOfficer");
        var firstOwner = await factory.NewUserAsync("Staff", position: "MarketManager");
        var secondOwner = await factory.NewUserAsync("Staff", position: "MarketManager");
        var first = await AgentAsync(firstOwner);
        var second = await AgentAsync(secondOwner);
        var registered = await AgentShareTests.RegisteredAsync(factory, first.Id, completed: true);
        await AgentShareTests.ApprovedShareAsync(firstOwner, finance, registered.Share, 500);
        var commissions = $"/api/agents/{first.Id}/commissions";
        var asked = await ReadAsync<PayoutResult>(await finance.PostAsJsonAsync($"{commissions}/request-payout", new { }));
        Assert.Equal((1, 0), (asked.Count, asked.Held));

        // The second agent's claim comes in after the request: the payout waits (R03-03)…
        var (dispute, challenger) = await ClaimAsync(admissions, registered.ApplicationId, second.Id);
        var held = await ReadAsync<PayoutResult>(await ceo.PostAsJsonAsync($"{commissions}/approve-payout", await TestMoney.PayoutAsync(factory)));
        Assert.Equal((0, 1), (held.Count, held.Held));

        // …and the dispute is still settled for them: nothing was paid, so the request goes with the share.
        var resolved = await ReadAsync<DisputeView>(await SettleAsync(ceo, dispute.Id, challenger));
        Assert.Equal(DisputeStatus.Resolved, resolved.Status);
        Assert.Empty((await ReadAsync<StaffCommissions>(await ceo.GetAsync(commissions))).Rows);
        Assert.Empty((await ReadAsync<ObligationsView>(await finance.GetAsync(
            $"/api/treasury/obligations?partyKind=Agent&partyId={first.Id}&all=true"))).Items);
        var entered = await ReadAsync<EnrollmentView>(await secondOwner.PutAsJsonAsync(registered.Share, AgentShareTests.Share(400)));
        Assert.Equal(second.Id, entered.Commission!.Agent.Id);
    }

    [Fact]
    public async Task A_share_already_paid_holds_the_settlement_until_the_payment_is_reversed()
    {
        var ceo = await factory.AdminAsync();
        var admissions = await factory.NewUserAsync("Staff", position: "AdmissionsOfficer");
        var finance = await factory.NewUserAsync("Staff", position: "FinanceOfficer");
        var owner = await factory.NewUserAsync("Staff", position: "MarketManager");
        var first = await AgentAsync(owner);
        var second = await AgentAsync(owner);
        var registered = await AgentShareTests.RegisteredAsync(factory, first.Id, completed: true);
        await AgentShareTests.ApprovedShareAsync(owner, finance, registered.Share, 500);
        var commissions = $"/api/agents/{first.Id}/commissions";
        await ReadAsync<PayoutResult>(await finance.PostAsJsonAsync($"{commissions}/request-payout", new { }));
        var paid = await ReadAsync<PayoutResult>(await ceo.PostAsJsonAsync($"{commissions}/approve-payout", await TestMoney.PayoutAsync(factory)));
        Assert.Equal(1, paid.Count);

        // Money really went out: one registration can't pay two agents, so the settlement waits for it to come back.
        var (dispute, challenger) = await ClaimAsync(admissions, registered.ApplicationId, second.Id);
        var blocked = await SettleAsync(ceo, dispute.Id, challenger);
        Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);
        Assert.Equal("commission_paid", await CodeAsync(blocked));

        // The way out the refusal names: the payment is reversed in the treasury, and then it settles.
        var debt = Assert.Single((await ReadAsync<StaffCommissions>(await ceo.GetAsync(commissions))).Rows).ObligationId!.Value;
        var payment = Assert.Single((await ReadAsync<ObligationView>(await ceo.GetAsync($"/api/treasury/obligations/{debt}"))).Allocations);
        await ReadAsync<AllocationRow>(await ceo.PostAsJsonAsync($"/api/treasury/allocations/{payment.Id}/reverse", new { reason = "النزاع انحسم للوكيل الثاني" }));
        var resolved = await ReadAsync<DisputeView>(await SettleAsync(ceo, dispute.Id, challenger));
        Assert.Equal(DisputeStatus.Resolved, resolved.Status);
        Assert.Empty((await ReadAsync<StaffCommissions>(await ceo.GetAsync(commissions))).Rows);
    }

    [Fact]
    public async Task Two_consultants_go_to_the_sales_manager_and_a_direct_application_has_no_source_to_dispute()
    {
        var ceo = await factory.AdminAsync();
        var consultant = await factory.NewUserAsync("Staff", position: "SalesConsultant");
        var colleague = await factory.NewUserAsync("Staff", position: "SalesConsultant");
        var salesManager = await factory.NewUserAsync("Staff", position: "SalesManager");
        var colleagueId = await MeAsync(colleague);

        var universityId = await ProgramsTests.UniversityAsync(ceo);
        var application = await ApplicationAsync(ceo, universityId);
        var appId = application.Application.Id;
        var claim = new { claimantKind = "Consultant", claimantId = colleagueId, submittedOn = "2026-11-01" };

        // No agent and no inquiry behind the student: nothing to dispute.
        var none = await salesManager.PostAsJsonAsync($"/api/applications/{appId}/disputes", claim);
        Assert.Equal(HttpStatusCode.Conflict, none.StatusCode);
        Assert.Equal("no_source", await CodeAsync(none));

        // The consultant's converted inquiry makes them the source on record.
        var student = await ReadAsync<StudentProfile>(await ceo.GetAsync($"/api/students/{application.Application.Student.Id}"));
        var lead = await SalesTests.LeadAsync(consultant, new { fullName = student.FullName, phone = "+90 4", source = "Social" });
        await ReadAsync<Everest.Api.Sales.LeadDetail>(await consultant.PostAsJsonAsync($"/api/leads/{lead.Id}/convert",
            new { passportNumber = student.PassportNumber, passportCountry = student.PassportCountry }));

        var opened = await ReadAsync<DisputeView>(await salesManager.PostAsJsonAsync($"/api/applications/{appId}/disputes", claim), HttpStatusCode.Created);
        Assert.Equal(DisputeAuthority.SalesManager, opened.Authority);
        Assert.True(opened.CanResolve);
        var twice = await salesManager.PostAsJsonAsync($"/api/applications/{appId}/disputes", claim);
        Assert.Equal(HttpStatusCode.BadRequest, twice.StatusCode);

        var incumbent = opened.Claims.Single(c => c.IsIncumbent);
        var resolved = await ReadAsync<DisputeView>(await salesManager.PostAsJsonAsync($"/api/disputes/{opened.Id}/resolve",
            new { winnerClaimId = incumbent.Id, decision = "الاستفسار الأول له" }));
        Assert.Equal(incumbent.Id, resolved.WinnerClaimId);
        Assert.Null((await ReadAsync<ApplicationDetail>(await ceo.GetAsync($"/api/applications/{appId}"))).Application.Agent);
    }
}
