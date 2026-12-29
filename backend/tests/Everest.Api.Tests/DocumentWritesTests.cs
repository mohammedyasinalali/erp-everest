using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Everest.Api.Documents;
using Everest.Domain.Agents;
using Everest.Domain.Documents;
using Everest.Domain.Employees;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Tests;

/// <summary>The test clock is Monday 16 Nov 2026.</summary>
[Collection(ApiCollection.Name)]
public class DocumentWritesTests(ApiFactory factory)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private static readonly DateOnly Today = DocumentScenario.Today;

    private static MultipartFormDataContent FileForm(byte[] file, params (string Name, object? Value)[] fields)
    {
        var form = new MultipartFormDataContent();
        foreach (var (name, value) in fields)
        {
            if (value is not null)
            {
                form.Add(new StringContent(value is DateOnly d ? $"{d:yyyy-MM-dd}" : value.ToString()!), name);
            }
        }

        var content = new ByteArrayContent(file);
        content.Headers.ContentType = new("application/pdf");
        form.Add(content, "file", "contract.pdf");
        return form;
    }

    private static MultipartFormDataContent Form(params (string Name, object? Value)[] fields) =>
        FileForm(DocumentScenario.Pdf, fields);

    private static MultipartFormDataContent CompanyForm(
        string title, DateOnly? startsOn = null, DateOnly? endsOn = null, string party = "شركة") =>
        Form(("category", "Company"), ("title", title), ("partyName", party), ("startsOn", startsOn ?? Today), ("endsOn", endsOn));

    private Task<int> StoredFilesAsync() => factory.WithDbAsync(db => db.StoredFiles.CountAsync());

    private int FilesOnDisk() => Directory.Exists(factory.StorageRoot)
        ? Directory.GetFiles(factory.StorageRoot, "*", SearchOption.AllDirectories).Length
        : 0;

    private static async Task<T> GetAsync<T>(HttpClient client, string url)
    {
        var response = await client.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
    }

    private static async Task<DocumentDetails> CreatedAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<DocumentDetails>(Json))!;
    }

    private static async Task<string?> CodeAsync(HttpResponseMessage response)
    {
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.TryGetProperty("code", out var code) ? code.GetString() : null;
    }

    [Fact]
    public async Task Staff_upload_a_company_document()
    {
        var (staff, _, userId) = await DocumentScenario.StaffInAsync(factory, Department.Documents);

        var created = await CreatedAsync(await staff.PostAsync("/api/documents", CompanyForm("عقد إيجار", Today, Today.AddDays(8))));

        Assert.Equal((DocumentCategory.Company, "شركة", 8), (created.Item.Category, created.Item.Party, created.Item.DaysLeft));
        Assert.Equal(userId, await factory.WithDbAsync(db =>
            db.DocumentVersions.Where(v => v.DocumentId == created.Item.Id).Select(v => v.UploadedById).SingleAsync()));
        Assert.Equal(DocumentScenario.Pdf, await staff.GetByteArrayAsync($"/api/files/{created.File!.Id}?download=true"));
    }

    [Fact]
    public async Task Every_category_can_be_created()
    {
        var admin = await factory.AdminAsync();
        await AgentScenario.CreateAsync(factory);
        await DocumentScenario.EmployeeContractAsync(factory);
        var university = (await GetAsync<List<PartyOption>>(admin, "/api/documents/parties?category=University"))[0];
        var employee = (await GetAsync<List<PartyOption>>(admin, "/api/documents/parties?category=Employee"))[0];

        foreach (var (category, partyId, partyName) in new (DocumentCategory, Guid?, string?)[]
                 {
                     (DocumentCategory.University, university.Id, null), (DocumentCategory.Employee, employee.Id, null),
                     (DocumentCategory.Handover, null, "لينا"), (DocumentCategory.CompanyInfo, null, null),
                 })
        {
            var created = await CreatedAsync(await admin.PostAsync("/api/documents", Form(
                ("category", category), ("title", "وثيقة"), ("partyId", partyId), ("partyName", partyName), ("startsOn", Today))));
            Assert.Equal(category, created.Item.Category);
            Assert.Equal(partyId, created.PartyId);
        }
    }

    [Fact]
    public async Task Agency_contract_updates_the_agents_dates()
    {
        var scenario = await AgentScenario.CreateAsync(factory);
        // An agent's papers are filed by those who manage agents: here the manager of the agent's market.
        var staff = await factory.NewMarketManagerAsync();
        var userId = (await staff.GetFromJsonAsync<Everest.Api.Auth.CurrentUser>("/api/auth/me"))!.Id;

        var created = await CreatedAsync(await staff.PostAsync("/api/documents", Form(
            ("category", "Agent"), ("agentDocumentType", "AgencyContract"), ("title", "عقد 2027"),
            ("partyId", scenario.AgentId), ("startsOn", Today), ("endsOn", Today.AddYears(1)))));

        Assert.Equal("agent", created.Item.Source);
        Assert.Single(created.OldVersions);
        var agent = await factory.WithDbAsync(db => db.Agents.AsNoTracking().SingleAsync(a => a.Id == scenario.AgentId));
        Assert.Equal((Today, Today.AddYears(1)), (agent.ContractStartsOn, agent.ContractEndsOn));
        Assert.Equal(userId, await factory.WithDbAsync(db =>
            db.AgentDocuments.Where(d => d.Id == created.Item.Id).Select(d => d.UploadedById).SingleAsync()));
    }

    [Fact]
    public async Task Two_contracts_sent_at_once_leave_the_agents_dates_matching_the_newest_paper()
    {
        var scenario = await AgentScenario.CreateAsync(factory);
        var admin = await factory.AdminAsync();
        var other = await factory.NewUserAsync("Admin");
        var ends = new Dictionary<string, DateOnly>();

        for (var round = 0; round < 5; round++)
        {
            Task<HttpResponseMessage> Send(HttpClient client, string title, DateOnly endsOn)
            {
                ends[title] = endsOn;
                return client.PostAsync("/api/documents", Form(
                    ("category", "Agent"), ("agentDocumentType", "AgencyContract"), ("title", title),
                    ("partyId", scenario.AgentId), ("startsOn", Today), ("endsOn", endsOn)));
            }

            var sent = await Task.WhenAll(
                Send(admin, $"A{round}", Today.AddYears(1).AddDays(round)),
                Send(other, $"B{round}", Today.AddYears(2).AddDays(round)));
            Assert.All(sent, r => Assert.Equal(HttpStatusCode.Created, r.StatusCode));

            var (newest, agentEnds) = await factory.WithDbAsync(async db => (
                await db.AgentDocuments.Where(d => d.AgentId == scenario.AgentId && d.Type == AgentDocumentType.AgencyContract)
                    .OrderByDescending(d => d.CreatedAt).Select(d => d.Title).FirstAsync(),
                await db.Agents.Where(a => a.Id == scenario.AgentId).Select(a => a.ContractEndsOn).SingleAsync()));
            Assert.Equal(ends[newest], agentEnds);
        }
    }

    [Fact]
    public async Task Other_agent_papers_leave_the_contract_dates_alone()
    {
        var scenario = await AgentScenario.CreateAsync(factory);

        await CreatedAsync(await (await factory.AdminAsync()).PostAsync("/api/documents", Form(
            ("category", "Agent"), ("agentDocumentType", "IdentityDocument"), ("title", "هوية"), ("partyId", scenario.AgentId))));

        Assert.Null(await factory.WithDbAsync(db =>
            db.Agents.Where(a => a.Id == scenario.AgentId).Select(a => a.ContractStartsOn).SingleAsync()));
    }

    [Theory]
    [InlineData("end")]
    [InlineData("party")]
    [InlineData("title")]
    [InlineData("long-title")]
    [InlineData("long-party")]
    [InlineData("start")]
    [InlineData("empty-file")]
    [InlineData("content")]
    [InlineData("unknown-university")]
    [InlineData("unknown-agent")]
    [InlineData("agent-type")]
    [InlineData("contract-dates")]
    public async Task Invalid_uploads_are_refused_and_leave_no_file(string problem)
    {
        var admin = await factory.AdminAsync();
        var agentId = (await AgentScenario.CreateAsync(factory)).AgentId;
        var (records, files) = (await StoredFilesAsync(), FilesOnDisk());
        (string, object?)[] company = [("category", "Company"), ("title", "عقد"), ("partyName", "شركة"), ("startsOn", Today)];
        var form = problem switch
        {
            "end" => CompanyForm("عقد", Today, Today.AddDays(-1)),
            "party" => CompanyForm("عقد", party: " "),
            "title" => CompanyForm(" "),
            "long-title" => CompanyForm(new string('a', 201)),
            "long-party" => CompanyForm("عقد", party: new string('a', 201)),
            "start" => Form(("category", "Company"), ("title", "عقد"), ("partyName", "شركة")),
            "empty-file" => FileForm([], company),
            "content" => FileForm("not a pdf at all"u8.ToArray(), company),
            "unknown-university" => Form(("category", "University"), ("title", "عقد"), ("partyId", Guid.NewGuid()), ("startsOn", Today)),
            "unknown-agent" => Form(("category", "Agent"), ("agentDocumentType", "Other"), ("title", "ورقة"), ("partyId", Guid.NewGuid())),
            "agent-type" => Form(("category", "Agent"), ("title", "ورقة"), ("partyId", agentId)),
            _ => Form(
                ("category", "Agent"), ("agentDocumentType", "AgencyContract"), ("title", "عقد"), ("partyId", agentId),
                ("startsOn", Today), ("endsOn", Today.AddDays(-1))),
        };

        var response = await admin.PostAsync("/api/documents", form);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal((records, files), (await StoredFilesAsync(), FilesOnDisk()));
    }

    [Fact]
    public async Task New_version_keeps_the_old_one()
    {
        var saved = await DocumentScenario.CompanyContractAsync(factory, endsOn: Today.AddDays(3));
        var staff = await factory.NewUserAsync("Staff");

        var details = await CreatedAsync(await staff.PostAsync(
            $"/api/documents/{saved.Id}/versions", Form(("startsOn", Today), ("endsOn", Today.AddYears(1)))));

        Assert.Equal(saved.FileId, Assert.Single(details.OldVersions).File!.Id);
        Assert.Equal(DocumentState.Active, details.Item.State);
    }

    [Fact]
    public async Task Versions_uploaded_at_once_keep_no_stray_files()
    {
        var saved = await DocumentScenario.CompanyContractAsync(factory);
        var admin = await factory.AdminAsync();
        var files = FilesOnDisk();

        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ =>
            admin.PostAsync($"/api/documents/{saved.Id}/versions", Form(("startsOn", Today)))));

        var created = responses.Count(r => r.StatusCode == HttpStatusCode.Created);
        Assert.All(responses, r => Assert.True(r.StatusCode is HttpStatusCode.Created or HttpStatusCode.Conflict, $"{r.StatusCode}"));
        Assert.InRange(created, 1, 8);
        Assert.Equal(created, FilesOnDisk() - files);
        Assert.Equal(created + 1, await factory.WithDbAsync(db => db.DocumentVersions.CountAsync(v => v.DocumentId == saved.Id)));
    }

    [Fact]
    public async Task Typing_mistakes_can_be_corrected()
    {
        var saved = await DocumentScenario.CompanyContractAsync(factory);
        var staff = await factory.NewUserAsync("Staff");

        var response = await staff.PutAsJsonAsync(
            $"/api/documents/{saved.Id}", new { fileId = saved.FileId, title = "عنوان صحيح", startsOn = Today, endsOn = Today.AddDays(4) });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var details = await GetAsync<DocumentDetails>(staff, $"/api/documents/{saved.Id}");
        Assert.Equal(("عنوان صحيح", Today.AddDays(4)), (details.Item.Title, details.Item.EndsOn));
        Assert.Equal(saved.FileId, details.File!.Id);
        Assert.Empty(details.OldVersions);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(6, -1)]
    [InlineData(201, 1)]
    public async Task Bad_corrections_are_refused(int titleLength, int endInDays)
    {
        var saved = await DocumentScenario.CompanyContractAsync(factory);
        var response = await (await factory.AdminAsync()).PutAsJsonAsync(
            $"/api/documents/{saved.Id}", new { fileId = saved.FileId, title = new string('a', titleLength), startsOn = Today, endsOn = Today.AddDays(endInDays) });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task A_correction_made_on_an_old_version_does_not_touch_the_new_one()
    {
        var saved = await DocumentScenario.CompanyContractAsync(factory, endsOn: Today.AddDays(5));
        await DocumentScenario.AddVersionAsync(factory, saved.Id);
        var admin = await factory.AdminAsync();

        var response = await admin.PutAsJsonAsync(
            $"/api/documents/{saved.Id}", new { fileId = saved.FileId, title = "عنوان", startsOn = Today, endsOn = Today.AddDays(5) });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("document_changed", await CodeAsync(response));
        Assert.Null((await GetAsync<DocumentDetails>(admin, $"/api/documents/{saved.Id}")).Item.EndsOn);
    }

    [Fact]
    public async Task Archiving_is_for_admins_with_a_reason_and_can_be_undone()
    {
        var saved = await DocumentScenario.CompanyContractAsync(factory);
        var admin = await factory.AdminAsync();
        var staff = await factory.NewUserAsync("Staff");
        var url = $"/api/documents/{saved.Id}";

        Assert.Equal(HttpStatusCode.Forbidden, (await staff.PostAsJsonAsync($"{url}/archive", new { reason = "غلط" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await staff.PostAsJsonAsync($"{url}/restore", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync($"{url}/archive", new { reason = " " })).StatusCode);
        Assert.Equal(
            HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync($"{url}/archive", new { reason = new string('a', 501) })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync($"{url}/archive", new { reason = "رُفع بالغلط" })).StatusCode);

        var details = await GetAsync<DocumentDetails>(admin, url);
        Assert.Equal((true, "رُفع بالغلط"), (details.Archived, details.ArchiveReason));
        Assert.Equal(HttpStatusCode.NotFound, (await staff.GetAsync(url)).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync($"{url}/restore", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await staff.GetAsync(url)).StatusCode);
    }

    [Fact]
    public async Task Archived_documents_cannot_be_changed()
    {
        var saved = await DocumentScenario.CompanyContractAsync(factory, archived: true);
        var admin = await factory.AdminAsync();
        var files = FilesOnDisk();

        var version = await admin.PostAsync($"/api/documents/{saved.Id}/versions", Form(("startsOn", Today)));
        var edit = await admin.PutAsJsonAsync($"/api/documents/{saved.Id}", new { fileId = saved.FileId, title = "x", startsOn = Today, endsOn = (DateOnly?)null });
        var archive = await admin.PostAsJsonAsync($"/api/documents/{saved.Id}/archive", new { reason = "مرة تانية" });

        foreach (var response in new[] { version, edit, archive })
        {
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Equal("document_archived", await CodeAsync(response));
        }

        Assert.Equal(files, FilesOnDisk());
    }

    [Fact]
    public async Task Employee_contracts_cannot_be_touched_outside_human_resources()
    {
        var saved = await DocumentScenario.EmployeeContractAsync(factory);
        var employee = await factory.WithDbAsync(db => db.Documents.Where(d => d.Id == saved.Id).Select(d => d.EmployeeId).SingleAsync());
        var (other, _, _) = await DocumentScenario.StaffInAsync(factory, Department.Documents);
        var (hr, _, _) = await DocumentScenario.StaffInAsync(factory, Department.HumanResources);
        var files = FilesOnDisk();

        MultipartFormDataContent Create() =>
            Form(("category", "Employee"), ("title", "عقد"), ("partyId", employee), ("startsOn", Today));
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsync("/api/documents", Create())).StatusCode);
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await other.PostAsync($"/api/documents/{saved.Id}/versions", Form(("startsOn", Today)))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PutAsJsonAsync(
            $"/api/documents/{saved.Id}", new { fileId = saved.FileId, title = "x", startsOn = Today, endsOn = (DateOnly?)null })).StatusCode);
        Assert.Equal(files, FilesOnDisk());

        await CreatedAsync(await hr.PostAsync("/api/documents", Create()));
    }
}
