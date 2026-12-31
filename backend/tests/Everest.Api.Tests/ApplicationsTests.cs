using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Everest.Api.Applications;
using Everest.Api.Programs;
using Everest.Api.Students;
using Everest.Domain.Applications;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Tests;

/// <summary>Students' passports and codes, and applications through their stages (owner spec R01-01 … R01-04).</summary>
[Collection(ApiCollection.Name)]
public class ApplicationsTests(ApiFactory factory)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private static readonly byte[] Pdf = "%PDF-1.4 letter"u8.ToArray();

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        Assert.True(expected == response.StatusCode, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
    }

    private static async Task<JsonElement> ProblemAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        Assert.Equal(expected, response.StatusCode);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone();
    }

    private static string Passport() => "N" + Random.Shared.NextInt64(10_000_000, 99_999_999);

    private static object StudentBody(string? passport = null, string? country = "SY", Guid? agentId = null, string lastName = "الحسن") => new
    {
        firstName = "ريم",
        lastName,
        nationality = "سوريا",
        passportNumber = passport,
        passportCountry = passport is null ? null : country,
        phone = (string?)null,
        email = (string?)null,
        agentId,
        birthDate = new DateOnly(2005, 3, 1),
    };

    private static MultipartFormDataContent FileForm(params (string Name, string Value)[] fields)
    {
        var form = new MultipartFormDataContent();
        foreach (var (name, value) in fields)
        {
            form.Add(new StringContent(value), name);
        }

        var content = new ByteArrayContent(Pdf);
        content.Headers.ContentType = new("application/pdf");
        form.Add(content, "file", "letter.pdf");
        return form;
    }

    private static MultipartFormDataContent Fields(params (string Name, string Value)[] fields)
    {
        var form = new MultipartFormDataContent();
        foreach (var (name, value) in fields)
        {
            form.Add(new StringContent(value), name);
        }

        return form;
    }

    /// <summary>A program in the catalog, put there by someone who keeps it.</summary>
    private async Task<ProgramRow> ProgramAsync()
    {
        var keeper = await factory.AdminAsync();
        var universityId = await ProgramsTests.UniversityAsync(keeper);
        return await ProgramsTests.CreateAsync(keeper, ProgramsTests.Body(universityId, annualFee: 5000));
    }

    private static async Task<Guid> AgentAsync(HttpClient staff)
    {
        var created = await staff.PostAsJsonAsync("/api/agents", new
        {
            marketId = Everest.Domain.Agents.Market.ArabId,
            fullName = $"وكيل {Guid.NewGuid():N}"[..12],
            country = "Turkey",
            city = "Istanbul",
            phone = "+90 500 000 00 00",
            email = (string?)null,
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        return JsonDocument.Parse(await created.Content.ReadAsStringAsync()).RootElement.GetProperty("id").GetGuid();
    }

    private static Task<HttpResponseMessage> ApplyAsync(HttpClient client, string url, Guid programId) =>
        client.PostAsJsonAsync(url, new { programId, intakeYear = 2027, intakeTerm = "Fall" });

    private Task<HttpClient> AdmissionsAsync() => factory.NewUserAsync("Staff", position: "AdmissionsOfficer");

    [Fact]
    public async Task Same_passport_from_same_country_is_one_student_and_owner_is_shown_only_to_those_allowed()
    {
        var manager = await factory.NewAgentsStaffAsync();
        // Sales open students' files without being told whose a student is, or changing a passport on file.
        var consultant = await factory.NewUserAsync("Staff", position: "SalesConsultant");
        var agentId = await AgentAsync(manager);
        var passport = Passport();

        var first = await ReadAsync<StudentProfile>(
            await manager.PostAsJsonAsync("/api/students", StudentBody(passport, agentId: agentId)), HttpStatusCode.Created);
        Assert.StartsWith("EVR-", first.Code);
        Assert.Equal("SY", first.PassportCountry);

        // Lower case, spaces and dashes: still the same passport.
        var messy = passport.ToLowerInvariant().Insert(3, " - ");
        var seenByManager = await ProblemAsync(
            await manager.PostAsJsonAsync("/api/students", StudentBody(messy, "sy")), HttpStatusCode.Conflict);
        Assert.Equal("duplicate_passport", seenByManager.GetProperty("code").GetString());
        Assert.Equal(first.Code, seenByManager.GetProperty("studentCode").GetString());
        Assert.True(seenByManager.TryGetProperty("owner", out var owner));
        Assert.Equal(first.Agent!.Name, owner.GetString());

        var seenByConsultant = await ProblemAsync(
            await consultant.PostAsJsonAsync("/api/students", StudentBody(passport)), HttpStatusCode.Conflict);
        Assert.Equal(first.Code, seenByConsultant.GetProperty("studentCode").GetString());
        Assert.False(seenByConsultant.TryGetProperty("owner", out _));

        // The same number from another country is another passport.
        await ReadAsync<StudentProfile>(
            await manager.PostAsJsonAsync("/api/students", StudentBody(passport, "IR")), HttpStatusCode.Created);

        // An agent learns only that the student is already registered.
        var agentUser = await factory.NewUserAsync("Agent", agentId);
        var seenByAgent = await ProblemAsync(
            await agentUser.PostAsJsonAsync("/api/portal/students", StudentBody(passport)), HttpStatusCode.Conflict);
        Assert.Equal("duplicate_passport", seenByAgent.GetProperty("code").GetString());
        Assert.False(seenByAgent.TryGetProperty("studentId", out _));
        Assert.False(seenByAgent.TryGetProperty("owner", out _));

        // A passport needs its issuing country.
        Assert.Equal(HttpStatusCode.BadRequest,
            (await manager.PostAsJsonAsync("/api/students", StudentBody(Passport(), country: null))).StatusCode);
    }

    [Fact]
    public async Task A_file_is_not_opened_without_the_passport_so_a_refused_duplicate_cant_come_back_without_it()
    {
        var manager = await factory.NewAgentsStaffAsync();
        var consultant = await factory.NewUserAsync("Staff", position: "SalesConsultant");
        var owner = await factory.NewUserAsync("Agent", await AgentAsync(manager));
        var otherAgentId = await AgentAsync(manager);
        var other = await factory.NewUserAsync("Agent", otherAgentId);
        var passport = "Kx" + Random.Shared.NextInt64(1_000_000, 9_999_999);
        await ReadAsync<PortalStudentProfile>(
            await owner.PostAsJsonAsync("/api/portal/students", StudentBody(passport)), HttpStatusCode.Created);

        // The same passport in another letter case, with spaces and dashes, is the same student (R01-01).
        foreach (var again in new[] { StudentBody(passport.ToLowerInvariant().Insert(3, " - "), "sy"), StudentBody(passport.ToUpperInvariant()) })
        {
            var seen = await ProblemAsync(await other.PostAsJsonAsync("/api/portal/students", again), HttpStatusCode.Conflict);
            Assert.Equal("duplicate_passport", seen.GetProperty("code").GetString());
        }

        // Refused as a duplicate, the other agent can't send the same student again without the number or its country,
        // and neither can an employee who opens files.
        static object Without(string? number, string? country) =>
            new { firstName = "ريم", lastName = "الحسن", passportNumber = number, passportCountry = country };
        foreach (var (number, country, field) in new (string?, string?, string)[]
                 {
                     (null, "SY", "passportNumber"), ("   ", "SY", "passportNumber"), (passport, null, "passportCountry"), (passport, " ", "passportCountry"),
                 })
        {
            foreach (var (client, url) in new[] { (other, "/api/portal/students"), (consultant, "/api/students") })
            {
                var refused = await client.PostAsJsonAsync(url, Without(number, country));
                Assert.True(refused.StatusCode == HttpStatusCode.BadRequest, $"{url} without {field}: {refused.StatusCode}");
                var errors = (await ProblemAsync(refused, HttpStatusCode.BadRequest)).GetProperty("errors").EnumerateObject().Select(e => e.Name);
                Assert.Contains(errors, e => string.Equals(e, field, StringComparison.OrdinalIgnoreCase));
            }
        }

        Assert.Empty(await ReadAsync<List<PortalStudentRow>>(await other.GetAsync("/api/portal/students")));

        // A file that came without a passport (an old record): its agent doesn't save it without one either, while
        // staff still correct such a file, and the agent then completes it.
        var oldId = await factory.WithDbAsync(async db =>
        {
            var old = new Everest.Domain.Students.Student("سامر", "قديم", await db.Agents.SingleAsync(a => a.Id == otherAgentId));
            db.Students.Add(old);
            await db.SaveChangesAsync();
            return old.Id;
        });
        Assert.Equal(HttpStatusCode.BadRequest, (await other.PutAsJsonAsync($"/api/portal/students/{oldId}", Without(null, null))).StatusCode);
        await ReadAsync<StudentProfile>(await manager.PutAsJsonAsync(
            $"/api/students/{oldId}", new { firstName = "سامر", lastName = "القديم", agentId = otherAgentId }));
        var completed = await ReadAsync<PortalStudentProfile>(
            await other.PutAsJsonAsync($"/api/portal/students/{oldId}", StudentBody(Passport())));
        Assert.NotNull(completed.PassportNumber);
    }

    [Fact]
    public async Task Changing_a_passport_on_file_is_for_admissions_and_the_old_one_stays_in_the_log()
    {
        // Sales open students' files without being told whose a student is, or changing a passport on file.
        var consultant = await factory.NewUserAsync("Staff", position: "SalesConsultant");
        var admissions = await AdmissionsAsync();
        var admin = await factory.AdminAsync();
        var student = await ReadAsync<StudentProfile>(
            await consultant.PostAsJsonAsync("/api/students", StudentBody(Passport())), HttpStatusCode.Created);
        Assert.False(student.CanChangePassport);

        var newPassport = Passport();
        var refused = await ProblemAsync(
            await consultant.PutAsJsonAsync($"/api/students/{student.Id}", StudentBody(newPassport)), HttpStatusCode.Forbidden);
        Assert.Equal("passport_change_needs_review", refused.GetProperty("code").GetString());

        // Other details still change without touching the passport.
        await ReadAsync<StudentProfile>(await consultant.PutAsJsonAsync(
            $"/api/students/{student.Id}", StudentBody(student.PassportNumber, lastName: "الحسن الجديدة")));

        var changed = await ReadAsync<StudentProfile>(
            await admissions.PutAsJsonAsync($"/api/students/{student.Id}", StudentBody(newPassport)));
        Assert.Equal(newPassport, changed.PassportNumber);

        using var log = JsonDocument.Parse(await admin.GetStringAsync($"/api/audit?entityType=Student&entityId={student.Id}&action=update"));
        var details = log.RootElement.GetProperty("items").EnumerateArray()
            .Select(i => i.GetProperty("details"))
            .First(d => d.TryGetProperty("PassportNumber", out _));
        Assert.Equal(student.PassportNumber, details.GetProperty("PassportNumber")[0].GetString());
        Assert.Equal(newPassport, details.GetProperty("PassportNumber")[1].GetString());
    }

    [Fact]
    public async Task One_student_with_five_applications_and_two_registrations()
    {
        var admissions = await AdmissionsAsync();
        var student = await ReadAsync<StudentProfile>(
            await admissions.PostAsJsonAsync("/api/students", StudentBody(Passport())), HttpStatusCode.Created);
        var programs = new List<ProgramRow>();
        for (var i = 0; i < 5; i++)
        {
            programs.Add(await ProgramAsync());
        }

        await TestPapers.UploadAsync(admissions, $"/api/students/{student.Id}");
        var applications = new List<ApplicationDetail>();
        foreach (var program in programs)
        {
            applications.Add(await ReadAsync<ApplicationDetail>(
                await ApplyAsync(admissions, $"/api/students/{student.Id}/applications", program.Id), HttpStatusCode.Created));
        }

        var first = applications[0].Application;
        Assert.Equal($"{student.Code}-1", first.Code);
        Assert.Equal(student.Code, first.StudentCode);
        Assert.Equal(5000m, first.Fee.Amount);
        Assert.Equal(ApplicationStage.Submitted, first.Stage);

        // Only one open application per university.
        var again = await ProblemAsync(
            await ApplyAsync(admissions, $"/api/students/{student.Id}/applications", programs[0].Id), HttpStatusCode.Conflict);
        Assert.Equal("open_application_exists", again.GetProperty("code").GetString());

        foreach (var application in applications.Take(2))
        {
            var id = application.Application.Id;
            await ReadAsync<ApplicationDetail>(await admissions.PostAsync(
                $"/api/applications/{id}/stage", FileForm(("stage", "PreliminaryAcceptance"), ("offerExpiresOn", "2027-01-31"))));
            await ReadAsync<ApplicationDetail>(await admissions.PostAsync(
                $"/api/applications/{id}/stage", FileForm(("stage", "PaymentUnderReview"))));
            var registered = await ReadAsync<ApplicationDetail>(await admissions.PostAsync(
                $"/api/applications/{id}/stage", FileForm(("stage", "FinalAcceptance"))));
            Assert.NotNull(registered.EnrollmentId);
            Assert.Equal(new DateOnly(2027, 1, 31), registered.Application.OfferExpiresOn);
        }

        var profile = await ReadAsync<StudentProfile>(await admissions.GetAsync($"/api/students/{student.Id}"));
        Assert.Equal(5, profile.Applications.Count);
        Assert.Equal(2, profile.Enrollments.Count);

        // The registered university is free again for another program, and the student can't be deleted.
        Assert.Equal(HttpStatusCode.Created,
            (await ApplyAsync(admissions, $"/api/students/{student.Id}/applications", programs[0].Id)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admissions.DeleteAsync($"/api/students/{student.Id}")).StatusCode);
    }

    [Fact]
    public async Task Paying_before_the_letter_keeps_the_visa_status_and_cancelling_needs_a_reason()
    {
        var admissions = await AdmissionsAsync();
        var program = await ProgramAsync();
        var student = await ReadAsync<StudentProfile>(
            await admissions.PostAsJsonAsync("/api/students", StudentBody(Passport())), HttpStatusCode.Created);
        await TestPapers.UploadAsync(admissions, $"/api/students/{student.Id}");
        var id = (await ReadAsync<ApplicationDetail>(
            await ApplyAsync(admissions, $"/api/students/{student.Id}/applications", program.Id), HttpStatusCode.Created)).Application.Id;

        await ReadAsync<ApplicationDetail>(await admissions.PutAsJsonAsync($"/api/applications/{id}/visa", new { status = "Applied", note = "موعد السفارة 3/1" }));

        // A stage that needs a file refuses to move without it.
        Assert.Equal(HttpStatusCode.BadRequest,
            (await admissions.PostAsync($"/api/applications/{id}/stage", Fields(("stage", "PaymentUnderReview")))).StatusCode);
        // Missing papers needs a note saying what.
        Assert.Equal(HttpStatusCode.BadRequest,
            (await admissions.PostAsync($"/api/applications/{id}/stage", Fields(("stage", "MissingPapers")))).StatusCode);
        // Not a stage it can jump to.
        Assert.Equal(HttpStatusCode.Conflict,
            (await admissions.PostAsync($"/api/applications/{id}/stage", Fields(("stage", "Completed")))).StatusCode);

        var paid = await ReadAsync<ApplicationDetail>(await admissions.PostAsync(
            $"/api/applications/{id}/stage", FileForm(("stage", "PaymentUnderReview"))));
        Assert.Equal(ApplicationStage.PaymentUnderReview, paid.Application.Stage);
        Assert.Equal(VisaStatus.Applied, paid.Application.VisaStatus);
        Assert.Equal(2, paid.History.Count);
        Assert.Equal(ApplicationStage.Submitted, paid.History[1].From);
        Assert.Equal("Staff", paid.History[1].By);

        var noReason = await admissions.PostAsJsonAsync($"/api/applications/{id}/cancel", new { reason = " ", notes = "x" });
        Assert.Equal(HttpStatusCode.BadRequest, noReason.StatusCode);

        var cancelled = await ReadAsync<ApplicationDetail>(
            await admissions.PostAsJsonAsync($"/api/applications/{id}/cancel", new { reason = "الطالب غيّر رأيه", notes = "اتصال 12/1" }));
        Assert.Equal(ApplicationStage.Cancelled, cancelled.Application.Stage);
        Assert.Equal("الطالب غيّر رأيه", cancelled.CancelReason);
        Assert.Equal(VisaStatus.Applied, cancelled.Application.VisaStatus);
        Assert.False(cancelled.CanEdit);
    }

    [Fact]
    public async Task The_history_keeps_the_order_things_happened_in_when_two_steps_share_a_time()
    {
        var admissions = await AdmissionsAsync();
        var program = await ProgramAsync();
        var student = await ReadAsync<StudentProfile>(
            await admissions.PostAsJsonAsync("/api/students", StudentBody(Passport())), HttpStatusCode.Created);
        await TestPapers.UploadAsync(admissions, $"/api/students/{student.Id}");
        var applied = await ReadAsync<ApplicationDetail>(
            await ApplyAsync(admissions, $"/api/students/{student.Id}/applications", program.Id), HttpStatusCode.Created);
        var id = applied.Application.Id;
        await ReadAsync<ApplicationDetail>(await admissions.PostAsync(
            $"/api/applications/{id}/stage", Fields(("stage", "MissingPapers"), ("note", "كشف العلامات ناقص"))));

        // Both steps carry the same time here (the tests' clock stands still; two quick steps can do the same for
        // real), and a database hands rows back in no promised order: the first step is stored again, after the second.
        await factory.WithDbAsync(db => db.Database.ExecuteSqlAsync($"""
            WITH moved AS (
                DELETE FROM application_stage_changes
                WHERE id = (SELECT id FROM application_stage_changes WHERE application_id = {id} ORDER BY id LIMIT 1)
                RETURNING *)
            INSERT INTO application_stage_changes SELECT * FROM moved
            """));

        var detail = await ReadAsync<ApplicationDetail>(await admissions.GetAsync($"/api/applications/{id}"));
        Assert.Equal([ApplicationStage.Submitted, ApplicationStage.MissingPapers], detail.History.Select(h => h.To));
    }

    [Fact]
    public async Task Cancelling_needs_its_notes_and_the_manager_is_told_when_it_is_before_registration()
    {
        var admissions = await AdmissionsAsync();
        var manager = await factory.NewUserAsync("Staff", position: "AdmissionsManager");
        var marketing = await factory.NewUserAsync("Staff", position: "Marketing");
        var program = await ProgramAsync();
        var student = await ReadAsync<StudentProfile>(
            await admissions.PostAsJsonAsync("/api/students", StudentBody(Passport())), HttpStatusCode.Created);
        await TestPapers.UploadAsync(admissions, $"/api/students/{student.Id}");
        var applied = await ReadAsync<ApplicationDetail>(
            await ApplyAsync(admissions, $"/api/students/{student.Id}/applications", program.Id), HttpStatusCode.Created);
        var cancel = $"/api/applications/{applied.Application.Id}/cancel";

        // Marketing has no say in applications.
        Assert.False((await marketing.PostAsJsonAsync(cancel, new { reason = "x", notes = "y" })).IsSuccessStatusCode);
        // The reason alone isn't enough: what happened is written down too.
        foreach (var body in new object[] { new { reason = "الطالب غيّر رأيه" }, new { reason = "الطالب غيّر رأيه", notes = "  " } })
        {
            var refused = await admissions.PostAsJsonAsync(cancel, body);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Contains("notes", await refused.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
        }

        await ReadAsync<ApplicationDetail>(await admissions.PostAsJsonAsync(cancel, new { reason = "الطالب غيّر رأيه", notes = "اتصل وقال رح يدرس ببلده" }));
        using (var notes = JsonDocument.Parse(await manager.GetStringAsync("/api/notifications")))
        {
            var item = notes.RootElement.GetProperty("items").EnumerateArray()
                .Single(n => n.GetProperty("type").GetString() == "ApplicationCancelled");
            Assert.Equal(applied.Application.Code, item.GetProperty("data").GetProperty("code").GetString());
            Assert.Equal("الطالب غيّر رأيه", item.GetProperty("data").GetProperty("reason").GetString());
        }

        // Nobody outside admissions hears of it.
        Assert.DoesNotContain("ApplicationCancelled", await marketing.GetStringAsync("/api/notifications"));
    }

    [Fact]
    public async Task Before_registration_admissions_correct_it_and_the_manager_is_told_after_only_the_deputy()
    {
        var admissions = await AdmissionsAsync();
        var manager = await factory.NewUserAsync("Staff", position: "AdmissionsManager");
        var deputy = await factory.NewUserAsync("Admin", position: "Deputy");
        var employee = await factory.NewUserAsync("Staff", position: "Employee");
        var program = await ProgramAsync();
        var other = await ProgramAsync();
        var student = await ReadAsync<StudentProfile>(
            await admissions.PostAsJsonAsync("/api/students", StudentBody(Passport())), HttpStatusCode.Created);
        await TestPapers.UploadAsync(admissions, $"/api/students/{student.Id}");
        var id = (await ReadAsync<ApplicationDetail>(
            await ApplyAsync(admissions, $"/api/students/{student.Id}/applications", program.Id), HttpStatusCode.Created)).Application.Id;

        await factory.MakeResponsibleAsync(employee, student.Id);
        object Change(Guid programId, decimal fee = 4800) => new { programId, intakeYear = 2027, intakeTerm = "Spring", fee };

        Assert.Equal(HttpStatusCode.Forbidden, (await employee.PutAsJsonAsync($"/api/applications/{id}", Change(other.Id))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await employee.PostAsync($"/api/applications/{id}/stage", Fields(("stage", "MissingPapers"), ("note", "x")))).StatusCode);

        var moved = await ReadAsync<ApplicationDetail>(await admissions.PutAsJsonAsync($"/api/applications/{id}", Change(other.Id)));
        Assert.Equal(other.Id, moved.Application.Program.Id);
        Assert.Equal(IntakeTerm.Spring, moved.Application.IntakeTerm);

        using (var notes = JsonDocument.Parse(await manager.GetStringAsync("/api/notifications")))
        {
            var item = notes.RootElement.GetProperty("items").EnumerateArray()
                .First(n => n.GetProperty("type").GetString() == "ApplicationChanged");
            Assert.Equal(moved.Application.Code, item.GetProperty("data").GetProperty("code").GetString());
        }

        await admissions.PostAsync($"/api/applications/{id}/stage", FileForm(("stage", "PreliminaryAcceptance")));
        var registered = await ReadAsync<ApplicationDetail>(
            await admissions.PostAsync($"/api/applications/{id}/stage", FileForm(("stage", "FinalAcceptance"))));
        Assert.False(registered.CanEdit);

        var refused = await ProblemAsync(
            await admissions.PutAsJsonAsync($"/api/applications/{id}", Change(program.Id)), HttpStatusCode.Forbidden);
        Assert.Equal("deputy_only", refused.GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.Forbidden,
            (await admissions.PostAsJsonAsync($"/api/applications/{id}/cancel", new { reason = "خطأ", notes = "انفتح بالغلط" })).StatusCode);

        var corrected = await ReadAsync<ApplicationDetail>(await deputy.PutAsJsonAsync($"/api/applications/{id}", Change(program.Id, 4500)));
        Assert.Equal(4500m, corrected.Application.Fee.Amount);
        var profile = await ReadAsync<StudentProfile>(await deputy.GetAsync($"/api/students/{student.Id}"));
        Assert.Equal(program.University, profile.Enrollments.Single().University.Name);

        // There is no way to delete an application.
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await deputy.DeleteAsync($"/api/applications/{id}")).StatusCode);
    }

    [Fact]
    public async Task An_agent_takes_a_student_from_papers_to_student_certificate()
    {
        var manager = await factory.NewMarketManagerAsync();
        var admissions = await AdmissionsAsync();
        var agentId = await AgentAsync(manager);
        var agent = await factory.NewUserAsync("Agent", agentId);
        var otherAgent = await factory.NewUserAsync("Agent", await AgentAsync(manager));
        var program = await ProgramAsync();

        var student = await ReadAsync<PortalStudentProfile>(
            await agent.PostAsJsonAsync("/api/portal/students", StudentBody(Passport())), HttpStatusCode.Created);
        Assert.StartsWith("EVR-", student.Code);
        var passportScan = await ReadAsync<StudentFileRow>(
            await agent.PostAsync($"/api/portal/students/{student.Id}/files", FileForm(("kind", "Passport"))), HttpStatusCode.Created);
        Assert.True(passportScan.ByAgent);
        await TestPapers.UploadAsync(agent, $"/api/portal/students/{student.Id}", "NationalId", "Diploma", "Transcript");

        var applied = await ReadAsync<ApplicationDetail>(
            await ApplyAsync(agent, $"/api/portal/students/{student.Id}/applications", program.Id), HttpStatusCode.Created);
        var id = applied.Application.Id;
        Assert.Equal(agentId, applied.Application.Agent!.Id);

        using (var notes = JsonDocument.Parse(await admissions.GetStringAsync("/api/notifications")))
        {
            Assert.Contains(notes.RootElement.GetProperty("items").EnumerateArray(), n =>
                n.GetProperty("type").GetString() == "ApplicationSubmitted"
                && n.GetProperty("data").GetProperty("code").GetString() == applied.Application.Code);
        }

        // Another agent sees nothing of it.
        Assert.Equal(HttpStatusCode.NotFound, (await otherAgent.GetAsync($"/api/portal/applications/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await otherAgent.GetAsync($"/api/portal/students/{student.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await otherAgent.GetAsync($"/api/files/{passportScan.File.Id}")).StatusCode);

        await ReadAsync<ApplicationDetail>(await admissions.PostAsync(
            $"/api/applications/{id}/stage", Fields(("stage", "MissingPapers"), ("note", "كشف العلامات ناقص"))));
        using (var notes = JsonDocument.Parse(await agent.GetStringAsync("/api/notifications")))
        {
            var item = notes.RootElement.GetProperty("items")[0];
            Assert.Equal("ApplicationStageChanged", item.GetProperty("type").GetString());
            Assert.Equal("MissingPapers", item.GetProperty("data").GetProperty("stage").GetString());
        }

        var missing = await ReadAsync<ApplicationDetail>(await agent.GetAsync($"/api/portal/applications/{id}"));
        Assert.Equal("كشف العلامات ناقص", missing.Application.StageNote);
        Assert.Null(missing.History.Last().By); // Everest staff stay unnamed to agents.
        Assert.Empty(missing.NextStages);

        await agent.PostAsync($"/api/portal/students/{student.Id}/files", FileForm(("kind", "Transcript")));
        var resent = await ReadAsync<ApplicationDetail>(
            await agent.PostAsJsonAsync($"/api/portal/applications/{id}/resubmit", new { note = "رفعت الكشف" }));
        Assert.Equal(ApplicationStage.Submitted, resent.Application.Stage);

        var offer = await ReadAsync<ApplicationDetail>(await admissions.PostAsync(
            $"/api/applications/{id}/stage", FileForm(("stage", "PreliminaryAcceptance"))));
        var letter = offer.Files.Single(f => f.Kind == ApplicationFileKind.PreliminaryAcceptance);
        Assert.Equal(HttpStatusCode.OK, (await agent.GetAsync($"/api/files/{letter.File.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await otherAgent.GetAsync($"/api/files/{letter.File.Id}")).StatusCode);

        // The certificate comes only after final acceptance.
        Assert.Equal(HttpStatusCode.Conflict, (await agent.PostAsync($"/api/portal/applications/{id}/certificate", FileForm())).StatusCode);

        var receipt = await ReadAsync<ApplicationDetail>(await agent.PostAsync($"/api/portal/applications/{id}/receipt", FileForm()));
        Assert.Equal(ApplicationStage.PaymentUnderReview, receipt.Application.Stage);

        await ReadAsync<ApplicationDetail>(await admissions.PostAsync(
            $"/api/applications/{id}/stage", FileForm(("stage", "FinalAcceptance"))));
        // The agent's certificate goes on file; admissions check it and complete the application.
        var sent = await ReadAsync<ApplicationDetail>(await agent.PostAsync($"/api/portal/applications/{id}/certificate", FileForm()));
        Assert.Equal(ApplicationStage.FinalAcceptance, sent.Application.Stage);
        var done = await ReadAsync<ApplicationDetail>(await admissions.PostAsync($"/api/applications/{id}/stage", Fields(("stage", "Completed"))));
        Assert.Equal(ApplicationStage.Completed, done.Application.Stage);
        Assert.Contains(done.Files, f => f.Kind == ApplicationFileKind.StudentCertificate && f.ByAgent);
        Assert.Contains(done.Files, f => f.Kind == ApplicationFileKind.FinalAcceptance && !f.ByAgent);

        var queue = await ReadAsync<ApplicationsPage>(await admissions.GetAsync($"/api/applications?stage=Completed&search={applied.Application.Code}"));
        Assert.Equal(id, queue.Items.Single().Id);

        var mine = await ReadAsync<List<PortalStudentRow>>(await agent.GetAsync("/api/portal/students"));
        var row = mine.Single(s => s.Id == student.Id);
        Assert.Equal([ApplicationStage.Completed], row.Stages);

        // The student's file says which acceptances came out, each with its letter.
        var profile = await ReadAsync<PortalStudentProfile>(await agent.GetAsync($"/api/portal/students/{student.Id}"));
        var letters = profile.Applications.Single().Letters!;
        Assert.Equal([ApplicationFileKind.PreliminaryAcceptance, ApplicationFileKind.FinalAcceptance], letters.Select(l => l.Kind));
        Assert.Equal(HttpStatusCode.OK, (await agent.GetAsync($"/api/files/{letters[1].File.Id}")).StatusCode);
    }

    /// <summary>Admissions check what an agent sends (R01-02), and nothing becomes owed to the agent on their own word (R05-01).</summary>
    [Fact]
    public async Task An_agents_student_certificate_waits_for_admissions_and_makes_no_share_due()
    {
        var ceo = await factory.AdminAsync();
        var finance = await factory.NewUserAsync("Staff", position: "FinanceOfficer");
        var admissions = await AdmissionsAsync();
        var agentId = await AgentAsync(await factory.NewMarketManagerAsync());
        var agent = await factory.NewUserAsync("Agent", agentId);
        var universityId = await ProgramsTests.UniversityAsync(ceo);
        var partner = await PartnersTests.InForceAsync(ceo, new { kind = "University", universityId }, PartnersTests.Terms(15));
        var applied = await PartnersTests.ApplicationAsync(ceo, universityId, agentId: agentId);
        var id = applied.Application.Id;
        await ReadAsync<ApplicationDetail>(await ceo.PutAsJsonAsync($"/api/applications/{id}/route", new { agreementId = partner.Versions[0].Id }));
        await ReadAsync<ApplicationDetail>(await admissions.PostAsync($"/api/applications/{id}/stage", FileForm(("stage", "PreliminaryAcceptance"))));
        var registered = await ReadAsync<ApplicationDetail>(
            await admissions.PostAsync($"/api/applications/{id}/stage", FileForm(("stage", "FinalAcceptance"))));

        // The agent's share is entered and approved: it waits for the student certificate.
        var share = $"/api/enrollments/{registered.EnrollmentId}/commission";
        await ReadAsync<EnrollmentView>(await ceo.PutAsJsonAsync(share, new { amount = new { amount = 500, currency = "USD" } }));
        await ReadAsync<EnrollmentView>(await finance.PostAsync($"{share}/approve", null));
        async Task<Everest.Api.Agents.StaffCommissionRow> ShareAsync() => Assert.Single(
            (await ReadAsync<Everest.Api.Agents.StaffCommissions>(await finance.GetAsync($"/api/agents/{agentId}/commissions"))).Rows);
        Assert.Equal(Everest.Domain.Students.CommissionStatus.AwaitingCertificate, (await ShareAsync()).Status);

        // The agent doesn't move the stage themselves, and their own certificate only goes on file.
        Assert.Equal(HttpStatusCode.Forbidden,
            (await agent.PostAsync($"/api/applications/{id}/stage", FileForm(("stage", "Completed")))).StatusCode);
        var uploaded = await ReadAsync<ApplicationDetail>(await agent.PostAsync($"/api/portal/applications/{id}/certificate", FileForm()));
        Assert.Equal(ApplicationStage.FinalAcceptance, uploaded.Application.Stage);
        Assert.Contains(uploaded.Files, f => f.Kind == ApplicationFileKind.StudentCertificate && f.ByAgent);
        var waiting = await ShareAsync();
        Assert.Equal(Everest.Domain.Students.CommissionStatus.AwaitingCertificate, waiting.Status);
        Assert.Null(waiting.ObligationId);
        Assert.Equal(0, (await ReadAsync<Everest.Api.Portal.PortalCommissions>(await agent.GetAsync("/api/portal/commissions"))).DueCount);
        var asked = await ReadAsync<Everest.Api.Agents.PayoutResult>(
            await finance.PostAsJsonAsync($"/api/agents/{agentId}/commissions/request-payout", new { }));
        Assert.Equal(0, asked.Count);

        // Admissions are told it waits for them.
        using (var notes = JsonDocument.Parse(await admissions.GetStringAsync("/api/notifications")))
        {
            Assert.Contains(notes.RootElement.GetProperty("items").EnumerateArray(), n =>
                n.GetProperty("type").GetString() == "CertificateUploaded"
                && n.GetProperty("data").GetProperty("code").GetString() == applied.Application.Code);
        }

        // They accept it with the certificate already on file: now the application is complete and the share is owed.
        var done = await ReadAsync<ApplicationDetail>(await admissions.PostAsync($"/api/applications/{id}/stage", Fields(("stage", "Completed"))));
        Assert.Equal(ApplicationStage.Completed, done.Application.Stage);
        var due = await ShareAsync();
        Assert.Equal(Everest.Domain.Students.CommissionStatus.Due, due.Status);
        Assert.NotNull(due.ObligationId);
        Assert.Equal(1, (await ReadAsync<Everest.Api.Portal.PortalCommissions>(await agent.GetAsync("/api/portal/commissions"))).DueCount);

        // Completed: there is nothing left for the agent to send.
        Assert.Equal(HttpStatusCode.Conflict, (await agent.PostAsync($"/api/portal/applications/{id}/certificate", FileForm())).StatusCode);
    }
}
