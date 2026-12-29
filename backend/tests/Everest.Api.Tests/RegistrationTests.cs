using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Everest.Api.Applications;
using Everest.Api.Programs;
using Everest.Api.Students;
using Everest.Domain.Students;
using Everest.Domain.Universities;
using static Everest.Api.Tests.PartnersTests;

namespace Everest.Api.Tests;

/// <summary>Registering a student: the file, the papers their degree needs, then one or more programs.</summary>
[Collection(ApiCollection.Name)]
public class RegistrationTests(ApiFactory factory)
{
    private Task<HttpClient> AdmissionsAsync() => factory.NewUserAsync("Staff", position: "AdmissionsOfficer");

    private static object Body(string degree = "Bachelor", Guid? agentId = null) => new
    {
        firstName = "هادي",
        lastName = "منصور",
        passportNumber = "N" + Random.Shared.NextInt64(10_000_000, 99_999_999),
        passportCountry = "SY",
        degree,
        gender = "Male",
        fatherName = "سامر",
        motherName = "ليلى",
        agentId,
    };

    private static async Task<StudentProfile> StudentAsync(HttpClient staff, string degree = "Bachelor") =>
        await ReadAsync<StudentProfile>(await staff.PostAsJsonAsync("/api/students", Body(degree)), HttpStatusCode.Created);

    private static async Task<ProgramRow> ProgramAsync(HttpClient staff, string degree = "Bachelor", string status = "Available", Guid? universityId = null) =>
        await ProgramsTests.CreateAsync(staff, new
        {
            universityId = universityId ?? await ProgramsTests.UniversityAsync(staff),
            name = $"Program {Guid.NewGuid():N}"[..20],
            degree,
            language = "English",
            currency = "USD",
            annualFee = 5000,
            distance = false,
            evening = false,
            status,
        });

    private static Task<HttpResponseMessage> ApplyAsync(HttpClient client, string student, params Guid[] programs) =>
        client.PostAsJsonAsync($"{student}/applications/batch", new
        {
            intakeYear = 2027,
            intakeTerm = "Fall",
            programs = programs.Select(p => new { programId = p }),
        });

    private static async Task<JsonElement> ConflictAsync(HttpResponseMessage response, string code)
    {
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone();
        Assert.Equal(code, problem.GetProperty("code").GetString());
        return problem;
    }

    private static string[] Missing(JsonElement problem) =>
        problem.GetProperty("missing").EnumerateArray().Select(m => m.GetString()!).ToArray();

    [Fact]
    public async Task A_student_applies_to_several_programs_once_the_required_papers_are_on_file()
    {
        var admissions = await AdmissionsAsync();
        var student = await StudentAsync(admissions);
        var url = $"/api/students/{student.Id}";
        Assert.Equal(new ApplicantDetails(Degree.Bachelor, Gender.Male, "سامر", "ليلى"), student.Applicant);
        Guid[] programs = [(await ProgramAsync(admissions)).Id, (await ProgramAsync(admissions)).Id, (await ProgramAsync(admissions)).Id];

        var refused = await ConflictAsync(await ApplyAsync(admissions, url, programs), "papers_missing");
        Assert.Equal(["Passport", "NationalId", "Diploma", "Transcript"], Missing(refused));

        // The single application goes by the same rule.
        await ConflictAsync(await admissions.PostAsJsonAsync(
            $"{url}/applications", new { programId = programs[0], intakeYear = 2027, intakeTerm = "Fall" }), "papers_missing");

        await TestPapers.UploadAsync(admissions, url, "Passport", "NationalId", "Diploma");
        refused = await ConflictAsync(await ApplyAsync(admissions, url, programs), "papers_missing");
        Assert.Equal(["Transcript"], Missing(refused));

        var incomplete = await admissions.GetFromJsonAsync<List<StudentListItem>>($"/api/students?filter=MissingPapers&search={student.Code}", Json);
        Assert.Equal(1, Assert.Single(incomplete!).MissingPapers);

        // No translation, and it goes through.
        await TestPapers.UploadAsync(admissions, url, "Transcript");
        var applied = await ReadAsync<List<ApplicationRow>>(await ApplyAsync(admissions, url, programs), HttpStatusCode.Created);
        Assert.Equal(programs.Order(), applied.Select(a => a.Program.Id).Order());
        Assert.All(applied, a => Assert.StartsWith(a.StudentCode + "-", a.Code));
        Assert.Empty((await admissions.GetFromJsonAsync<List<StudentListItem>>($"/api/students?filter=MissingPapers&search={student.Code}", Json))!);
    }

    [Theory]
    [InlineData("Master", new[] { "BachelorDiploma", "RecommendationLetter" })]
    [InlineData("PhD", new[] { "BachelorDiploma", "RecommendationLetter", "MasterDiploma" })]
    public async Task Higher_degrees_need_more_papers(string degree, string[] more)
    {
        var admissions = await AdmissionsAsync();
        var student = await StudentAsync(admissions, degree);
        var url = $"/api/students/{student.Id}";
        var program = await ProgramAsync(admissions, degree);
        await TestPapers.UploadAsync(admissions, url);

        var refused = await ConflictAsync(await ApplyAsync(admissions, url, program.Id), "papers_missing");
        Assert.Equal(more, Missing(refused));

        await TestPapers.UploadAsync(admissions, url, more);
        await ReadAsync<List<ApplicationRow>>(await ApplyAsync(admissions, url, program.Id), HttpStatusCode.Created);
    }

    [Fact]
    public async Task An_application_does_not_move_to_a_degree_whose_papers_are_missing()
    {
        var admissions = await AdmissionsAsync();
        var student = await StudentAsync(admissions);
        var url = $"/api/students/{student.Id}";
        await TestPapers.UploadAsync(admissions, url);
        var program = await ProgramAsync(admissions);
        var applied = await ReadAsync<List<ApplicationRow>>(await ApplyAsync(admissions, url, program.Id), HttpStatusCode.Created);

        var master = await ProgramAsync(admissions, "Master");
        await ConflictAsync(await admissions.PutAsJsonAsync(
            $"/api/applications/{applied[0].Id}", new { programId = master.Id, intakeYear = 2027, intakeTerm = "Fall", fee = 5000 }), "papers_missing");
    }

    [Fact]
    public async Task The_programs_are_applied_to_together_or_not_at_all()
    {
        var admissions = await AdmissionsAsync();
        var student = await StudentAsync(admissions);
        var url = $"/api/students/{student.Id}";
        await TestPapers.UploadAsync(admissions, url);
        var universityId = await ProgramsTests.UniversityAsync(admissions);
        var good = await ProgramAsync(admissions, universityId: universityId);
        var sameUniversity = await ProgramAsync(admissions, universityId: universityId);
        var full = await ProgramAsync(admissions, status: "QuotaFull");

        await ConflictAsync(await ApplyAsync(admissions, url, good.Id, sameUniversity.Id), "same_university");
        var refused = await ConflictAsync(await ApplyAsync(admissions, url, good.Id, full.Id), "quota_full");
        Assert.Equal(full.Id, refused.GetProperty("programId").GetGuid());
        Assert.Equal(HttpStatusCode.BadRequest, (await ApplyAsync(admissions, url, good.Id, Guid.NewGuid())).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ApplyAsync(admissions, url)).StatusCode);
        Assert.Empty((await admissions.GetFromJsonAsync<StudentProfile>(url, Json))!.Applications);

        await ReadAsync<List<ApplicationRow>>(await ApplyAsync(admissions, url, good.Id), HttpStatusCode.Created);
        var other = await ProgramAsync(admissions);
        var open = await ConflictAsync(await ApplyAsync(admissions, url, other.Id, sameUniversity.Id), "open_application_exists");
        Assert.Equal(sameUniversity.Id, open.GetProperty("programId").GetGuid());
        Assert.Single((await admissions.GetFromJsonAsync<StudentProfile>(url, Json))!.Applications);
    }

    [Fact]
    public async Task A_paper_uploaded_by_mistake_is_removed_only_before_applying_and_not_by_anyone()
    {
        var admissions = await AdmissionsAsync();
        var hospitality = await factory.NewUserAsync("Staff", position: "Hospitality");
        var student = await StudentAsync(admissions);
        var url = $"/api/students/{student.Id}";
        await TestPapers.UploadAsync(admissions, url);
        await TestPapers.UploadAsync(admissions, url, "Translation");
        var files = (await admissions.GetFromJsonAsync<StudentProfile>(url, Json))!.Files;
        var mistake = files.Single(f => f.Kind == StudentFileKind.Translation);

        await factory.MakeResponsibleAsync(hospitality, student.Id);
        Assert.Equal(HttpStatusCode.Forbidden, (await hospitality.DeleteAsync($"{url}/files/{mistake.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admissions.DeleteAsync($"{url}/files/{mistake.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admissions.GetAsync($"/api/files/{mistake.File.Id}")).StatusCode);

        var program = await ProgramAsync(admissions);
        await ReadAsync<List<ApplicationRow>>(await ApplyAsync(admissions, url, program.Id), HttpStatusCode.Created);
        await ConflictAsync(await admissions.DeleteAsync($"{url}/files/{files[0].Id}"), "has_applications");
    }

    [Fact]
    public async Task An_agent_registers_their_student_at_the_catalog_fee()
    {
        var manager = await factory.NewMarketManagerAsync();
        var admissions = await AdmissionsAsync();
        var agent = await factory.NewUserAsync("Agent", await AgentAsync(manager));
        var otherAgent = await factory.NewUserAsync("Agent", await AgentAsync(manager));
        var program = await ProgramAsync(admissions);

        var student = await ReadAsync<PortalStudentProfile>(
            await agent.PostAsJsonAsync("/api/portal/students", Body()), HttpStatusCode.Created);
        var url = $"/api/portal/students/{student.Id}";
        await ConflictAsync(await ApplyAsync(agent, url, program.Id), "papers_missing");
        await TestPapers.UploadAsync(agent, url);
        var profile = (await agent.GetFromJsonAsync<PortalStudentProfile>(url, Json))!;
        Assert.Equal(4, profile.PapersOnFile.Count);

        // Another agent neither applies for the student nor touches the papers.
        Assert.Equal(HttpStatusCode.NotFound, (await ApplyAsync(otherAgent, url, program.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await otherAgent.DeleteAsync($"{url}/files/{profile.Files[0].Id}")).StatusCode);

        var applied = await ReadAsync<List<ApplicationRow>>(await agent.PostAsJsonAsync($"{url}/applications/batch", new
        {
            intakeYear = 2027,
            intakeTerm = "Fall",
            programs = new[] { new { programId = program.Id, fee = 1 } },
        }), HttpStatusCode.Created);
        Assert.Equal(5000m, applied[0].Fee.Amount);

        using var notes = JsonDocument.Parse(await admissions.GetStringAsync("/api/notifications"));
        Assert.Contains(notes.RootElement.GetProperty("items").EnumerateArray(), n =>
            n.GetProperty("type").GetString() == "ApplicationSubmitted"
            && n.GetProperty("data").GetProperty("code").GetString() == applied[0].Code);
    }

    /// <summary>The form marks the wrong field, so the refusal has to name it.</summary>
    [Theory]
    [InlineData("k", "LI", null, "passportNumber")]
    [InlineData("N1234567", null, null, "passportCountry")]
    [InlineData("N1234567", "S1", null, "passportCountry")]
    [InlineData(null, null, "not-an-email", "email")]
    public async Task A_refused_student_names_the_wrong_field(string? passport, string? country, string? email, string field)
    {
        var staff = await AdmissionsAsync();
        var manager = await factory.NewMarketManagerAsync();
        var agent = await factory.NewUserAsync("Agent", await AgentAsync(manager));
        foreach (var (client, url) in new[] { (staff, "/api/students"), (agent, "/api/portal/students") })
        {
            var refused = await client.PostAsJsonAsync(url, new { firstName = "هادي", lastName = "منصور", passportNumber = passport, passportCountry = country, email });
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            using var problem = JsonDocument.Parse(await refused.Content.ReadAsStringAsync());
            var errors = problem.RootElement.GetProperty("errors").EnumerateObject().Select(e => e.Name).ToList();
            Assert.Equal(field, Assert.Single(errors), ignoreCase: true);
        }
    }

    [Fact]
    public async Task First_name_and_surname_are_kept_apart_and_both_are_needed()
    {
        var staff = await AdmissionsAsync();
        var student = await StudentAsync(staff);
        Assert.Equal(("هادي", "منصور", "هادي منصور"), (student.FirstName, student.LastName, student.FullName));

        var changed = await ReadAsync<StudentProfile>(await staff.PutAsJsonAsync($"/api/students/{student.Id}", new
        {
            firstName = "هادي", lastName = "المنصور", passportNumber = student.PassportNumber, passportCountry = "SY",
        }));
        Assert.Equal("هادي المنصور", changed.FullName);

        var refused = await staff.PostAsJsonAsync("/api/students", new { firstName = "هادي", lastName = " " });
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        using var problem = JsonDocument.Parse(await refused.Content.ReadAsStringAsync());
        Assert.Equal("lastName", Assert.Single(problem.RootElement.GetProperty("errors").EnumerateObject()).Name, ignoreCase: true);
    }

    [Fact]
    public async Task The_photo_is_a_picture()
    {
        var staff = await AdmissionsAsync();
        var student = $"/api/students/{(await StudentAsync(staff)).Id}";
        Assert.Equal(HttpStatusCode.BadRequest, (await staff.PostAsync($"{student}/files", TestPapers.Scan("Photo"))).StatusCode);

        var picture = new ByteArrayContent([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0]);
        picture.Headers.ContentType = new("image/png");
        var form = new MultipartFormDataContent { { new StringContent("Photo"), "kind" }, { picture, "file", "me.png" } };
        Assert.Equal(HttpStatusCode.Created, (await staff.PostAsync($"{student}/files", form)).StatusCode);
    }

    [Fact]
    public async Task Codes_come_from_everest_and_each_application_is_the_student_code_and_its_number()
    {
        var staff = await AdmissionsAsync();
        var student = await StudentAsync(staff);
        Assert.Matches(@"^EVR-\d{5}$", student.Code);

        var other = await StudentAsync(staff);
        Assert.NotEqual(student.Code, other.Code);

        var url = $"/api/students/{student.Id}";
        await TestPapers.UploadAsync(staff, url);
        var applied = await ReadAsync<List<ApplicationRow>>(
            await ApplyAsync(staff, url, (await ProgramAsync(staff)).Id, (await ProgramAsync(staff)).Id), HttpStatusCode.Created);
        Assert.Equal(new[] { $"{student.Code}-1", $"{student.Code}-2" }, applied.Select(a => a.Code).Order(StringComparer.Ordinal).ToArray());

        // A later one carries on, whoever else applied in between.
        var otherUrl = $"/api/students/{other.Id}";
        await TestPapers.UploadAsync(staff, otherUrl);
        var theirs = await ReadAsync<List<ApplicationRow>>(await ApplyAsync(staff, otherUrl, (await ProgramAsync(staff)).Id), HttpStatusCode.Created);
        Assert.Equal($"{other.Code}-1", Assert.Single(theirs).Code);
        var third = await ReadAsync<List<ApplicationRow>>(await ApplyAsync(staff, url, (await ProgramAsync(staff)).Id), HttpStatusCode.Created);
        Assert.Equal($"{student.Code}-3", Assert.Single(third).Code);
    }

    [Fact]
    public async Task Each_paper_says_whether_the_viewer_may_remove_it()
    {
        var admissions = await AdmissionsAsync();
        var employee = await factory.NewUserAsync("Staff", position: "Employee");
        var student = await StudentAsync(admissions);
        var url = $"/api/students/{student.Id}";
        await TestPapers.UploadAsync(admissions, url, "Passport");
        await factory.MakeResponsibleAsync(employee, student.Id);
        await TestPapers.UploadAsync(employee, url, "Transcript");

        bool CanRemove(StudentProfile p, string kind) => p.Files.Single(f => f.Kind.ToString() == kind).CanRemove;
        var seenByEmployee = (await employee.GetFromJsonAsync<StudentProfile>(url, Json))!;
        Assert.False(CanRemove(seenByEmployee, "Passport"));
        Assert.True(CanRemove(seenByEmployee, "Transcript"));
        var seenByAdmissions = (await admissions.GetFromJsonAsync<StudentProfile>(url, Json))!;
        Assert.True(CanRemove(seenByAdmissions, "Passport") && CanRemove(seenByAdmissions, "Transcript"));

        // What the flag says is what the server does.
        var passport = seenByEmployee.Files.Single(f => f.Kind.ToString() == "Passport").Id;
        Assert.Equal(HttpStatusCode.Forbidden, (await employee.DeleteAsync($"{url}/files/{passport}")).StatusCode);

        // Once the student has applied, nobody removes a paper.
        await TestPapers.UploadAsync(admissions, url, "NationalId", "Diploma");
        await ReadAsync<List<ApplicationRow>>(await ApplyAsync(admissions, url, (await ProgramAsync(admissions)).Id), HttpStatusCode.Created);
        Assert.All((await admissions.GetFromJsonAsync<StudentProfile>(url, Json))!.Files, f => Assert.False(f.CanRemove));
    }

    [Fact]
    public async Task Admissions_downloads_every_paper_in_one_zip_named_by_the_student_code()
    {
        var staff = await AdmissionsAsync();
        var profile = await StudentAsync(staff);
        var student = $"/api/students/{profile.Id}";
        await TestPapers.UploadAsync(staff, student, "Passport", "Passport", "Transcript");
        var picture = new ByteArrayContent([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0]);
        picture.Headers.ContentType = new("image/png");
        var form = new MultipartFormDataContent { { new StringContent("Photo"), "kind" }, { picture, "file", "IMG_2041 copy.PNG" } };
        Assert.Equal(HttpStatusCode.Created, (await staff.PostAsync($"{student}/files", form)).StatusCode);

        var response = await staff.GetAsync($"{student}/papers.zip");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/zip", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal($"{profile.Code}.zip", response.Content.Headers.ContentDisposition?.FileNameStar ?? response.Content.Headers.ContentDisposition?.FileName);

        using var zip = new ZipArchive(await response.Content.ReadAsStreamAsync());
        Assert.Equal(
            new[] { $"{profile.Code}_Passport.pdf", $"{profile.Code}_Passport_2.pdf", $"{profile.Code}_Photo.png", $"{profile.Code}_Transcript.pdf" },
            zip.Entries.Select(e => e.FullName).Order(StringComparer.Ordinal).ToArray());
        using var reader = new StreamReader(zip.GetEntry($"{profile.Code}_Transcript.pdf")!.Open());
        Assert.Equal("%PDF-1.4 scan", await reader.ReadToEndAsync());

        // Not for a position that doesn't submit applications.
        var marketing = await factory.NewUserAsync("Staff", position: "Marketing");
        await factory.MakeResponsibleAsync(marketing, profile.Id);
        Assert.Equal(HttpStatusCode.Forbidden, (await marketing.GetAsync($"{student}/papers.zip")).StatusCode);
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
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        return JsonDocument.Parse(await created.Content.ReadAsStringAsync()).RootElement.GetProperty("id").GetGuid();
    }
}
