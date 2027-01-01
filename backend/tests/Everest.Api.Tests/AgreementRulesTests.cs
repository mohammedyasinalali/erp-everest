using System.Net;
using System.Net.Http.Json;
using Everest.Api.Applications;
using Everest.Api.Commissions;
using Everest.Api.Notifications;
using Everest.Api.Partners;
using Everest.Api.Treasury;
using Everest.Domain.Notifications;
using Everest.Domain.Partners;
using static Everest.Api.Tests.PartnersTests;
using static Everest.Api.Tests.TestMoney;

namespace Everest.Api.Tests;

/// <summary>
/// Which students an agreement speaks of and who has them alone (R04-02), what proves its conditions (R04-03), and
/// claims with their papers, what the agent gives back and their log (R05-04).
/// </summary>
[Collection(ApiCollection.Name)]
public class AgreementRulesTests(ApiFactory factory)
{
    private static object Rule(decimal rate, string[]? nationalities = null, string[]? degrees = null, string[]? faculties = null) => new
    {
        nationalities = nationalities ?? [], degrees = degrees ?? [], faculties = faculties ?? [],
        languages = Array.Empty<string>(), terms = Array.Empty<string>(), rateKind = "Percent", rate,
    };

    private static object WithRules(object[] rules, bool exclusive = false, Guid[]? universities = null, string @base = "TuitionFee") => new
    {
        effectiveFrom = "2027-01-01", effectiveBasis = "ApplicationDate", currency = "USD", @base, rateKind = "Percent", rate = 0,
        rules, exclusive, conditions = new[] { "PaymentProof", "AcceptanceCode" }, collection = "Cash", universityIds = universities ?? [],
    };

    private Task<HttpClient> FinanceAsync() => factory.NewUserAsync("Staff", position: "FinanceOfficer");

    /// <summary>An application routed through its university's own agreement, and its commission.</summary>
    private async Task<(ApplicationDetail Application, string Url)> RoutedAsync(HttpClient ceo, object terms, Guid? agentId = null)
    {
        var universityId = await ProgramsTests.UniversityAsync(ceo);
        var partner = await InForceAsync(ceo, new { kind = "University", universityId }, terms);
        var application = await ApplicationAsync(ceo, universityId, 6000, agentId: agentId);
        var routed = await ReadAsync<ApplicationDetail>(await ceo.PutAsJsonAsync(
            $"/api/applications/{application.Application.Id}/route", new { agreementId = partner.Versions[0].Id }));
        return (routed, $"/api/commissions/{routed.Commission!.Id}");
    }

    private static async Task<List<NotificationDto>> BellAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<NotificationsResponse>("/api/notifications", Json))!.Items;

    [Fact]
    public async Task The_rule_that_fits_the_student_gives_the_commission_and_without_one_it_is_by_hand()
    {
        var ceo = await factory.AdminAsync();
        // Everyone in these tests has a Syrian passport and studies a bachelor's in engineering.
        var (application, url) = await RoutedAsync(ceo, WithRules([Rule(30, ["SY"], ["Bachelor"], ["Engineering"]), Rule(10, ["IQ"])]));
        var c = await ReadAsync<CommissionDetail>(await ceo.GetAsync(url));
        Assert.Equal((1800m, 1800m, false), (c.Calculated, c.Gross, c.NoRule));

        // The passport turns out to be another country's: the second rule fits, at once.
        var student = $"/api/students/{application.Application.Student.Id}";
        async Task PassportAsync(string country) => Assert.Equal(HttpStatusCode.OK, (await ceo.PutAsJsonAsync(student, new
        {
            firstName = "طالب", lastName = "اختبار", nationality = "العراق", passportNumber = "N" + Random.Shared.NextInt64(10_000_000, 99_999_999),
            passportCountry = country,
        })).StatusCode);
        await PassportAsync("IQ");
        c = await ReadAsync<CommissionDetail>(await ceo.GetAsync(url));
        Assert.Equal((600m, 600m), (c.Calculated, c.Gross));

        // R04-02: no rule fits, so nothing is worked out and no old figure is left.
        await PassportAsync("JO");
        c = await ReadAsync<CommissionDetail>(await ceo.GetAsync(url));
        Assert.Equal((null, 0m, true), (c.Calculated, c.Gross, c.NoRule));
        var option = Assert.Single((await ceo.GetFromJsonAsync<List<RouteOption>>($"/api/applications/{application.Application.Id}/routes", Json))!);
        Assert.Equal((false, null), (option.Fits, option.ExpectedCommission));

        // Finance enters it by hand.
        var entered = await ReadAsync<CommissionDetail>(await (await FinanceAsync()).PutAsJsonAsync(url, new { gross = 500, tax = 0, bonus = 0 }));
        Assert.Equal(500m, entered.Total);
    }

    [Fact]
    public async Task Rules_are_checked_and_written_with_the_universities_faculties()
    {
        var ceo = await factory.AdminAsync();
        var universityId = await ProgramsTests.UniversityAsync(ceo);
        await ProgramsTests.CreateAsync(ceo, ProgramsTests.Body(universityId));
        Assert.Equal(["Engineering"], (await ceo.GetFromJsonAsync<List<string>>($"/api/partners/faculties?universityIds={universityId}"))!);
        // Not for those who don't write agreements.
        var hospitality = await factory.NewUserAsync("Staff", position: "Hospitality");
        Assert.Equal(HttpStatusCode.Forbidden, (await hospitality.GetAsync($"/api/partners/faculties?universityIds={universityId}")).StatusCode);

        var partner = await InForceAsync(ceo, new { kind = "University", universityId }, WithRules([Rule(20, degrees: ["Master"]), Rule(10)], exclusive: true));
        var version = partner.Versions[0];
        Assert.True(version.Exclusive);
        Assert.Equal([20m, 10m], version.Rules.Select(r => r.Rate));
        var second = await ReadAsync<CalculationResult>(await ceo.GetAsync($"/api/agreements/{version.Id}/calculate?fee=1000&rule=1"));
        Assert.Equal(100m, second.Commission!.Amount);

        var draft = (await ReadAsync<PartnerDetail>(await ceo.PostAsJsonAsync($"/api/partners/{partner.Id}/agreements",
            new { currency = "USD", effectiveFrom = "2027-06-01" }), HttpStatusCode.Created)).Versions[0];
        Assert.Equal(2, draft.Rules.Count);
        var refused = await ceo.PutAsJsonAsync($"/api/agreements/{draft.Id}", WithRules([Rule(10), Rule(120)]));
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("rules[1].rate", await refused.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task A_company_pays_a_different_rate_at_each_university_by_its_rules()
    {
        var ceo = await factory.AdminAsync();
        var first = await ProgramsTests.UniversityAsync(ceo);
        var second = await ProgramsTests.UniversityAsync(ceo);
        var third = await ProgramsTests.UniversityAsync(ceo);
        static object At(decimal rate, params Guid[] universities) => new
        {
            nationalities = Array.Empty<string>(), degrees = Array.Empty<string>(), faculties = Array.Empty<string>(),
            languages = Array.Empty<string>(), terms = Array.Empty<string>(), rateKind = "Percent", rate, universities,
        };

        var partner = await ReadAsync<PartnerDetail>(
            await ceo.PostAsJsonAsync("/api/partners", new { kind = "Company", name = $"شركة {Guid.NewGuid():N}"[..14] }), HttpStatusCode.Created);
        var draft = (await ReadAsync<PartnerDetail>(await ceo.PostAsJsonAsync($"/api/partners/{partner.Id}/agreements",
            new { currency = "USD", effectiveFrom = "2027-01-01" }), HttpStatusCode.Created)).Versions[0];

        // R04-02: a rule names only universities the version covers.
        var refused = await ceo.PutAsJsonAsync($"/api/agreements/{draft.Id}", WithRules([At(20, third)], universities: [first, second]));
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("rules[0].universities", await refused.Content.ReadAsStringAsync());

        var saved = await ReadAsync<PartnerDetail>(await ceo.PutAsJsonAsync($"/api/agreements/{draft.Id}",
            WithRules([At(20, first), At(10)], universities: [first, second])));
        Assert.Equal([first], saved.Versions[0].Rules[0].Universities!);
        await ReadAsync<PartnerDetail>(await ceo.PostAsync($"/api/agreements/{draft.Id}/activate", null));

        // The same company, the same student and the same fee: 20% at the first university, 10% at the second.
        async Task<decimal?> CommissionAtAsync(Guid universityId)
        {
            var url = $"/api/applications/{(await ApplicationAsync(ceo, universityId, 6000)).Application.Id}";
            var option = (await ceo.GetFromJsonAsync<List<RouteOption>>($"{url}/routes", Json))!.Single(o => o.PartnerId == partner.Id);
            var routed = await ReadAsync<ApplicationDetail>(await ceo.PutAsJsonAsync($"{url}/route", new { agreementId = option.AgreementId }));
            var commission = await ReadAsync<CommissionDetail>(await ceo.GetAsync($"/api/commissions/{routed.Commission!.Id}"));
            // What the route offered is what the commission was worked out at.
            Assert.Equal(option.ExpectedCommission?.Amount, commission.Calculated);
            return commission.Calculated;
        }

        Assert.Equal(1200m, await CommissionAtAsync(first));
        Assert.Equal(600m, await CommissionAtAsync(second));
    }

    [Fact]
    public async Task Going_around_an_exclusive_partner_needs_its_reason()
    {
        var ceo = await factory.AdminAsync();
        var universityId = await ProgramsTests.UniversityAsync(ceo);
        var direct = await InForceAsync(ceo, new { kind = "University", universityId }, Terms(15));
        var company = await InForceAsync(ceo, new { kind = "Company", name = $"شركة {Guid.NewGuid():N}"[..14] },
            WithRules([Rule(10, ["SY"])], exclusive: true, universities: [universityId]));
        var url = $"/api/applications/{(await ApplicationAsync(ceo, universityId)).Application.Id}";
        var options = (await ceo.GetFromJsonAsync<List<RouteOption>>($"{url}/routes", Json))!;
        Assert.Equal([company.Id], options.Where(o => o.Exclusive).Select(o => o.PartnerId));

        var refused = await ceo.PutAsJsonAsync($"{url}/route", new { agreementId = direct.Versions[0].Id });
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("\"note\"", await refused.Content.ReadAsStringAsync());
        await ReadAsync<ApplicationDetail>(await ceo.PutAsJsonAsync($"{url}/route",
            new { agreementId = direct.Versions[0].Id, note = "الشركة وافقت" }));
        await ReadAsync<ApplicationDetail>(await ceo.PutAsJsonAsync($"{url}/route", new { agreementId = company.Versions[0].Id }));
    }

    [Fact]
    public async Task A_condition_is_met_by_its_proof_and_proving_it_collects_nothing()
    {
        var ceo = await factory.AdminAsync();
        var finance = await FinanceAsync();
        var (application, url) = await RoutedAsync(ceo, WithRules([Rule(30)]));

        // R04-03: neither a file nor a reference, then a date still to come.
        var bare = await finance.PostAsync($"{url}/evidence", Form(("condition", "AcceptanceCode"), ("provenOn", "2026-11-10")));
        Assert.Equal(HttpStatusCode.BadRequest, bare.StatusCode);
        Assert.Contains("\"reference\"", await bare.Content.ReadAsStringAsync());
        var early = await finance.PostAsync($"{url}/evidence", Form(("condition", "AcceptanceCode"), ("provenOn", "2027-01-10"), ("reference", "K1")));
        Assert.Contains("\"provenOn\"", await early.Content.ReadAsStringAsync());

        var code = await ProveAsync(finance, url, "AcceptanceCode");
        Assert.Equal(PartnerCommissionStatus.Conditional, code.Status);
        var proof = Assert.Single(code.Evidence);
        Assert.Equal((new DateOnly(2026, 11, 10), "REF AcceptanceCode"), (proof.ProvenOn, proof.Reference));
        Assert.NotNull(proof.RecordedBy);

        var paid = await ReadAsync<CommissionDetail>(await finance.PostAsync($"{url}/evidence",
            Form(("condition", "PaymentProof"), ("provenOn", "2026-11-12")).WithPdf("dekont.pdf")));
        Assert.Equal((PartnerCommissionStatus.Met, 0m), (paid.Status, paid.CollectedTotal));
        var file = paid.Evidence.Single(e => e.Condition == EligibilityCondition.PaymentProof).File!;
        Assert.Equal("dekont.pdf", file.Name);

        // The proof opens for those who work on commissions only.
        Assert.Equal(HttpStatusCode.OK, (await finance.GetAsync($"/api/files/{file.FileId}")).StatusCode);
        var marketing = await factory.NewUserAsync("Staff", position: "Marketing");
        Assert.Equal(HttpStatusCode.NotFound, (await marketing.GetAsync($"/api/files/{file.FileId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await marketing.PostAsync($"{url}/evidence",
            Form(("condition", "PaymentProof"), ("provenOn", "2026-11-12"), ("reference", "x")))).StatusCode);

        // A paper of another application isn't taken; one of this application is, without sending it again.
        Assert.Equal(HttpStatusCode.BadRequest, (await finance.PostAsync($"{url}/evidence",
            Form(("condition", "PaymentProof"), ("provenOn", "2026-11-12"), ("fileId", Guid.NewGuid())))).StatusCode);
        await ReadAsync<ApplicationDetail>(await ceo.PostAsync($"/api/applications/{application.Application.Id}/stage", SalesTests.Letter("PreliminaryAcceptance")));
        var paper = Assert.Single((await ReadAsync<CommissionDetail>(await finance.GetAsync(url))).ApplicationPapers);
        var again = await ReadAsync<CommissionDetail>(await finance.PostAsync($"{url}/evidence",
            Form(("condition", "AcceptanceCode"), ("provenOn", "2026-11-13"), ("fileId", paper.FileId))));
        Assert.Equal(paper.FileId, again.Evidence.Single(e => e.Condition == EligibilityCondition.AcceptanceCode).File!.FileId);

        var withdrawn = await ReadAsync<CommissionDetail>(await finance.DeleteAsync($"{url}/evidence/PaymentProof"));
        Assert.Equal(PartnerCommissionStatus.Conditional, withdrawn.Status);
    }

    [Fact]
    public async Task A_claim_keeps_its_papers_tells_who_decides_and_the_agent_owes_only_what_was_decided()
    {
        var ceo = await factory.AdminAsync();
        var finance = await FinanceAsync();
        var deputy = await factory.NewUserAsync("Admin", position: "Deputy");
        var scenario = await AgentScenario.CreateAsync(factory);
        var (application, url) = await RoutedAsync(ceo, WithRules([Rule(30)]), scenario.AgentId);
        await ProveAsync(finance, url, "PaymentProof", "AcceptanceCode");
        await ReadAsync<CommissionDetail>(await ceo.PostAsJsonAsync($"{url}/confirm", new { }));

        var claimed = await ReadAsync<CommissionDetail>(await finance.PostAsync($"{url}/claims",
            Form(("reason", "PartnerRejected"), ("details", "الجامعة رفضت الدفع")).WithPdf("ret.pdf")));
        var claim = Assert.Single(claimed.Claims);
        Assert.Equal("ret.pdf", Assert.Single(claim.Files).Name);
        Assert.Equal(scenario.AgentName, claimed.Agent);
        var notice = Assert.Single(await BellAsync(deputy), n => n.Type == NotificationType.CommissionClaimOpened
            && n.Data["code"] == application.Application.Code);
        Assert.Equal($"/commissions/{claimed.Id}", notice.Link);

        // More papers later; the log is for those who decide.
        await ReadAsync<CommissionDetail>(await finance.PostAsync($"/api/commissions/claims/{claim.Id}/files", Form().WithPdf("mektup.pdf")));
        Assert.Equal(HttpStatusCode.Forbidden, (await finance.GetAsync("/api/commissions/claims")).StatusCode);
        var log = await ReadAsync<ClaimLog>(await deputy.GetAsync($"/api/commissions/claims?open=true&search={application.Application.Code}"));
        Assert.Equal(2, Assert.Single(log.Items).Claim.Files.Count);
        Assert.True(log.Open >= 1);

        // Nothing comes off the agent until it's decided, and then as a debt that finance settles.
        async Task<List<ObligationRow>> OwedAsync() => (await ReadAsync<ObligationsView>(await ceo.GetAsync("/api/treasury/obligations")))
            .Items.Where(o => o.PartyId == scenario.AgentId && o.Direction == Everest.Domain.Treasury.ObligationDirection.OwedToUs).ToList();
        Assert.Empty(await OwedAsync());
        var tooMuch = await deputy.PostAsJsonAsync($"/api/commissions/claims/{claim.Id}/decide",
            new { decision = "LossApproved", approvedLoss = 1800, recoverFromAgent = 1900, note = "x" });
        Assert.Contains("\"recoverFromAgent\"", await tooMuch.Content.ReadAsStringAsync());
        var closed = await ReadAsync<CommissionDetail>(await deputy.PostAsJsonAsync($"/api/commissions/claims/{claim.Id}/decide",
            new { decision = "LossApproved", approvedLoss = 1800, recoverFromAgent = 700, note = "حسب اتفاق الوكيل" }));
        var recovery = closed.Claims[0].Recovery!;
        Assert.Equal((PartnerCommissionStatus.Closed, 700m, 0m), (closed.Status, recovery.Amount, recovery.Recovered));
        var owed = Assert.Single(await OwedAsync());
        Assert.Equal((recovery.ObligationId, 700m), (owed.Id, owed.Balance));
        Assert.Contains(await BellAsync(finance), n => n.Type == NotificationType.CommissionClaimDecided && n.Data["code"] == application.Application.Code);

        // Finance takes 300 from the agent: the claim shows it.
        var receipt = await ReadAsync<MovementRow>(await ceo.PostAsync("/api/treasury/movements", Form(
            ("kind", "Receipt"), ("toId", await SafeAsync(factory, 0)), ("amount", 300), ("operationOn", "2026-11-16"),
            ("counterparty", scenario.AgentName), ("exceptionReason", "x"))), HttpStatusCode.Created);
        var allocated = await ceo.PostAsync("/api/treasury/allocations", Form(
            ("targetId", owed.Id), ("movementId", receipt.Id), ("amount", 300)));
        Assert.True(allocated.IsSuccessStatusCode, await allocated.Content.ReadAsStringAsync());
        var after = await ReadAsync<ClaimLog>(await deputy.GetAsync($"/api/commissions/claims?open=false&search={application.Application.Code}"));
        Assert.Equal(300m, Assert.Single(after.Items).Claim.Recovery!.Recovered);
        Assert.Contains(after.Totals, t => t.Losses >= 1800 && t.ToRecover >= 700 && t.Recovered >= 300);
    }

    [Fact]
    public async Task A_refusal_after_payment_tells_those_who_decide()
    {
        var ceo = await factory.AdminAsync();
        var deputy = await factory.NewUserAsync("Admin", position: "Deputy");
        var (application, url) = await RoutedAsync(ceo, WithRules([Rule(30)]));
        var id = application.Application.Id;
        await ReadAsync<ApplicationDetail>(await ceo.PostAsync($"/api/applications/{id}/stage", SalesTests.Letter("PaymentUnderReview")));
        await ReadAsync<ApplicationDetail>(await ceo.PostAsJsonAsync($"/api/applications/{id}/cancel", new { reason = "الجامعة رفضت بعد الدفع", notes = "كتاب الجامعة بالبريد" }));

        // R05-04: a case to follow, nothing taken off by itself.
        var c = await ReadAsync<CommissionDetail>(await ceo.GetAsync(url));
        Assert.Equal((PartnerCommissionStatus.UnderReview, 0m), (c.Status, c.Losses));
        Assert.Contains(await BellAsync(deputy), n => n.Type == NotificationType.CommissionClaimOpened && n.Data["code"] == application.Application.Code);
    }
}
