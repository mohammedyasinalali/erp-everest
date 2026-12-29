using System.Net;
using System.Net.Http.Json;
using Everest.Api.Agents;
using Everest.Api.Applications;
using Everest.Api.Auth;
using Everest.Api.Disputes;
using Everest.Api.Students;
using Everest.Domain.Applications;
using Everest.Domain.Students;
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
