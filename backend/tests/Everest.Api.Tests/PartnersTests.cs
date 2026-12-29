using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Everest.Api.Applications;
using Everest.Api.Partners;
using Everest.Api.Programs;
using Everest.Api.Students;
using Everest.Domain.Applications;
using Everest.Domain.Partners;

namespace Everest.Api.Tests;

/// <summary>Partners, agreement versions and the route an application goes through (owner spec R04-01 … R04-03).</summary>
[Collection(ApiCollection.Name)]
public class PartnersTests(ApiFactory factory)
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    internal static async Task<T> ReadAsync<T>(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        Assert.True(expected == response.StatusCode, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
    }

    internal static async Task<string?> CodeAsync(HttpResponseMessage response)
    {
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.TryGetProperty("code", out var code) ? code.GetString() : null;
    }

    internal static object Terms(decimal rate, string from = "2027-01-01", Guid[]? universities = null, object[]? discounts = null) => new
    {
        effectiveFrom = from,
        effectiveBasis = "ApplicationDate",
        endsOn = (string?)null,
        currency = "USD",
        @base = "TuitionFee",
        rateKind = "Percent",
        rate,
        discounts = discounts ?? [],
        conditions = new[] { "PaymentProof", "EnrollmentConfirmed" },
        collection = "Cash",
        universityIds = universities ?? [],
        exceptions = "كلية الطب",
        notes = (string?)null,
    };

    /// <summary>A partner with a version in force: the university's own, or a company covering it.</summary>
    internal static async Task<PartnerDetail> InForceAsync(HttpClient ceo, object create, object terms)
    {
        var partner = await ReadAsync<PartnerDetail>(await ceo.PostAsJsonAsync("/api/partners", create), HttpStatusCode.Created);
        partner = await ReadAsync<PartnerDetail>(await ceo.PostAsJsonAsync(
            $"/api/partners/{partner.Id}/agreements", new { currency = "USD", effectiveFrom = "2027-01-01" }), HttpStatusCode.Created);
        var draft = partner.Versions[0];
        await ReadAsync<PartnerDetail>(await ceo.PutAsJsonAsync($"/api/agreements/{draft.Id}", terms));
        return await ReadAsync<PartnerDetail>(await ceo.PostAsync($"/api/agreements/{draft.Id}/activate", null));
    }

    /// <summary>
    /// A student of <paramref name="staff"/> applying to a new program of the university. The program is put in the
    /// catalog by <paramref name="catalog"/> when the one applying doesn't keep it.
    /// </summary>
    internal static async Task<ApplicationDetail> ApplicationAsync(
        HttpClient staff, Guid universityId, decimal fee = 10000, string program = "Computer Engineering", Guid? agentId = null,
        HttpClient? catalog = null)
    {
        var created = await ProgramsTests.CreateAsync(catalog ?? staff, ProgramsTests.Body(universityId, name: program, annualFee: fee));
        var student = await ReadAsync<StudentProfile>(await staff.PostAsJsonAsync("/api/students", new
        {
            firstName = "طالب",
            lastName = "اختبار",
            nationality = "سوريا",
            passportNumber = "N" + Random.Shared.NextInt64(10_000_000, 99_999_999),
            passportCountry = "SY",
            agentId,
        }), HttpStatusCode.Created);
        await TestPapers.UploadAsync(staff, $"/api/students/{student.Id}");
        return await ReadAsync<ApplicationDetail>(await staff.PostAsJsonAsync(
            $"/api/students/{student.Id}/applications", new { programId = created.Id, intakeYear = 2027, intakeTerm = "Fall" }),
            HttpStatusCode.Created);
    }

    [Fact]
    public async Task A_university_agreement_is_written_as_a_draft_locked_in_force_and_replaced_by_a_new_version()
    {
        var ceo = await factory.AdminAsync();
        var universityId = await ProgramsTests.UniversityAsync(ceo);
        var partner = await InForceAsync(ceo, new { kind = "University", universityId }, Terms(15,
            discounts: [new { label = "خصم مبكر", kind = "Percent", value = 10 }]));

        var v1 = Assert.Single(partner.Versions);
        Assert.Equal(AgreementStatus.Active, v1.Status);
        Assert.NotNull(v1.ActivatedBy);
        Assert.Equal(["PaymentProof", "EnrollmentConfirmed"], v1.Conditions.Select(c => c.ToString()));

        // 10000 − 10% = 9000 × 15% = 1350.
        var example = await ReadAsync<CalculationResult>(await ceo.GetAsync($"/api/agreements/{v1.Id}/calculate?fee=10000"));
        Assert.Equal(1350m, example.Commission!.Amount);

        var locked = await ceo.PutAsJsonAsync($"/api/agreements/{v1.Id}", Terms(20));
        Assert.Equal(HttpStatusCode.Conflict, locked.StatusCode);
        Assert.Equal("not_draft", await CodeAsync(locked));

        // The same university can't be a partner twice.
        var twice = await ceo.PostAsJsonAsync("/api/partners", new { kind = "University", universityId });
        Assert.Equal("university_taken", await CodeAsync(twice));

        partner = await ReadAsync<PartnerDetail>(await ceo.PostAsJsonAsync(
            $"/api/partners/{partner.Id}/agreements", new { currency = "USD", effectiveFrom = "2027-09-01" }), HttpStatusCode.Created);
        var v2 = partner.Versions[0];
        Assert.Equal((2, AgreementStatus.Draft, 15m), (v2.Version, v2.Status, v2.Rate));
        var secondDraft = await ceo.PostAsJsonAsync($"/api/partners/{partner.Id}/agreements", new { currency = "USD", effectiveFrom = "2028-01-01" });
        Assert.Equal("draft_exists", await CodeAsync(secondDraft));

        await ReadAsync<PartnerDetail>(await ceo.PutAsJsonAsync($"/api/agreements/{v2.Id}", Terms(18, from: "2027-09-01")));
        partner = await ReadAsync<PartnerDetail>(await ceo.PostAsync($"/api/agreements/{v2.Id}/activate", null));
        Assert.Equal(AgreementStatus.Active, partner.Versions[0].Status);
        Assert.Equal((AgreementStatus.Ended, new DateOnly(2027, 8, 31)), (partner.Versions[1].Status, partner.Versions[1].EndsOn));

        var rows = (await ceo.GetFromJsonAsync<List<PartnerRow>>("/api/partners", Json))!;
        Assert.Equal(2, rows.Single(r => r.Id == partner.Id).ActiveVersion);
    }

    [Fact]
    public async Task The_ceo_chooses_the_route_and_after_payment_moving_it_needs_a_reason()
    {
        var ceo = await factory.AdminAsync();
        var admissions = await factory.NewUserAsync("Staff", position: "AdmissionsOfficer");
        var universityId = await ProgramsTests.UniversityAsync(ceo);
        var direct = await InForceAsync(ceo, new { kind = "University", universityId }, Terms(15));
        var company = await InForceAsync(ceo, new { kind = "Company", name = $"شركة {Guid.NewGuid():N}"[..14], country = "Turkey" },
            Terms(10, universities: [universityId]));
        var application = await ApplicationAsync(admissions, universityId, catalog: ceo);
        Assert.Null(application.Route);
        Assert.False(application.CanChooseRoute);

        // Admissions can't choose or even list the routes.
        Assert.Equal(HttpStatusCode.Forbidden, (await admissions.GetAsync($"/api/applications/{application.Application.Id}/routes")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admissions.PutAsJsonAsync(
            $"/api/applications/{application.Application.Id}/route", new { agreementId = direct.Versions[0].Id })).StatusCode);

        var options = (await ceo.GetFromJsonAsync<List<RouteOption>>($"/api/applications/{application.Application.Id}/routes", Json))!;
        Assert.Equal(2, options.Count);
        Assert.Equal(1500m, options.Single(o => o.Kind == PartnerKind.University).ExpectedCommission!.Amount);
        Assert.Equal(1000m, options.Single(o => o.Kind == PartnerKind.Company).ExpectedCommission!.Amount);

        var routed = await ReadAsync<ApplicationDetail>(await ceo.PutAsJsonAsync(
            $"/api/applications/{application.Application.Id}/route", new { agreementId = direct.Versions[0].Id }));
        Assert.Equal((direct.Id, 1), (routed.Route!.PartnerId, routed.Route.Version));
        Assert.Equal(1500m, routed.Route.ExpectedCommission!.Amount);

        // Admissions sees the route, not the money.
        var seen = await ReadAsync<ApplicationDetail>(await admissions.GetAsync($"/api/applications/{application.Application.Id}"));
        Assert.Equal(direct.Name, seen.Route!.PartnerName);
        Assert.Null(seen.Route.ExpectedCommission);

        // Before payment the CEO moves it freely; after payment only with the reason written down.
        await ReadAsync<ApplicationDetail>(await ceo.PutAsJsonAsync(
            $"/api/applications/{application.Application.Id}/route", new { agreementId = company.Versions[0].Id }));
        var form = new MultipartFormDataContent { { new StringContent("PaymentReceipt"), "kind" } };
        var pdf = new ByteArrayContent("%PDF-1.4 receipt"u8.ToArray());
        pdf.Headers.ContentType = new("application/pdf");
        form.Add(pdf, "file", "receipt.pdf");
        form.Add(new StringContent("PaymentUnderReview"), "stage");
        var paid = await ReadAsync<ApplicationDetail>(await admissions.PostAsync($"/api/applications/{application.Application.Id}/stage", form));
        Assert.Equal(ApplicationStage.PaymentUnderReview, paid.Application.Stage);

        var noReason = await ceo.PutAsJsonAsync($"/api/applications/{application.Application.Id}/route", new { agreementId = direct.Versions[0].Id });
        Assert.Equal(HttpStatusCode.BadRequest, noReason.StatusCode);
        Assert.Contains("\"note\"", await noReason.Content.ReadAsStringAsync());
        var moved = await ReadAsync<ApplicationDetail>(await ceo.PutAsJsonAsync(
            $"/api/applications/{application.Application.Id}/route",
            new { agreementId = direct.Versions[0].Id, note = "الجامعة طلبت التحويل المباشر، بموافقة الشركة" }));
        Assert.Equal(PartnerKind.University, moved.Route!.Kind);
        Assert.StartsWith("الجامعة طلبت", moved.Route.Note);
    }

    [Fact]
    public async Task A_company_route_only_for_the_universities_it_covers()
    {
        var ceo = await factory.AdminAsync();
        var covered = await ProgramsTests.UniversityAsync(ceo);
        var other = await ProgramsTests.UniversityAsync(ceo);
        var company = await InForceAsync(ceo, new { kind = "Company", name = $"شركة {Guid.NewGuid():N}"[..14] },
            Terms(10, universities: [covered]));
        var application = await ApplicationAsync(ceo, other);

        var refused = await ceo.PutAsJsonAsync(
            $"/api/applications/{application.Application.Id}/route", new { agreementId = company.Versions[0].Id });
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.DoesNotContain((await ceo.GetFromJsonAsync<List<RouteOption>>($"/api/applications/{application.Application.Id}/routes", Json))!,
            o => o.PartnerId == company.Id);
    }

    [Fact]
    public async Task Agreements_are_for_management_finance_and_university_relations()
    {
        var finance = await factory.NewUserAsync("Staff", position: "FinanceOfficer");
        var relations = await factory.NewUserAsync("Staff", position: "UniversityRelationsManager");
        var admissions = await factory.NewUserAsync("Staff", position: "AdmissionsManager");
        var sales = await factory.NewUserAsync("Staff", position: "SalesManager");
        Assert.Equal(HttpStatusCode.OK, (await finance.GetAsync("/api/partners")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await relations.GetAsync("/api/partners")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admissions.GetAsync("/api/partners")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await sales.GetAsync("/api/partners")).StatusCode);

        // Finance writes terms but doesn't choose routes.
        var universityId = await ProgramsTests.UniversityAsync(admissions);
        var partner = await InForceAsync(finance, new { kind = "University", universityId }, Terms(12));
        var application = await ApplicationAsync(admissions, universityId);
        Assert.Equal(HttpStatusCode.Forbidden, (await finance.PutAsJsonAsync(
            $"/api/applications/{application.Application.Id}/route", new { agreementId = partner.Versions[0].Id })).StatusCode);
    }

    [Fact]
    public async Task A_draft_can_be_deleted_but_a_version_that_was_in_force_stays()
    {
        var ceo = await factory.AdminAsync();
        var universityId = await ProgramsTests.UniversityAsync(ceo);
        var partner = await InForceAsync(ceo, new { kind = "University", universityId }, Terms(15));
        Assert.Equal(HttpStatusCode.Conflict, (await ceo.DeleteAsync($"/api/agreements/{partner.Versions[0].Id}")).StatusCode);

        partner = await ReadAsync<PartnerDetail>(await ceo.PostAsJsonAsync(
            $"/api/partners/{partner.Id}/agreements", new { currency = "USD", effectiveFrom = "2027-06-01" }), HttpStatusCode.Created);
        Assert.Equal(HttpStatusCode.NoContent, (await ceo.DeleteAsync($"/api/agreements/{partner.Versions[0].Id}")).StatusCode);

        var ended = await ReadAsync<PartnerDetail>(await ceo.PostAsJsonAsync(
            $"/api/agreements/{partner.Versions[1].Id}/end", new { lastDay = "2027-12-31" }));
        Assert.Equal(AgreementStatus.Ended, Assert.Single(ended.Versions).Status);

        // A draft reaching back over an earlier version isn't put in force.
        var bad = await ReadAsync<PartnerDetail>(await ceo.PostAsJsonAsync(
            $"/api/partners/{partner.Id}/agreements", new { currency = "USD", effectiveFrom = "2026-01-01" }), HttpStatusCode.Created);
        await ReadAsync<PartnerDetail>(await ceo.PutAsJsonAsync($"/api/agreements/{bad.Versions[0].Id}", Terms(15, from: "2026-01-01")));
        Assert.Equal(HttpStatusCode.BadRequest, (await ceo.PostAsync($"/api/agreements/{bad.Versions[0].Id}/activate", null)).StatusCode);
    }
}
