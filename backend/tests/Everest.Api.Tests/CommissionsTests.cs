using System.Net;
using System.Net.Http.Json;
using Everest.Api.Applications;
using Everest.Api.Commissions;
using Everest.Domain.Applications;
using Everest.Domain.Partners;
using static Everest.Api.Tests.PartnersTests;

namespace Everest.Api.Tests;

/// <summary>Everest's commission from partners: states, review, collections and claims (owner spec R05-01, R05-03, R05-04).</summary>
[Collection(ApiCollection.Name)]
public class CommissionsTests(ApiFactory factory)
{
    private static async Task<ApplicationDetail> PaidAsync(HttpClient admissions, Guid applicationId)
    {
        var form = new MultipartFormDataContent { { new StringContent("PaymentUnderReview"), "stage" } };
        var pdf = new ByteArrayContent("%PDF-1.4 receipt"u8.ToArray());
        pdf.Headers.ContentType = new("application/pdf");
        form.Add(pdf, "file", "receipt.pdf");
        return await ReadAsync<ApplicationDetail>(await admissions.PostAsync($"/api/applications/{applicationId}/stage", form));
    }

    private static async Task<CommissionRow?> FindAsync(HttpClient client, string code) =>
        (await client.GetFromJsonAsync<CommissionsPage>($"/api/commissions?all=true&search={code}", Json))!.Items.SingleOrDefault();

    [Fact]
    public async Task Finance_enters_the_deputy_confirms_and_collections_and_claims_settle_it()
    {
        var ceo = await factory.AdminAsync();
        var finance = await factory.NewUserAsync("Staff", position: "FinanceOfficer");
        var admissions = await factory.NewUserAsync("Staff", position: "AdmissionsOfficer");
        var universityId = await ProgramsTests.UniversityAsync(ceo);
        var partner = await InForceAsync(ceo, new { kind = "University", universityId }, Terms(15));
        var application = await ApplicationAsync(admissions, universityId);
        var appId = application.Application.Id;

        // Choosing the route opens the commission: 10000 × 15% = 1500, expected.
        var routed = await ReadAsync<ApplicationDetail>(await ceo.PutAsJsonAsync(
            $"/api/applications/{appId}/route", new { agreementId = partner.Versions[0].Id }));
        Assert.Equal((PartnerCommissionStatus.Expected, 1500m), (routed.Commission!.Status, routed.Commission.Entitlement.Amount));
        var row = (await FindAsync(finance, application.Application.Code))!;
        var url = $"/api/commissions/{row.Id}";

        // Admissions sees neither the list nor the commission on the application.
        Assert.Equal(HttpStatusCode.Forbidden, (await admissions.GetAsync("/api/commissions")).StatusCode);
        Assert.Null((await ReadAsync<ApplicationDetail>(await admissions.GetAsync($"/api/applications/{appId}"))).Commission);

        // R05-01: a different amount from the agreement needs a reason, and keeps it with who entered it.
        var noReason = await finance.PutAsJsonAsync(url, new { gross = 1700, tax = 0, bonus = 0 });
        Assert.Equal(HttpStatusCode.BadRequest, noReason.StatusCode);
        Assert.Contains("\"reason\"", await noReason.Content.ReadAsStringAsync());
        var entered = await ReadAsync<CommissionDetail>(await finance.PutAsJsonAsync(url,
            new { gross = 1700, tax = 0, bonus = 0, expectedOn = "2027-03-01", reason = "اتفاق خاص للطب" }));
        Assert.Equal((1500m, 1700m, "اتفاق خاص للطب"), (entered.Calculated, entered.Total, entered.ExceptionReason));
        Assert.NotNull(entered.EnteredBy);
        Assert.False(entered.CanReview);

        var met = await ReadAsync<CommissionDetail>(await finance.PutAsJsonAsync($"{url}/conditions",
            new { met = new[] { "PaymentProof", "EnrollmentConfirmed" } }));
        Assert.Equal(PartnerCommissionStatus.Met, met.Status);

        // Finance never confirms: that's the deputy's review (or the CEO's).
        Assert.Equal(HttpStatusCode.Forbidden, (await finance.PostAsJsonAsync($"{url}/confirm", new { })).StatusCode);
        var confirmed = await ReadAsync<CommissionDetail>(await ceo.PostAsJsonAsync($"{url}/confirm", new { }));
        Assert.Equal((PartnerCommissionStatus.Confirmed, 1700m), (confirmed.Status, confirmed.ConfirmedAmount));
        Assert.NotNull(confirmed.ConfirmedBy);

        await ReadAsync<CommissionDetail>(await finance.PostAsJsonAsync($"{url}/invoice", new { number = "INV-1" }));
        await ReadAsync<CommissionDetail>(await finance.PostAsJsonAsync($"{url}/collections", new { kind = "Cash", amount = 800 }));
        var collected = await ReadAsync<CommissionDetail>(await finance.PostAsJsonAsync($"{url}/collections",
            new { kind = "Scholarships", amount = 700, note = "منحة 50%" }));
        Assert.Equal((PartnerCommissionStatus.PartlyCollected, 200m), (collected.Status, collected.Outstanding));
        Assert.Equal(800m, collected.CollectedByKind.Single(k => k.Kind == CollectionType.Cash).Amount);
        var tooMuch = await finance.PostAsJsonAsync($"{url}/collections", new { kind = "Cash", amount = 300 });
        Assert.Equal(HttpStatusCode.BadRequest, tooMuch.StatusCode);

        // R05-04: the partner refuses the rest. Finance opens the claim; only the deputy or the CEO decides it.
        var claimed = await ReadAsync<CommissionDetail>(await finance.PostAsJsonAsync($"{url}/claims",
            new { reason = "PartnerRejected", details = "الجامعة رفضت الباقي" }));
        Assert.Equal(PartnerCommissionStatus.UnderReview, claimed.Status);
        var claimId = claimed.Claims[0].Id;
        Assert.Equal(HttpStatusCode.Forbidden, (await finance.PostAsJsonAsync($"/api/commissions/claims/{claimId}/decide",
            new { decision = "LossApproved", approvedLoss = 200, note = "x" })).StatusCode);
        var closed = await ReadAsync<CommissionDetail>(await ceo.PostAsJsonAsync($"/api/commissions/claims/{claimId}/decide",
            new { decision = "LossApproved", approvedLoss = 200, recoverFromAgent = true, note = "خسارة معتمدة" }));
        Assert.Equal((PartnerCommissionStatus.Closed, 200m, 0m), (closed.Status, closed.Losses, closed.Outstanding));
        Assert.True(closed.Claims[0].RecoverFromAgent);

        // A settled commission leaves the default (open) list.
        var open = (await finance.GetFromJsonAsync<CommissionsPage>($"/api/commissions?search={application.Application.Code}", Json))!;
        Assert.Empty(open.Items);
    }

    [Fact]
    public async Task A_rejection_after_payment_opens_a_claim_and_before_payment_the_forecast_goes()
    {
        var ceo = await factory.AdminAsync();
        var admissions = await factory.NewUserAsync("Staff", position: "AdmissionsOfficer");
        var universityId = await ProgramsTests.UniversityAsync(ceo);
        var partner = await InForceAsync(ceo, new { kind = "University", universityId }, Terms(15));
        var paid = await ApplicationAsync(admissions, universityId);
        var unpaid = await ApplicationAsync(admissions, universityId, program: "Medicine");
        foreach (var a in new[] { paid, unpaid })
        {
            await ReadAsync<ApplicationDetail>(await ceo.PutAsJsonAsync(
                $"/api/applications/{a.Application.Id}/route", new { agreementId = partner.Versions[0].Id }));
        }

        await PaidAsync(admissions, paid.Application.Id);
        var reject = new MultipartFormDataContent { { new StringContent("Rejected"), "stage" }, { new StringContent("الجامعة رفضت الملف"), "note" } };
        var rejected = await ReadAsync<ApplicationDetail>(await admissions.PostAsync($"/api/applications/{paid.Application.Id}/stage", reject));
        Assert.Equal(ApplicationStage.Rejected, rejected.Application.Stage);

        // R05-04: a follow-up case, never settled automatically.
        var row = (await FindAsync(ceo, paid.Application.Code))!;
        Assert.Equal(PartnerCommissionStatus.UnderReview, row.Status);
        var detail = await ReadAsync<CommissionDetail>(await ceo.GetAsync($"/api/commissions/{row.Id}"));
        var claim = Assert.Single(detail.Claims);
        Assert.Equal((ClaimReason.ApplicationClosed, null), (claim.Reason, claim.Decision));
        Assert.Contains("الجامعة رفضت الملف", claim.Details);

        // Not paid: it was only a forecast.
        await ReadAsync<ApplicationDetail>(await admissions.PostAsJsonAsync(
            $"/api/applications/{unpaid.Application.Id}/cancel", new { reason = "الطالب غيّر رأيه" }));
        Assert.Null(await FindAsync(ceo, unpaid.Application.Code));
    }

    [Fact]
    public async Task A_fee_change_reprices_it_and_a_new_route_is_refused_once_confirmed()
    {
        var ceo = await factory.AdminAsync();
        var universityId = await ProgramsTests.UniversityAsync(ceo);
        var direct = await InForceAsync(ceo, new { kind = "University", universityId }, Terms(15));
        var company = await InForceAsync(ceo, new { kind = "Company", name = $"شركة {Guid.NewGuid():N}"[..14], country = "Turkey" },
            Terms(10, universities: [universityId]));
        var application = await ApplicationAsync(ceo, universityId);
        var appId = application.Application.Id;
        await ReadAsync<ApplicationDetail>(await ceo.PutAsJsonAsync($"/api/applications/{appId}/route", new { agreementId = direct.Versions[0].Id }));

        var rerouted = await ReadAsync<ApplicationDetail>(await ceo.PutAsJsonAsync(
            $"/api/applications/{appId}/route", new { agreementId = company.Versions[0].Id }));
        Assert.Equal(1000m, rerouted.Commission!.Entitlement.Amount);

        var row = (await FindAsync(ceo, application.Application.Code))!;
        var detail = await ReadAsync<CommissionDetail>(await ceo.GetAsync($"/api/commissions/{row.Id}"));
        Assert.Equal((company.Name, 1500m), (detail.Partner, detail.ReducedFrom));

        await ReadAsync<CommissionDetail>(await ceo.PutAsJsonAsync($"/api/commissions/{row.Id}/conditions",
            new { met = new[] { "PaymentProof", "EnrollmentConfirmed" } }));
        await ReadAsync<CommissionDetail>(await ceo.PostAsJsonAsync($"/api/commissions/{row.Id}/confirm", new { }));
        var refused = await ceo.PutAsJsonAsync($"/api/applications/{appId}/route", new { agreementId = direct.Versions[0].Id });
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
    }
}
