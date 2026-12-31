using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Everest.Api.Agents;
using Everest.Api.Applications;
using Everest.Api.Students;
using Everest.Domain.Agents;
using static Everest.Api.Tests.PartnersTests;

namespace Everest.Api.Tests;

/// <summary>Each agent's own commission table, and the share entered against it (R05-01).</summary>
[Collection(ApiCollection.Name)]
public class AgentRatesTests(ApiFactory factory)
{
    private static object Line(
        string kind, decimal value, string? currency = null, Guid? universityId = null, Guid? programId = null,
        string startsOn = "2026-01-01", string? endsOn = null) =>
        new { kind, value, currency, universityId, programId, startsOn, endsOn };

    private static object Share(decimal amount, string? reason = null) => new { amount = new { amount, currency = "USD" }, reason };

    private async Task<AgentProfile> AgentAsync(HttpClient owner) =>
        await ReadAsync<AgentProfile>(await owner.PostAsJsonAsync("/api/agents", new
        {
            marketId = Market.ArabId,
            fullName = $"وكيل {Guid.NewGuid():N}"[..12],
            country = "Turkey",
            city = "Istanbul",
            phone = "+90 500 000 00 00",
        }), HttpStatusCode.Created);

    private static async Task<string> FieldAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var problem = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return Assert.Single(problem.RootElement.GetProperty("errors").EnumerateObject()).Name;
    }

    private static async Task<AgreedShare?> MatchAsync(HttpClient client, Guid agentId, Guid universityId, string? program = null, string on = "2026-11-10")
    {
        var response = await client.GetAsync($"/api/agents/{agentId}/rates/match?universityId={universityId}&program={program}&on={on}");
        return response.StatusCode == HttpStatusCode.NoContent ? null : await ReadAsync<AgreedShare>(response);
    }

    [Fact]
    public async Task Each_agent_has_its_own_table_and_only_those_who_manage_agents_change_it()
    {
        var ceo = await factory.AdminAsync();
        var owner = await factory.NewUserAsync("Staff", position: "MarketManager");
        var (first, second) = (await AgentAsync(owner), await AgentAsync(owner));
        var universityId = await ProgramsTests.UniversityAsync(ceo);
        var other = await ProgramsTests.UniversityAsync(ceo);
        var program = await ProgramsTests.CreateAsync(ceo, ProgramsTests.Body(universityId, name: "Medicine", annualFee: 20000));
        var rates = $"/api/agents/{first.Id}/rates";

        // The same university, and each agent their own terms.
        await ReadAsync<List<AgentRateRow>>(await owner.PostAsJsonAsync(rates, Line("Fixed", 500, "USD")));
        await ReadAsync<List<AgentRateRow>>(await owner.PostAsJsonAsync($"/api/agents/{second.Id}/rates", Line("Fixed", 800, "USD", universityId)));
        Assert.Equal((500m, 800m), ((await MatchAsync(owner, first.Id, universityId))!.Amount!.Amount, (await MatchAsync(owner, second.Id, universityId))!.Amount!.Amount));
        // No line covers the other university for the second agent.
        Assert.Null(await MatchAsync(owner, second.Id, other));

        // The program's line beats the university's, which beats the line for everything; each from its first day.
        await ReadAsync<List<AgentRateRow>>(await owner.PostAsJsonAsync(rates, Line("Fixed", 650, "USD", universityId, program.Id)));
        var table = await ReadAsync<List<AgentRateRow>>(await owner.PostAsJsonAsync(rates, Line("PercentOfFee", 7, null, universityId, startsOn: "2027-01-01")));
        Assert.Equal(3, table.Count);
        Assert.Equal(650m, (await MatchAsync(owner, first.Id, universityId, "medicine"))!.Amount!.Amount);
        Assert.Equal(500m, (await MatchAsync(owner, first.Id, universityId, "Law"))!.Amount!.Amount);
        var later = (await MatchAsync(owner, first.Id, universityId, "Law", "2027-02-01"))!;
        // A percentage of a fee the registration doesn't have yet can't be worked out: the line is still named.
        Assert.Equal((AgentRateKind.PercentOfFee, 7m, null, "fee"), (later.Kind, later.Rate, later.Amount, later.Unknown));

        // Wrong lines are refused under their own field.
        Assert.Equal("value", await FieldAsync(await owner.PostAsJsonAsync(rates, Line("PercentOfEverest", 120))));
        Assert.Equal("value", await FieldAsync(await owner.PostAsJsonAsync(rates, Line("Fixed", 0, "USD"))));
        Assert.Equal("currency", await FieldAsync(await owner.PostAsJsonAsync(rates, Line("Fixed", 100))));
        Assert.Equal("programId", await FieldAsync(await owner.PostAsJsonAsync(rates, Line("Fixed", 100, "USD", other, program.Id))));
        Assert.Equal("endsOn", await FieldAsync(await owner.PostAsJsonAsync(rates, Line("Fixed", 100, "USD", endsOn: "2025-12-31"))));

        // The table is the agent's commercial terms: marketing and hospitality neither see it nor change it.
        foreach (var position in new[] { "Marketing", "Hospitality" })
        {
            var outsider = await factory.NewUserAsync("Staff", position: position);
            Assert.Equal(HttpStatusCode.Forbidden, (await outsider.GetAsync(rates)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await outsider.GetAsync($"{rates}/match?universityId={universityId}&on=2026-11-10")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await outsider.PostAsJsonAsync(rates, Line("Fixed", 1, "USD"))).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await outsider.DeleteAsync($"{rates}/{table[0].Id}")).StatusCode);
            Assert.False((await ReadAsync<AgentProfile>(await outsider.GetAsync($"/api/agents/{first.Id}"))).CanSeeRates);
        }

        // Accounting approves shares against it, so it reads the table and doesn't write it.
        var finance = await factory.NewUserAsync("Staff", position: "FinanceOfficer");
        Assert.Equal(3, (await ReadAsync<List<AgentRateRow>>(await finance.GetAsync(rates))).Count);
        Assert.Equal(HttpStatusCode.Forbidden, (await finance.PostAsJsonAsync(rates, Line("Fixed", 1, "USD"))).StatusCode);

        // Another market's manager doesn't reach this agent's table at all.
        var iranian = await factory.NewUserAsync("Staff", position: "MarketManager", markets: [Market.IranianId]);
        Assert.NotEqual(HttpStatusCode.OK, (await iranian.GetAsync(rates)).StatusCode);
        Assert.False((await iranian.PostAsJsonAsync(rates, Line("Fixed", 1, "USD"))).IsSuccessStatusCode);
        // Nor does a line's id reach it through another agent.
        Assert.Equal(HttpStatusCode.NotFound, (await owner.DeleteAsync($"/api/agents/{second.Id}/rates/{table[0].Id}")).StatusCode);

        // A program named by a table stays in the catalog.
        var kept = await ceo.DeleteAsync($"/api/programs/{program.Id}");
        Assert.Equal((HttpStatusCode.Conflict, "in_agent_rates"), (kept.StatusCode, await CodeAsync(kept)));

        var changed = await ReadAsync<List<AgentRateRow>>(await owner.PutAsJsonAsync(
            $"{rates}/{table.Single(r => r.Program is not null).Id}", Line("Fixed", 700, "USD", universityId, program.Id)));
        Assert.Equal(700m, changed.Single(r => r.Program is not null).Value);
        Assert.Equal(2, (await ReadAsync<List<AgentRateRow>>(await owner.DeleteAsync($"{rates}/{changed.Single(r => r.Program is not null).Id}"))).Count);
        Assert.True((await ReadAsync<AgentProfile>(await owner.GetAsync($"/api/agents/{first.Id}"))).CanSeeRates);
    }

    [Fact]
    public async Task A_share_that_isnt_what_the_table_gives_needs_its_reason()
    {
        var ceo = await factory.AdminAsync();
        var finance = await factory.NewUserAsync("Staff", position: "FinanceOfficer");
        var admissions = await factory.NewUserAsync("Staff", position: "AdmissionsOfficer");
        var owner = await factory.NewUserAsync("Staff", position: "MarketManager");
        var agent = await AgentAsync(owner);
        var rates = $"/api/agents/{agent.Id}/rates";

        // Everest gets 15% of a 10,000 fee on this registration: 1,500.
        var universityId = await ProgramsTests.UniversityAsync(ceo);
        var partner = await InForceAsync(ceo, new { kind = "University", universityId }, Terms(15));
        var application = await ApplicationAsync(ceo, universityId, agentId: agent.Id);
        var appId = application.Application.Id;
        var studentUrl = $"/api/students/{application.Application.Student.Id}";
        MultipartFormDataContent Letter(string stage)
        {
            var file = new ByteArrayContent("%PDF-1.4 letter"u8.ToArray());
            file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
            return new MultipartFormDataContent { { new StringContent(stage), "stage" }, { file, "file", "letter.pdf" } };
        }

        await ReadAsync<List<AgentRateRow>>(await owner.PostAsJsonAsync(rates, Line("PercentOfEverest", 40)));
        await ReadAsync<ApplicationDetail>(await admissions.PostAsync($"/api/applications/{appId}/stage", Letter("PreliminaryAcceptance")));
        var registered = await ReadAsync<ApplicationDetail>(await admissions.PostAsync($"/api/applications/{appId}/stage", Letter("FinalAcceptance")));
        var share = $"/api/enrollments/{registered.EnrollmentId}/commission";
        async Task<EnrollmentView> SeenByAsync(HttpClient user) =>
            (await user.GetFromJsonAsync<StudentProfile>(studentUrl, Json))!.Enrollments.Single(e => e.Id == registered.EnrollmentId);

        // Before the route is chosen Everest's commission isn't known: the line is named, the amount isn't.
        Assert.Equal((AgentRateKind.PercentOfEverest, null, "everest"), ((await SeenByAsync(owner)).Agreed!.Kind, (await SeenByAsync(owner)).Agreed!.Amount, (await SeenByAsync(owner)).Agreed!.Unknown));
        await ReadAsync<ApplicationDetail>(await ceo.PutAsJsonAsync($"/api/applications/{appId}/route", new { agreementId = partner.Versions[0].Id }));

        // 40% of 1,500. Only whoever enters the share is told.
        var agreed = (await SeenByAsync(owner)).Agreed!;
        Assert.Equal((40m, 600m, "USD"), (agreed.Rate, agreed.Amount!.Amount, agreed.Amount.Currency.ToString()));
        Assert.Null((await SeenByAsync(admissions)).Agreed);

        // R05-01: another amount needs its reason, and both are kept with who entered it.
        Assert.Equal("reason", await FieldAsync(await owner.PutAsJsonAsync(share, Share(500))));
        Assert.Equal("reason", await FieldAsync(await owner.PutAsJsonAsync(share, Share(500, "   "))));
        var entered = await ReadAsync<EnrollmentView>(await owner.PutAsJsonAsync(share, Share(500, "الوكيل قبل بأقل هالموسم")));
        Assert.Equal((500m, 600m, "الوكيل قبل بأقل هالموسم"), (entered.Commission!.Amount.Amount, entered.Commission.Agreed!.Amount, entered.Commission.DifferenceReason));
        var row = Assert.Single((await ReadAsync<StaffCommissions>(await finance.GetAsync($"/api/agents/{agent.Id}/commissions"))).Rows);
        Assert.Equal((600m, "الوكيل قبل بأقل هالموسم"), (row.Agreed!.Amount, row.DifferenceReason));
        Assert.NotNull(row.EnteredBy);

        // What the table gives needs no reason, and an old one doesn't stay.
        var exact = await ReadAsync<EnrollmentView>(await owner.PutAsJsonAsync(share, Share(600)));
        Assert.Equal((600m, 600m, null), (exact.Commission!.Amount.Amount, exact.Commission.Agreed!.Amount, exact.Commission.DifferenceReason));

        // The university's own line wins: 5% of the 10,000 fee. A changed table doesn't rewrite what was entered.
        await ReadAsync<List<AgentRateRow>>(await owner.PostAsJsonAsync(rates, Line("PercentOfFee", 5, null, universityId)));
        Assert.Equal(500m, (await SeenByAsync(owner)).Agreed!.Amount!.Amount);
        Assert.Equal(600m, (await SeenByAsync(owner)).Commission!.Agreed!.Amount);
        Assert.Equal("reason", await FieldAsync(await owner.PutAsJsonAsync(share, Share(600))));
        await ReadAsync<EnrollmentView>(await owner.PutAsJsonAsync(share, Share(500)));

        // A registration entered by hand: a set amount is compared at once.
        var second = await ProgramsTests.UniversityAsync(ceo);
        await ReadAsync<List<AgentRateRow>>(await owner.PostAsJsonAsync(rates, Line("Fixed", 300, "USD", second)));
        object Registration(decimal amount, string? commissionReason = null) => new
        {
            universityId = second, enrolledOn = "2026-11-10", program = "Law", installments = Array.Empty<object>(),
            commission = new { amount, currency = "USD" }, commissionReason,
        };
        Assert.Equal("commissionReason", await FieldAsync(await ceo.PostAsJsonAsync($"{studentUrl}/enrollments", Registration(250))));
        var direct = await ReadAsync<EnrollmentView>(await ceo.PostAsJsonAsync($"{studentUrl}/enrollments", Registration(250, "اتفاق خاص")), HttpStatusCode.Created);
        Assert.Equal((250m, 300m, "اتفاق خاص"), (direct.Commission!.Amount.Amount, direct.Commission.Agreed!.Amount, direct.Commission.DifferenceReason));

        // With no line that fits, the share is entered as before.
        var bare = await AgentAsync(owner);
        var student = await ReadAsync<StudentProfile>(await ceo.PostAsJsonAsync("/api/students",
            new { firstName = "طالب", lastName = "بلا جدول", passportNumber = TestPapers.NewPassport(), passportCountry = "SY", agentId = bare.Id }), HttpStatusCode.Created);
        var free = await ReadAsync<EnrollmentView>(await ceo.PostAsJsonAsync($"/api/students/{student.Id}/enrollments", Registration(250)), HttpStatusCode.Created);
        Assert.Null(free.Commission!.Agreed);
    }
}
