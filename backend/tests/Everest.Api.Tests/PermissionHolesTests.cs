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
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Everest.Api.Tests;

/// <summary>
/// Doors that were open to the wrong people: files, agent papers, registrations, installments, agents, receipts,
/// student records, logos and the fees catalog (R01-04, R03-01, R03-02, R03-03, R11-02). Each test signs in with a
/// position that must be refused.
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
    private sealed record Book(
        Guid AgentId, Guid StudentId, Guid StudentFile, Guid ApplicationFile, Guid AgentPaperId, Guid AgentPaperFile,
        Guid ReceiptFile, Guid EnrollmentId, Guid InstallmentId, Guid RegisteredEnrollmentId, Guid ReceiptId);

    private Task<Book> MarketAsync(Guid marketId) =>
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
            agent.MoveTo(await db.Markets.SingleAsync(m => m.Id == marketId));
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
            return new Book(agent.Id, student.Id, studentFile.FileId, letter.FileId, paper.Id, paper.FileId,
                receipt.FileId, enrollment.Id, installment.Id, registered.Id, receipt.Id);
        });

    [Fact]
    public async Task A_market_manager_opens_only_their_own_markets_files()
    {
        var arab = await MarketAsync(Market.ArabId);
        var iranian = await MarketAsync(Market.IranianId);
        var founder = await MarketAsync(Market.FounderId);
        var manager = await factory.NewUserAsync("Staff", position: "MarketManager");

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

        // The CEO sees every market.
        var ceo = await factory.AdminAsync();
        Assert.Equal(HttpStatusCode.OK, (await ceo.GetAsync($"/api/files/{founder.StudentFile}")).StatusCode);
    }

    [Fact]
    public async Task Agent_papers_stay_in_their_market()
    {
        var arab = await MarketAsync(Market.ArabId);
        var iranian = await MarketAsync(Market.IranianId);
        var founder = await MarketAsync(Market.FounderId);
        var manager = await factory.NewUserAsync("Staff", position: "MarketManager");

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
        var market = await MarketAsync(Market.ArabId);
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
        var manager = await factory.NewUserAsync("Staff", position: "MarketManager");
        Assert.Equal(HttpStatusCode.Created,
            (await manager.PostAsJsonAsync($"/api/enrollments/{market.EnrollmentId}/installments", installment)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.PutAsJsonAsync($"/api/enrollments/{market.EnrollmentId}", enrollment)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.DeleteAsync($"/api/enrollments/{market.EnrollmentId}")).StatusCode);
    }

    [Fact]
    public async Task A_registration_made_from_an_application_is_cancelled_on_the_application()
    {
        var market = await MarketAsync(Market.ArabId);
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
        var market = await MarketAsync(Market.ArabId);
        var marketing = await factory.NewUserAsync("Staff", position: "Marketing");

        Assert.Equal(HttpStatusCode.Forbidden,
            (await marketing.PutAsJsonAsync($"/api/agents/{market.AgentId}", new { fullName = "x", country = "Turkey" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await marketing.PostAsync($"/api/agents/{market.AgentId}/suspend", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await marketing.PostAsync($"/api/agents/{market.AgentId}/activate", null)).StatusCode);

        var manager = await factory.NewUserAsync("Staff", position: "MarketManager");
        Assert.True((await manager.PostAsync($"/api/agents/{market.AgentId}/suspend", null)).IsSuccessStatusCode);
        Assert.True((await manager.PostAsync($"/api/agents/{market.AgentId}/activate", null)).IsSuccessStatusCode);
    }

    private static MultipartFormDataContent Paper(params (string Name, string Value)[] fields)
    {
        var form = new MultipartFormDataContent();
        foreach (var (name, value) in fields)
        {
            form.Add(new StringContent(value), name);
        }

        var file = new ByteArrayContent(Pdf);
        file.Headers.ContentType = new("application/pdf");
        form.Add(file, "file", "paper.pdf");
        return form;
    }

    /// <summary><paramref name="passport"/>: the one the file was opened with, which a new file needs (R01-01).</summary>
    private static object Details(Guid? agentId, string? phone = null, string? passport = null) => new
    {
        firstName = "طالب", lastName = "معدّل", nationality = (string?)null, passportNumber = passport,
        passportCountry = passport is null ? null : "SY", phone, email = (string?)null, agentId,
    };

    private static async Task<string?> CodeAsync(HttpResponseMessage response)
    {
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.TryGetProperty("code", out var code) ? code.GetString() : null;
    }

    private Task<Guid?> AgentOfAsync(Guid studentId) =>
        factory.WithDbAsync(db => db.Students.Where(s => s.Id == studentId).Select(s => s.AgentId).SingleAsync());

    [Fact]
    public async Task A_receipt_is_confirmed_or_rejected_only_by_those_who_record_payments()
    {
        var market = await MarketAsync(Market.ArabId);
        var hospitality = await factory.NewUserAsync("Staff", position: "Hospitality");

        // They see the student, so the receipt isn't hidden from them: it is the decision that isn't theirs.
        Assert.Equal(HttpStatusCode.OK, (await hospitality.GetAsync($"/api/students/{market.StudentId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await hospitality.PostAsync($"/api/receipts/{market.ReceiptId}/confirm", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await hospitality.PostAsJsonAsync($"/api/receipts/{market.ReceiptId}/reject", new { reason = "غير واضح" })).StatusCode);
        Assert.Equal(ReceiptStatus.Pending, await factory.WithDbAsync(db =>
            db.PaymentReceipts.Where(r => r.Id == market.ReceiptId).Select(r => r.Status).SingleAsync()));

        // Nor is it counted as theirs to review: on the home page, in the menu, on the students page.
        async Task<(int Home, bool Reminded, int Menu, int Students)> WaitingAsync(HttpClient client)
        {
            var home = (await client.GetFromJsonAsync<Everest.Api.Dashboard.DashboardResponse>("/api/dashboard", Json))!;
            return (home.Decisions.ReceiptsToReview,
                home.Reminders.Any(r => r.Kind == Everest.Api.Dashboard.ReminderKind.ReceiptToReview),
                (await client.GetFromJsonAsync<Everest.Api.Search.NavCounts>("/api/nav/counts", Json))!.ReceiptsToReview,
                (await client.GetFromJsonAsync<StudentsSummary>("/api/students/summary", Json))!.ReceiptsToReview);
        }

        Assert.Equal((0, false, 0, 0), await WaitingAsync(hospitality));

        // Whoever records a payment on an installment reviews the receipt an agent sent for it.
        var officer = await factory.NewUserAsync("Staff", position: "AdmissionsOfficer");
        var waiting = await WaitingAsync(officer);
        Assert.True(waiting is { Home: > 0, Menu: > 0, Students: > 0 }, $"{waiting}");
        Assert.Equal(HttpStatusCode.OK, (await officer.PostAsync($"/api/receipts/{market.ReceiptId}/confirm", null)).StatusCode);
    }

    [Fact]
    public async Task A_students_details_are_changed_only_by_those_allowed()
    {
        var market = await MarketAsync(Market.ArabId);
        var url = $"/api/students/{market.StudentId}";
        Task<string?> PhoneAsync() => factory.WithDbAsync(db => db.Students.Where(s => s.Id == market.StudentId).Select(s => s.Phone).SingleAsync());
        async Task<bool> MayEditAsync(HttpClient client)
        {
            using var profile = JsonDocument.Parse(await client.GetStringAsync(url));
            return profile.RootElement.GetProperty("canEdit").GetBoolean();
        }

        // Marketing sees the student through their markets, and that is all.
        var marketing = await factory.NewUserAsync("Staff", position: "Marketing");
        Assert.False(await MayEditAsync(marketing));
        var refused = await marketing.PutAsJsonAsync(url, Details(market.AgentId, "+90 111"));
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal("student_edit_not_allowed", await CodeAsync(refused));
        Assert.Null(await PhoneAsync());
        // Nor do they open a file for a new student.
        var unopened = await marketing.PostAsJsonAsync("/api/students", Details(market.AgentId));
        Assert.Equal(HttpStatusCode.Forbidden, unopened.StatusCode);
        Assert.Equal("student_create_not_allowed", await CodeAsync(unopened));

        // Admissions correct the file.
        var officer = await factory.NewUserAsync("Staff", position: "AdmissionsOfficer");
        Assert.True(await MayEditAsync(officer));
        Assert.Equal(HttpStatusCode.OK, (await officer.PutAsJsonAsync(url, Details(market.AgentId, "+90 222"))).StatusCode);
        Assert.Equal("+90 222", await PhoneAsync());

        // So does the employee responsible for the student, whatever their position.
        var followUp = await factory.NewUserAsync("Staff", position: "FollowUpOfficer", markets: []);
        Assert.Equal(HttpStatusCode.NotFound, (await followUp.GetAsync(url)).StatusCode);
        await factory.MakeResponsibleAsync(followUp, market.StudentId);
        Assert.True(await MayEditAsync(followUp));
        Assert.Equal(HttpStatusCode.OK, (await followUp.PutAsJsonAsync(url, Details(market.AgentId, "+90 333"))).StatusCode);
        Assert.Equal("+90 333", await PhoneAsync());

        // A sales consultant opens the file of a student who came to them, directly or through an agent, and it is
        // theirs to change. Another student of a market they work with is one they see and leave as it is.
        var consultant = await factory.NewUserAsync("Staff", position: "SalesConsultant", markets: [Market.ArabId]);
        foreach (var agentId in new Guid?[] { null, market.AgentId })
        {
            var passport = TestPapers.NewPassport();
            var opened = await consultant.PostAsJsonAsync("/api/students", Details(agentId, passport: passport));
            Assert.Equal(HttpStatusCode.Created, opened.StatusCode);
            using var own = JsonDocument.Parse(await opened.Content.ReadAsStringAsync());
            Assert.True(own.RootElement.GetProperty("canEdit").GetBoolean());
            Assert.Equal(HttpStatusCode.OK, (await consultant.PutAsJsonAsync(
                $"/api/students/{own.RootElement.GetProperty("id").GetGuid()}", Details(agentId, "+90 444", passport))).StatusCode);
        }

        Assert.False(await MayEditAsync(consultant));
        Assert.Equal(HttpStatusCode.Forbidden, (await consultant.PutAsJsonAsync(url, Details(market.AgentId, "+90 555"))).StatusCode);
        Assert.Equal("+90 333", await PhoneAsync());
    }

    [Fact]
    public async Task Once_a_student_has_applied_only_the_deputy_or_the_ceo_move_them_to_another_agent()
    {
        var market = await MarketAsync(Market.ArabId);
        var other = await MarketAsync(Market.ArabId);
        var url = $"/api/students/{market.StudentId}";

        // The market manager changes the file and runs both agents, but whose student this is was settled by the
        // first papers sent (R03-03): after that it is the deputy's or the CEO's decision.
        var manager = await factory.NewUserAsync("Staff", position: "MarketManager");
        using (var profile = JsonDocument.Parse(await manager.GetStringAsync(url)))
        {
            Assert.True(profile.RootElement.GetProperty("canEdit").GetBoolean());
            Assert.False(profile.RootElement.GetProperty("canMoveAgent").GetBoolean());
        }

        foreach (var agentId in new Guid?[] { other.AgentId, null })
        {
            var refused = await manager.PutAsJsonAsync(url, Details(agentId));
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
            Assert.Equal("agent_move_needs_management", await CodeAsync(refused));
        }

        Assert.Equal(market.AgentId, await AgentOfAsync(market.StudentId));

        // A student who hasn't applied anywhere yet: picking the right agent is a correction.
        var freshPassport = TestPapers.NewPassport();
        var created = await manager.PostAsJsonAsync("/api/students", Details(market.AgentId, passport: freshPassport));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var fresh = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        Assert.True(fresh.RootElement.GetProperty("canMoveAgent").GetBoolean());
        var freshId = fresh.RootElement.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await manager.PutAsJsonAsync($"/api/students/{freshId}", Details(other.AgentId, passport: freshPassport))).StatusCode);
        Assert.Equal(other.AgentId, await AgentOfAsync(freshId));

        var deputy = await factory.NewUserAsync("Admin", position: "Deputy");
        Assert.Equal(HttpStatusCode.OK, (await deputy.PutAsJsonAsync(url, Details(other.AgentId))).StatusCode);
        Assert.Equal(other.AgentId, await AgentOfAsync(market.StudentId));
    }

    [Fact]
    public async Task An_agents_papers_are_added_by_those_who_manage_agents_in_their_own_market()
    {
        var arab = await MarketAsync(Market.ArabId);
        var iranian = await MarketAsync(Market.IranianId);
        MultipartFormDataContent Contract(Guid agentId) => Paper(
            ("category", "Agent"), ("agentDocumentType", "AgencyContract"), ("title", "عقد 2027"), ("partyId", agentId.ToString()),
            ("startsOn", "2027-01-01"), ("endsOn", "2027-12-31"));
        Task<DateOnly?> ContractEndAsync(Guid agentId) =>
            factory.WithDbAsync(db => db.Agents.Where(a => a.Id == agentId).Select(a => a.ContractEndsOn).SingleAsync());

        // Marketing works with every market here, and still files nothing on an agent: not from the documents page
        // and not from the agent's own page.
        var marketing = await factory.NewUserAsync("Staff", position: "Marketing");
        Assert.Equal(HttpStatusCode.Forbidden, (await marketing.PostAsync("/api/documents", Contract(arab.AgentId))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await marketing.PostAsync($"/api/agents/{arab.AgentId}/documents",
            Paper(("type", "Other"), ("title", "ورقة")))).StatusCode);
        Assert.Null(await ContractEndAsync(arab.AgentId));
        // They read the paper, and are told it isn't theirs to renew.
        Assert.False((await marketing.GetFromJsonAsync<DocumentDetails>($"/api/documents/agent/{arab.AgentPaperId}", Json))!.CanEdit);

        // A market manager files for their own market's agents; another market's agent is one they can't pick.
        var manager = await factory.NewUserAsync("Staff", position: "MarketManager");
        var elsewhere = await manager.PostAsync("/api/documents", Contract(iranian.AgentId));
        Assert.Equal(HttpStatusCode.BadRequest, elsewhere.StatusCode);
        Assert.Contains("partyId", await elsewhere.Content.ReadAsStringAsync());
        Assert.Null(await ContractEndAsync(iranian.AgentId));

        Assert.Equal(HttpStatusCode.Created, (await manager.PostAsync("/api/documents", Contract(arab.AgentId))).StatusCode);
        Assert.Equal(new DateOnly(2027, 12, 31), await ContractEndAsync(arab.AgentId));
        Assert.Equal(HttpStatusCode.Created, (await manager.PostAsync($"/api/agents/{arab.AgentId}/documents",
            Paper(("type", "Other"), ("title", "ورقة")))).StatusCode);
        Assert.True((await manager.GetFromJsonAsync<DocumentDetails>($"/api/documents/agent/{arab.AgentPaperId}", Json))!.CanEdit);
    }

    [Fact]
    public async Task Logos_are_changed_only_by_those_who_manage_the_agent_or_keep_the_catalog()
    {
        var arab = await MarketAsync(Market.ArabId);
        var iranian = await MarketAsync(Market.IranianId);
        var universityId = await ProgramsTests.UniversityAsync(await factory.AdminAsync());
        var agentLogo = $"/api/agents/{arab.AgentId}/logo";
        var universityLogo = $"/api/universities/{universityId}/logo";

        var marketing = await factory.NewUserAsync("Staff", position: "Marketing");
        foreach (var url in new[] { agentLogo, universityLogo })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await marketing.PutAsync(url, LogoTests.Image(LogoTests.Png))).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await marketing.DeleteAsync(url)).StatusCode);
        }

        // The market manager: their own agents' logos, not another market's, and not the catalog's.
        var manager = await factory.NewUserAsync("Staff", position: "MarketManager");
        Assert.Equal(HttpStatusCode.NoContent, (await manager.PutAsync(agentLogo, LogoTests.Image(LogoTests.Png))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await manager.PutAsync($"/api/agents/{iranian.AgentId}/logo", LogoTests.Image(LogoTests.Png))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await manager.DeleteAsync($"/api/agents/{iranian.AgentId}/logo")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.PutAsync(universityLogo, LogoTests.Image(LogoTests.Png))).StatusCode);

        var relations = await factory.NewUserAsync("Staff", position: "UniversityRelationsManager");
        Assert.Equal(HttpStatusCode.NoContent, (await relations.PutAsync(universityLogo, LogoTests.Image(LogoTests.Png))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await relations.DeleteAsync(universityLogo)).StatusCode);
    }

    [Fact]
    public async Task The_fees_catalog_is_kept_only_by_those_allowed()
    {
        var ceo = await factory.AdminAsync();
        var universityId = await ProgramsTests.UniversityAsync(ceo);
        var program = await ProgramsTests.CreateAsync(ceo, ProgramsTests.Body(universityId));
        var university = new { name = $"Uni {Guid.NewGuid():N}", country = "Turkey", city = "Istanbul", protectionDays = 1 };

        var hospitality = await factory.NewUserAsync("Staff", position: "Hospitality");
        Assert.Equal(HttpStatusCode.Forbidden,
            (await hospitality.PostAsJsonAsync("/api/programs", ProgramsTests.Body(universityId, name: "Law"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await hospitality.PutAsJsonAsync($"/api/programs/{program.Id}", ProgramsTests.Body(universityId, annualFee: 1))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await hospitality.DeleteAsync($"/api/programs/{program.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await hospitality.PostAsync("/api/programs/import/preview", Paper())).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await hospitality.PostAsync("/api/programs/import", Paper())).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await hospitality.GetAsync("/api/programs/template.xlsx")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await hospitality.PostAsJsonAsync("/api/universities", university)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await hospitality.PutAsJsonAsync($"/api/universities/{universityId}", university)).StatusCode);

        // Reading the catalog stays open to every employee.
        Assert.Equal(HttpStatusCode.OK, (await hospitality.GetAsync("/api/programs")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await hospitality.GetAsync("/api/universities")).StatusCode);
        Assert.Equal(6500m, await factory.WithDbAsync(db => db.Programs.Where(p => p.Id == program.Id).Select(p => p.Fees.AnnualFee).SingleAsync()));

        var relations = await factory.NewUserAsync("Staff", position: "UniversityRelationsManager");
        Assert.Equal(HttpStatusCode.Created, (await relations.PostAsJsonAsync("/api/universities", university)).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await relations.PutAsJsonAsync($"/api/programs/{program.Id}", ProgramsTests.Body(universityId, annualFee: 7000))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await relations.GetAsync("/api/programs/template.xlsx")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await relations.DeleteAsync($"/api/programs/{program.Id}")).StatusCode);
    }
}
