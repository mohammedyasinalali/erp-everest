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
        var application = await ApplicationAsync(admissions, universityId, catalog: ceo);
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

        var met = await TestMoney.ProveAsync(finance, $"{url}", "PaymentProof", "EnrollmentConfirmed");
        Assert.Equal(PartnerCommissionStatus.Met, met.Status);

        // Finance never confirms: that's the deputy's review (or the CEO's).
        Assert.Equal(HttpStatusCode.Forbidden, (await finance.PostAsJsonAsync($"{url}/confirm", new { })).StatusCode);
        var confirmed = await ReadAsync<CommissionDetail>(await ceo.PostAsJsonAsync($"{url}/confirm", new { }));
        Assert.Equal((PartnerCommissionStatus.Confirmed, 1700m), (confirmed.Status, confirmed.ConfirmedAmount));
        Assert.NotNull(confirmed.ConfirmedBy);

        await ReadAsync<CommissionDetail>(await finance.PostAsJsonAsync($"{url}/invoice", new { number = "INV-1" }));
        var safe = await TestMoney.SafeAsync(factory, 0);
        await ReadAsync<CommissionDetail>(await TestMoney.CollectAsync(finance, url, "Cash", 800, safe));
        var collected = await ReadAsync<CommissionDetail>(await TestMoney.CollectAsync(finance, url, "Scholarships", 700, note: "منحة 50%"));
        Assert.Equal((PartnerCommissionStatus.PartlyCollected, 200m), (collected.Status, collected.Outstanding));
        Assert.Equal(800m, collected.CollectedByKind.Single(k => k.Kind == CollectionType.Cash).Amount);
        var tooMuch = await TestMoney.CollectAsync(finance, url, "Cash", 300, safe);
        Assert.Equal(HttpStatusCode.BadRequest, tooMuch.StatusCode);

        // R05-04: the partner refuses the rest. Finance opens the claim; only the deputy or the CEO decides it.
        var claimed = await TestMoney.ClaimAsync(finance, $"{url}", "PartnerRejected", "الجامعة رفضت الباقي");
        Assert.Equal(PartnerCommissionStatus.UnderReview, claimed.Status);
        var claimId = claimed.Claims[0].Id;
        Assert.Equal(HttpStatusCode.Forbidden, (await finance.PostAsJsonAsync($"/api/commissions/claims/{claimId}/decide",
            new { decision = "LossApproved", approvedLoss = 200, note = "x" })).StatusCode);
        var closed = await ReadAsync<CommissionDetail>(await ceo.PostAsJsonAsync($"/api/commissions/claims/{claimId}/decide",
            new { decision = "LossApproved", approvedLoss = 200, note = "خسارة معتمدة" }));
        Assert.Equal((PartnerCommissionStatus.Closed, 200m, 0m), (closed.Status, closed.Losses, closed.Outstanding));
        Assert.Null(closed.Claims[0].Recovery);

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
        var paid = await ApplicationAsync(admissions, universityId, catalog: ceo);
        var unpaid = await ApplicationAsync(admissions, universityId, program: "Medicine", catalog: ceo);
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
            $"/api/applications/{unpaid.Application.Id}/cancel", new { reason = "الطالب غيّر رأيه", notes = "اتصال مع الطالب" }));
        Assert.Null(await FindAsync(ceo, unpaid.Application.Code));
    }

    [Fact]
    public async Task A_commission_already_collected_still_gets_its_claim_when_the_application_closes()
    {
        var ceo = await factory.AdminAsync();
        var deputy = await factory.NewUserAsync("Admin", position: "Deputy");
        var finance = await factory.NewUserAsync("Staff", position: "FinanceOfficer");
        var admissions = await factory.NewUserAsync("Staff", position: "AdmissionsOfficer");
        var universityId = await ProgramsTests.UniversityAsync(ceo);
        var partner = await InForceAsync(ceo, new { kind = "University", universityId }, Terms(15));
        var application = await ApplicationAsync(admissions, universityId, catalog: ceo);
        var appId = application.Application.Id;
        await ReadAsync<ApplicationDetail>(await ceo.PutAsJsonAsync($"/api/applications/{appId}/route", new { agreementId = partner.Versions[0].Id }));
        await PaidAsync(admissions, appId);
        var url = $"/api/commissions/{(await FindAsync(finance, application.Application.Code))!.Id}";
        await TestMoney.ProveAsync(finance, url, "PaymentProof", "EnrollmentConfirmed");
        await ReadAsync<CommissionDetail>(await ceo.PostAsJsonAsync($"{url}/confirm", new { }));
        var safe = await TestMoney.SafeAsync(factory, 0);
        var collected = await ReadAsync<CommissionDetail>(await TestMoney.CollectAsync(finance, url, "Cash", 1500, safe));
        Assert.Equal(PartnerCommissionStatus.Collected, collected.Status);

        // R05-04: the partner can come back on a commission it already paid. Finance opens the claim by hand…
        var byHand = await TestMoney.ClaimAsync(finance, url, "PartnerDisputed", "الجامعة بتطالب بالمبلغ");
        Assert.Equal(PartnerCommissionStatus.UnderReview, byHand.Status);
        var restored = await ReadAsync<CommissionDetail>(await ceo.PostAsJsonAsync(
            $"/api/commissions/claims/{byHand.Claims[0].Id}/decide", new { decision = "Restored", note = "الجامعة تراجعت" }));
        Assert.Equal(PartnerCommissionStatus.Collected, restored.Status);

        // …and the university refusing the student after payment opens one by itself, and the deputy hears of it.
        var reject = new MultipartFormDataContent { { new StringContent("Rejected"), "stage" }, { new StringContent("الجامعة رفضت الطالب"), "note" } };
        await ReadAsync<ApplicationDetail>(await admissions.PostAsync($"/api/applications/{appId}/stage", reject));
        var open = await ReadAsync<CommissionDetail>(await ceo.GetAsync(url));
        Assert.Equal(PartnerCommissionStatus.UnderReview, open.Status);
        var claim = Assert.Single(open.Claims, c => c.Decision is null);
        Assert.Equal(ClaimReason.ApplicationClosed, claim.Reason);
        var bell = (await deputy.GetFromJsonAsync<Everest.Api.Notifications.NotificationsResponse>("/api/notifications", Json))!.Items;
        Assert.Contains(bell, n => n.Type == Everest.Domain.Notifications.NotificationType.CommissionClaimOpened
            && n.Data["code"] == application.Application.Code && n.Data["claimReason"] == "ApplicationClosed");

        // Nothing is settled by itself. While Everest still holds all of it there is no loss to write off…
        var decide = $"/api/commissions/claims/{claim.Id}/decide";
        var early = await ceo.PostAsJsonAsync(decide, new { decision = "LossApproved", approvedLoss = 1500, note = "خسارة معتمدة" });
        Assert.Equal(HttpStatusCode.BadRequest, early.StatusCode);
        // …what the partner takes back leaves through the treasury first, and then the loss is approved.
        var receipt = (await ReadAsync<Everest.Api.Treasury.LocationView>(await finance.GetAsync($"/api/treasury/locations/{safe}"))).Movements.Single();
        await ReadAsync<Everest.Api.Treasury.MovementRow>(await deputy.PostAsJsonAsync(
            $"/api/treasury/movements/{receipt.Id}/reverse", new { reason = "الجامعة استردت العمولة" }));
        var closed = await ReadAsync<CommissionDetail>(await ceo.PostAsJsonAsync(
            decide, new { decision = "LossApproved", approvedLoss = 1500, note = "خسارة معتمدة" }));
        Assert.Equal((PartnerCommissionStatus.Closed, 1500m, 0m), (closed.Status, closed.Losses, closed.Outstanding));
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

        await TestMoney.ProveAsync(ceo, $"/api/commissions/{row.Id}", "PaymentProof", "EnrollmentConfirmed");
        await ReadAsync<CommissionDetail>(await ceo.PostAsJsonAsync($"/api/commissions/{row.Id}/confirm", new { }));
        var refused = await ceo.PutAsJsonAsync($"/api/applications/{appId}/route", new { agreementId = direct.Versions[0].Id });
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
    }
}
