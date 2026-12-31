using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Everest.Api.Agents;
using Everest.Api.Applications;
using Everest.Api.Auth;
using Everest.Api.Students;
using Everest.Domain.Agents;
using Everest.Domain.Students;

namespace Everest.Api.Tests;

/// <summary>Agent accounts' owners, transfers, markets and the commission on the certificate (owner spec R03-01 … R03-04).</summary>
[Collection(ApiCollection.Name)]
public class AgentOwnersTests(ApiFactory factory)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        Assert.True(expected == response.StatusCode, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
    }

    private static async Task<string?> CodeAsync(HttpResponseMessage response)
    {
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.TryGetProperty("code", out var code) ? code.GetString() : null;
    }

    private static string Unique(string prefix) => $"{prefix} {Guid.NewGuid():N}"[..(prefix.Length + 9)];

    private static async Task<Guid> MeAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<CurrentUser>("/api/auth/me"))!.Id;

    private static Task<HttpResponseMessage> AddAgentAsync(HttpClient client, Guid? marketId = null, Guid? ownerId = null) =>
        client.PostAsJsonAsync("/api/agents", new
        {
            fullName = Unique("وكيل"),
            country = "Turkey",
            city = "Istanbul",
            phone = "+90 500 000 00 00",
            email = (string?)null,
            marketId,
            ownerId,
        });

    private static async Task<AgentProfile> AgentAsync(HttpClient client, Guid? marketId = null) =>
        await ReadAsync<AgentProfile>(await AddAgentAsync(client, marketId), HttpStatusCode.Created);

    private static async Task<StudentProfile> StudentAsync(HttpClient client, Guid? agentId) =>
        await ReadAsync<StudentProfile>(
            await client.PostAsJsonAsync("/api/students", new { firstName = "طالب", lastName = $"{Guid.NewGuid():N}"[..8], passportNumber = TestPapers.NewPassport(), passportCountry = "SY", agentId }), HttpStatusCode.Created);

    private static Task<HttpResponseMessage> TransferAsync(HttpClient client, Guid agentId, Guid toOwnerId, int year = 2027) =>
        client.PostAsJsonAsync($"/api/agents/{agentId}/transfers", new { toOwnerId, reason = "إعادة توزيع الحسابات", appliesFromYear = year });

    private static MultipartFormDataContent Payment(string paidOn)
    {
        var file = new ByteArrayContent("%PDF-1.4 receipt"u8.ToArray());
        file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        return new MultipartFormDataContent
        {
            { new StringContent(paidOn), "paidOn" },
            { new StringContent("2000"), "amount" },
            { new StringContent("USD"), "currency" },
            { file, "file", "decont.pdf" },
        };
    }

    private Task<HttpClient> ArabManagerAsync() => factory.NewUserAsync("Staff", position: "MarketManager");

    private Task<HttpClient> IranianManagerAsync() => factory.NewUserAsync("Staff", position: "MarketManager", markets: [Market.IranianId]);

    private Task<HttpClient> DeputyAsync() => factory.NewUserAsync("Admin", position: "Deputy");

    [Fact]
    public async Task A_market_manager_adds_agents_to_their_own_market_and_owns_them()
    {
        var manager = await ArabManagerAsync();
        var me = await MeAsync(manager);

        var agent = await AgentAsync(manager);
        Assert.Equal(Market.ArabId, agent.Market!.Id);
        Assert.Equal(me, agent.Owner!.Id);
        var period = Assert.Single(agent.Owners!);
        Assert.Null(period.EndedAt);

        Assert.Equal(HttpStatusCode.BadRequest, (await AddAgentAsync(manager, Market.IranianId)).StatusCode);

        // The founder's portfolio is the CEO's and the deputy's to fill.
        var admissions = await factory.NewAgentsStaffAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await AddAgentAsync(admissions, Market.FounderId)).StatusCode);
        var ceo = await factory.AdminAsync();
        Assert.Equal(Market.FounderId, (await AgentAsync(ceo, Market.FounderId)).Market!.Id);

        // Plain staff can't add agents at all (R03-01).
        var employee = await factory.NewUserAsync("Staff", position: "Employee");
        Assert.Equal(HttpStatusCode.Forbidden, (await AddAgentAsync(employee)).StatusCode);
    }

    [Fact]
    public async Task A_transfer_is_asked_by_the_manager_and_approved_by_the_deputy_keeping_both_periods()
    {
        var manager = await ArabManagerAsync();
        var managerId = await MeAsync(manager);
        var (newOwner, _) = await factory.NewUserWithEmailAsync("Staff", position: "Employee");
        var newOwnerId = await MeAsync(newOwner);
        var deputy = await DeputyAsync();
        var agent = await AgentAsync(manager);

        var asked = await ReadAsync<AgentProfile>(await TransferAsync(manager, agent.Id, newOwnerId));
        Assert.Equal(managerId, asked.Owner!.Id);
        Assert.Equal(newOwnerId, asked.PendingTransfer!.To.Id);
        Assert.False(asked.CanApproveTransfer);

        // One open request per account.
        var again = await TransferAsync(manager, agent.Id, newOwnerId);
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal("transfer_pending", await CodeAsync(again));

        // The market manager can't approve it; the deputy sees it waiting and is told about it.
        Assert.Equal(HttpStatusCode.Forbidden,
            (await manager.PostAsJsonAsync($"/api/agent-transfers/{asked.PendingTransfer.Id}/approve", new { })).StatusCode);
        var waiting = await deputy.GetFromJsonAsync<List<AgentTransferRow>>("/api/agent-transfers", Json);
        Assert.Contains(waiting!, t => t.Id == asked.PendingTransfer.Id);
        var notes = await deputy.GetStringAsync("/api/notifications");
        Assert.Contains("AgentTransferRequested", notes);

        var approved = await ReadAsync<AgentProfile>(
            await deputy.PostAsJsonAsync($"/api/agent-transfers/{asked.PendingTransfer.Id}/approve", new { note = "تمام" }));
        Assert.Equal(newOwnerId, approved.Owner!.Id);
        Assert.Null(approved.PendingTransfer);
        Assert.Equal(2, approved.Owners!.Count);
        var current = approved.Owners.Single(o => o.EndedAt is null);
        Assert.Equal(newOwnerId, current.Owner.Id);
        Assert.Equal("إعادة توزيع الحسابات", current.Reason);
        Assert.Equal(2027, current.AppliesFromYear);
        Assert.Contains(approved.Owners, o => o.Owner.Id == managerId && o.EndedAt is not null);

        Assert.Equal(HttpStatusCode.Conflict,
            (await deputy.PostAsJsonAsync($"/api/agent-transfers/{asked.PendingTransfer.Id}/reject", new { })).StatusCode);
    }

    [Fact]
    public async Task A_transfer_between_two_payments_does_not_move_the_student()
    {
        var manager = await ArabManagerAsync();
        var managerId = await MeAsync(manager);
        var ceo = await factory.AdminAsync();
        var (other, _) = await factory.NewUserWithEmailAsync("Staff", position: "Employee");
        var otherId = await MeAsync(other);
        var agent = await AgentAsync(manager);
        var student = await StudentAsync(manager, agent.Id);
        var university = await ReadAsync<UniversityRow>(
            await ceo.PostAsJsonAsync("/api/universities", new { name = Unique("Uni"), country = "Turkey", city = "Istanbul" }),
            HttpStatusCode.Created);
        var enrollment = await ReadAsync<EnrollmentView>(
            await manager.PostAsJsonAsync($"/api/students/{student.Id}/enrollments", new
            {
                universityId = university.Id,
                enrolledOn = "2026-09-01",
                installments = new[]
                {
                    new { amount = 2000m, currency = "USD", dueOn = "2026-10-01" },
                    new { amount = 2000m, currency = "USD", dueOn = "2026-11-01" },
                },
            }),
            HttpStatusCode.Created);

        await ReadAsync<EnrollmentView>(await manager.PostAsync($"/api/installments/{enrollment.Installments[0].Id}/payment", Payment("2026-10-01")));

        // The CEO reviews transfers: asked by them, it applies at once.
        var moved = await ReadAsync<AgentProfile>(await TransferAsync(ceo, agent.Id, otherId, year: 2026));
        Assert.Equal(otherId, moved.Owner!.Id);

        await ReadAsync<EnrollmentView>(await manager.PostAsync($"/api/installments/{enrollment.Installments[1].Id}/payment", Payment("2026-11-01")));

        var profile = await ReadAsync<StudentProfile>(await manager.GetAsync($"/api/students/{student.Id}"));
        var managerName = (await manager.GetFromJsonAsync<CurrentUser>("/api/auth/me"))!.FullName;
        Assert.Equal(managerName, profile.Enrollments.Single().CreditedTo);
        Assert.NotEqual(managerId, otherId);
    }

    [Fact]
    public async Task Each_market_manager_sees_only_their_market_and_the_others_names_and_owners()
    {
        var arab = await ArabManagerAsync();
        var iranian = await IranianManagerAsync();
        var ceo = await factory.AdminAsync();

        var arabAgent = await AgentAsync(arab);
        var iranianAgent = await AgentAsync(iranian);
        var founderAgent = await AgentAsync(ceo, Market.FounderId);
        var arabStudent = await StudentAsync(arab, arabAgent.Id);
        var iranianStudent = await StudentAsync(iranian, iranianAgent.Id);

        var list = await arab.GetFromJsonAsync<List<AgentListItem>>("/api/agents", Json);
        var mine = list!.Single(a => a.Id == arabAgent.Id);
        Assert.False(mine.Limited);
        Assert.Equal("+90 500 000 00 00", mine.Phone);
        var theirs = list!.Single(a => a.Id == iranianAgent.Id);
        Assert.True(theirs.Limited);
        Assert.Equal("", theirs.Phone);
        Assert.Equal(iranianAgent.Owner!.Id, theirs.Owner!.Id);
        Assert.DoesNotContain(list!, a => a.Id == founderAgent.Id);

        Assert.Equal(HttpStatusCode.NotFound, (await arab.GetAsync($"/api/agents/{iranianAgent.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await arab.GetAsync($"/api/agents/{iranianAgent.Id}/installments")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await arab.GetAsync($"/api/agents/{founderAgent.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await arab.GetAsync($"/api/agents/{arabAgent.Id}")).StatusCode);

        // R11-04: the market manager's students don't include the other market's.
        var students = await arab.GetFromJsonAsync<List<StudentListItem>>("/api/students", Json);
        Assert.Contains(students!, s => s.Id == arabStudent.Id);
        Assert.DoesNotContain(students!, s => s.Id == iranianStudent.Id);
        Assert.Equal(HttpStatusCode.NotFound, (await arab.GetAsync($"/api/students/{iranianStudent.Id}")).StatusCode);

        // Nor can they file a student under the other market's agent.
        Assert.Equal(HttpStatusCode.BadRequest,
            (await arab.PostAsJsonAsync("/api/students", new { firstName = "x", lastName = "y", passportNumber = TestPapers.NewPassport(), passportCountry = "SY", agentId = iranianAgent.Id })).StatusCode);

        // Everyone else is unaffected.
        var ceoList = await ceo.GetFromJsonAsync<List<AgentListItem>>("/api/agents", Json);
        Assert.Contains(ceoList!, a => a.Id == founderAgent.Id && !a.Limited);
    }

    [Fact]
    public async Task The_commission_is_owed_once_the_student_certificate_is_uploaded()
    {
        var manager = await ArabManagerAsync();
        var admissions = await factory.NewUserAsync("Staff", position: "AdmissionsOfficer");
        var agent = await AgentAsync(manager);
        var student = await StudentAsync(manager, agent.Id);
        var keeper = await factory.AdminAsync();
        var universityId = await ProgramsTests.UniversityAsync(keeper);
        var program = await ProgramsTests.CreateAsync(keeper, ProgramsTests.Body(universityId, annualFee: 5000));

        await TestPapers.UploadAsync(manager, $"/api/students/{student.Id}");
        var created = await ReadAsync<ApplicationDetail>(
            await manager.PostAsJsonAsync($"/api/students/{student.Id}/applications",
                new { programId = program.Id, intakeYear = 2027, intakeTerm = "Fall" }),
            HttpStatusCode.Created);
        var id = created.Application.Id;
        await ReadAsync<ApplicationDetail>(await admissions.PostAsync($"/api/applications/{id}/stage", Letter("PreliminaryAcceptance")));
        var registered = await ReadAsync<ApplicationDetail>(
            await admissions.PostAsync($"/api/applications/{id}/stage", Letter("FinalAcceptance")));

        var withCommission = await ReadAsync<EnrollmentView>(await manager.PutAsJsonAsync(
            $"/api/enrollments/{registered.EnrollmentId}/commission", new { amount = new { amount = 600m, currency = "USD" } }));
        Assert.Equal(CommissionStatus.Entered, withCommission.Commission!.Status);
        var admin = await factory.AdminAsync();
        // Everest's own commission caps the share, so the route comes first: 15% of 5000.
        var partner = await PartnersTests.InForceAsync(admin, new { kind = "University", universityId }, PartnersTests.Terms(15));
        await ReadAsync<ApplicationDetail>(await admin.PutAsJsonAsync($"/api/applications/{id}/route", new { agreementId = partner.Versions[0].Id }));
        var approved = await ReadAsync<EnrollmentView>(
            await admin.PostAsync($"/api/enrollments/{registered.EnrollmentId}/commission/approve", null));
        Assert.Equal(CommissionStatus.AwaitingCertificate, approved.Commission!.Status);

        // Not payable yet: asking for the payout leaves it alone.
        var asked = await ReadAsync<PayoutResult>(
            await admin.PostAsJsonAsync($"/api/agents/{agent.Id}/commissions/request-payout", new { }));
        Assert.Equal(0, asked.Count);

        await ReadAsync<ApplicationDetail>(await admissions.PostAsync($"/api/applications/{id}/stage", Letter("Completed")));
        var profile = await ReadAsync<StudentProfile>(await manager.GetAsync($"/api/students/{student.Id}"));
        Assert.Equal(CommissionStatus.Due, profile.Enrollments.Single().Commission!.Status);
    }

    private static MultipartFormDataContent Letter(string stage)
    {
        var file = new ByteArrayContent("%PDF-1.4 letter"u8.ToArray());
        file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        return new MultipartFormDataContent
        {
            { new StringContent(stage), "stage" },
            { file, "file", "letter.pdf" },
        };
    }
}
