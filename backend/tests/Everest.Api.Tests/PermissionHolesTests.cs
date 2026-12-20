using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Everest.Api.Documents;
using Everest.Api.Students;
using Everest.Domain.Agents;
using Everest.Domain.Applications;
using Everest.Domain.Common;
using Everest.Domain.Files;
using Everest.Domain.Students;
using Everest.Domain.Universities;
using Everest.Infrastructure.Files;
using Everest.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace Everest.Api.Tests;

/// <summary>
/// Doors that were open to the wrong people: files, agent papers, registrations, installments and agents
/// (R01-04, R03-01, R03-02, R11-02). Each test signs in with a position that must be refused.
/// </summary>
[Collection(ApiCollection.Name)]
public class PermissionHolesTests(ApiFactory factory)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private static readonly byte[] Pdf = "%PDF-1.4 test"u8.ToArray();

    /// <summary>One agent of a market with everything that carries a file: a student's passport, an application's
    /// letter, the agent's contract and a payment receipt. Also a registration made from the application.</summary>
    private sealed record Market(
        Guid AgentId, Guid StudentId, Guid StudentFile, Guid ApplicationFile, Guid AgentPaperId, Guid AgentPaperFile,
        Guid ReceiptFile, Guid EnrollmentId, Guid InstallmentId, Guid RegisteredEnrollmentId);

    private Task<Market> MarketAsync(AgentPortfolio? portfolio) =>
        factory.WithServicesAsync(async services =>
        {
            var db = services.GetRequiredService<EverestDbContext>();
            var storage = services.GetRequiredService<IFileStorage>();
            var now = new DateTimeOffset(2026, 11, 15, 10, 0, 0, TimeSpan.Zero);

            async Task<StoredFile> FileAsync()
            {
                var key = $"test/{Guid.NewGuid():N}.pdf";
                await storage.SaveAsync(key, new MemoryStream(Pdf));
                return new StoredFile("paper.pdf", "application/pdf", Pdf.Length, key);
            }

            var suffix = Guid.NewGuid().ToString("N")[..8];
            var agent = new Agent($"وكيل {suffix}", "Turkey", "Istanbul", "+90 500 000 00 00");
            agent.SetPortfolio(portfolio);
            var university = new University($"Holes University {suffix}", "Turkey");
            var program = new UniversityProgram(university, "Medicine", Degree.Bachelor, StudyLanguage.English,
                new ProgramFees(Currency.USD, 5000, null, null, null, null));
            var student = new Student($"طالب {suffix}", agent);
            var studentFile = new StudentFile(student, StudentFileKind.Passport, await FileAsync(), null, null);
            var paper = new AgentDocument(agent, AgentDocumentType.AgencyContract, "عقد", await FileAsync());

            var application = new StudentApplication(student, program, 2027, IntakeTerm.Fall, new Money(5000, Currency.USD), null, now);
            var letter = application.AddFile(ApplicationFileKind.PreliminaryAcceptance, await FileAsync(), null, null);
            application.MoveTo(ApplicationStage.PreliminaryAcceptance, null, null, now);
            application.AddFile(ApplicationFileKind.FinalAcceptance, await FileAsync(), null, null);
            var registered = application.Register(new DateOnly(2026, 11, 15), null, null, now);

            var enrollment = new Enrollment(student, university, new DateOnly(2026, 11, 1));
            var installment = enrollment.AddInstallment(new Money(1000, Currency.USD), new DateOnly(2026, 12, 1));
            var receipt = enrollment.AddInstallment(new Money(1000, Currency.USD), new DateOnly(2026, 11, 1))
                .SubmitReceipt(new DateOnly(2026, 11, 1), new Money(1000, Currency.USD), await FileAsync(), now);

            db.AddRange(agent, university, program, student, studentFile, paper, application, enrollment);
            await db.SaveChangesAsync();
            return new Market(agent.Id, student.Id, studentFile.FileId, letter.FileId, paper.Id, paper.FileId,
                receipt.FileId, enrollment.Id, installment.Id, registered.Id);
        });

    [Fact]
    public async Task A_market_manager_opens_only_their_own_markets_files()
    {
        var arab = await MarketAsync(AgentPortfolio.Arab);
        var iranian = await MarketAsync(AgentPortfolio.Iranian);
        var founder = await MarketAsync(AgentPortfolio.Founder);
        var manager = await factory.NewUserAsync("Staff", position: "ArabMarketManager");

        foreach (var file in new[] { arab.StudentFile, arab.ApplicationFile, arab.AgentPaperFile, arab.ReceiptFile })
        {
            Assert.Equal(HttpStatusCode.OK, (await manager.GetAsync($"/api/files/{file}")).StatusCode);
        }

        // Another market's or the founder's file is a file that doesn't exist: 404, not 403.
        foreach (var market in new[] { iranian, founder })
        {
            foreach (var file in new[] { market.StudentFile, market.ApplicationFile, market.AgentPaperFile, market.ReceiptFile })
            {
                Assert.Equal(HttpStatusCode.NotFound, (await manager.GetAsync($"/api/files/{file}")).StatusCode);
            }
        }

        // Nobody else is limited by market.
        var ceo = await factory.AdminAsync();
        Assert.Equal(HttpStatusCode.OK, (await ceo.GetAsync($"/api/files/{founder.StudentFile}")).StatusCode);
    }

    [Fact]
    public async Task Agent_papers_stay_in_their_market()
    {
        var arab = await MarketAsync(AgentPortfolio.Arab);
        var iranian = await MarketAsync(AgentPortfolio.Iranian);
        var founder = await MarketAsync(AgentPortfolio.Founder);
        var manager = await factory.NewUserAsync("Staff", position: "ArabMarketManager");

        Assert.Equal(HttpStatusCode.OK, (await manager.GetAsync($"/api/documents/agent/{arab.AgentPaperId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await manager.GetAsync($"/api/documents/agent/{iranian.AgentPaperId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await manager.GetAsync($"/api/documents/agent/{founder.AgentPaperId}")).StatusCode);

        var list = await manager.GetFromJsonAsync<DocumentPage>("/api/documents?category=Agent", Json);
        var shown = list!.Items.Select(i => i.Id).ToList();
        Assert.DoesNotContain(iranian.AgentPaperId, shown);
        Assert.DoesNotContain(founder.AgentPaperId, shown);

        var parties = (await manager.GetFromJsonAsync<List<PartyOption>>("/api/documents/parties?category=Agent", Json))!
            .Select(p => p.Id).ToList();
        Assert.Contains(arab.AgentId, parties);
        Assert.DoesNotContain(iranian.AgentId, parties);
        Assert.DoesNotContain(founder.AgentId, parties);
    }

    [Fact]
    public async Task Registrations_and_installments_are_changed_only_by_those_allowed()
    {
        var market = await MarketAsync(AgentPortfolio.Arab);
        var hospitality = await factory.NewUserAsync("Staff", position: "Hospitality");
        var enrollment = new { universityId = Guid.NewGuid(), enrolledOn = "2026-11-01", program = "x" };
        var installment = new { amount = 10m, currency = "USD", dueOn = "2027-01-01" };

        Assert.Equal(HttpStatusCode.Forbidden,
            (await hospitality.PostAsJsonAsync($"/api/students/{market.StudentId}/enrollments", enrollment)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await hospitality.PutAsJsonAsync($"/api/enrollments/{market.EnrollmentId}", enrollment)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await hospitality.DeleteAsync($"/api/enrollments/{market.EnrollmentId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await hospitality.PostAsJsonAsync($"/api/enrollments/{market.EnrollmentId}/installments", installment)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await hospitality.PutAsJsonAsync($"/api/installments/{market.InstallmentId}", installment)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await hospitality.DeleteAsync($"/api/installments/{market.InstallmentId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await hospitality.PostAsync($"/api/installments/{market.InstallmentId}/payment", new MultipartFormDataContent())).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await hospitality.DeleteAsync($"/api/students/{market.StudentId}")).StatusCode);

        // The market manager runs the installment plan, but changing the registration itself is the deputy's (R01-04).
        var manager = await factory.NewUserAsync("Staff", position: "ArabMarketManager");
        Assert.Equal(HttpStatusCode.Created,
            (await manager.PostAsJsonAsync($"/api/enrollments/{market.EnrollmentId}/installments", installment)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.PutAsJsonAsync($"/api/enrollments/{market.EnrollmentId}", enrollment)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.DeleteAsync($"/api/enrollments/{market.EnrollmentId}")).StatusCode);
    }

    [Fact]
    public async Task A_registration_made_from_an_application_is_cancelled_on_the_application()
    {
        var market = await MarketAsync(AgentPortfolio.Arab);
        var ceo = await factory.AdminAsync();

        var response = await ceo.DeleteAsync($"/api/enrollments/{market.RegisteredEnrollmentId}");
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("from_application", await response.Content.ReadAsStringAsync());

        var profile = await ceo.GetFromJsonAsync<StudentProfile>($"/api/students/{market.StudentId}", Json);
        Assert.False(profile!.Enrollments.Single(e => e.Id == market.RegisteredEnrollmentId).CanDelete);
    }

    [Fact]
    public async Task Only_those_who_add_agents_change_or_suspend_them()
    {
        var market = await MarketAsync(AgentPortfolio.Arab);
        var marketing = await factory.NewUserAsync("Staff", position: "Marketing");

        Assert.Equal(HttpStatusCode.Forbidden,
            (await marketing.PutAsJsonAsync($"/api/agents/{market.AgentId}", new { fullName = "x", country = "Turkey" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await marketing.PostAsync($"/api/agents/{market.AgentId}/suspend", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await marketing.PostAsync($"/api/agents/{market.AgentId}/activate", null)).StatusCode);

        var manager = await factory.NewUserAsync("Staff", position: "ArabMarketManager");
        Assert.True((await manager.PostAsync($"/api/agents/{market.AgentId}/suspend", null)).IsSuccessStatusCode);
        Assert.True((await manager.PostAsync($"/api/agents/{market.AgentId}/activate", null)).IsSuccessStatusCode);
    }
}
