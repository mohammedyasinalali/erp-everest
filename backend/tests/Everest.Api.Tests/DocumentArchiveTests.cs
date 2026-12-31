using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Everest.Api.Documents;
using Everest.Api.Students;
using Everest.Domain.Documents;
using Everest.Domain.Notifications;
using Microsoft.EntityFrameworkCore;
using static Everest.Api.Tests.PartnersTests;

namespace Everest.Api.Tests;

/// <summary>Links, cloud versions, department archiving and the secret archive (R10-01, R10-02).</summary>
[Collection(ApiCollection.Name)]
public class DocumentArchiveTests(ApiFactory factory)
{
    private static readonly DateOnly Today = DocumentScenario.Today;

    private static MultipartFormDataContent Form(byte[]? file, params (string Name, object? Value)[] fields)
    {
        var form = new MultipartFormDataContent();
        foreach (var (name, value) in fields)
        {
            if (value is not null)
            {
                form.Add(new StringContent(value is DateOnly d ? $"{d:yyyy-MM-dd}" : value.ToString()!), name);
            }
        }

        if (file is not null)
        {
            var content = new ByteArrayContent(file);
            content.Headers.ContentType = new("application/pdf");
            form.Add(content, "file", "scan from phone.pdf");
        }

        return form;
    }

    private static MultipartFormDataContent Receipt(string title, bool secret = false) =>
        Form(DocumentScenario.Pdf, ("category", "Receipt"), ("title", title), ("startsOn", Today), ("secret", secret ? "true" : null));

    private static async Task<DocumentDetails> CreateAsync(HttpClient client, MultipartFormDataContent form) =>
        await ReadAsync<DocumentDetails>(await client.PostAsync("/api/documents", form), HttpStatusCode.Created);

    private static async Task<StudentProfile> StudentAsync(HttpClient staff) =>
        await ReadAsync<StudentProfile>(
            await staff.PostAsJsonAsync("/api/students", new
            {
                firstName = "طالب", lastName = $"{Guid.NewGuid():N}"[..9], nationality = "سوريا", passportNumber = TestPapers.NewPassport(), passportCountry = "SY",
                phone = "+90 500", email = (string?)null, agentId = (Guid?)null,
            }),
            HttpStatusCode.Created);

    private static async Task<string?> CodeAsync(HttpResponseMessage response)
    {
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.TryGetProperty("code", out var code) ? code.GetString() : null;
    }

    [Fact]
    public async Task One_receipt_for_many_students_is_one_document_with_many_links()
    {
        var staff = await factory.NewAgentsStaffAsync();
        var students = new List<StudentProfile>();
        for (var i = 0; i < 4; i++)
        {
            students.Add(await StudentAsync(staff));
        }

        var receipt = await CreateAsync(staff, Receipt("إيصال دفعة جماعية"));
        Assert.StartsWith("DOC-", receipt.Code);
        var url = $"/api/documents/{receipt.Item.Id}";

        // One wrong code and nothing is linked.
        var wrong = await staff.PostAsJsonAsync($"{url}/links", new { codes = new[] { students[0].Code, "NOPE-1" } });
        Assert.Equal(HttpStatusCode.Conflict, wrong.StatusCode);
        Assert.Equal("unknown_codes", await CodeAsync(wrong));

        var linked = await ReadAsync<DocumentDetails>(
            await staff.PostAsJsonAsync($"{url}/links", new { codes = students.Select(s => s.Code.ToLowerInvariant()) }), HttpStatusCode.OK);
        Assert.Equal(students.Select(s => s.Id).Order(), linked.Links.Select(l => l.TargetId).Order());

        // Sending the same codes again adds nothing.
        var again = await ReadAsync<DocumentDetails>(
            await staff.PostAsJsonAsync($"{url}/links", new { codes = new[] { students[0].Code } }), HttpStatusCode.OK);
        Assert.Equal(4, again.Links.Count);
        Assert.Equal(1, await factory.WithDbAsync(db => db.Documents.CountAsync(d => d.Id == receipt.Item.Id)));

        // Each student shows the same one document.
        foreach (var student in students)
        {
            var theirs = await ReadAsync<List<DocumentItem>>(await staff.GetAsync($"/api/documents/linked?studentId={student.Id}"), HttpStatusCode.OK);
            Assert.Equal(receipt.Item.Id, Assert.Single(theirs).Id);
        }

        // Replacing the file keeps the earlier version, and the links stay.
        var replaced = await ReadAsync<DocumentDetails>(
            await staff.PostAsync($"{url}/versions", Form("%PDF-1.4 clearer scan"u8.ToArray(), ("startsOn", Today))), HttpStatusCode.Created);
        Assert.Equal(receipt.File!.Id, Assert.Single(replaced.OldVersions).File!.Id);
        Assert.Equal(4, replaced.Links.Count);
        Assert.True((await staff.GetAsync($"/api/files/{receipt.File.Id}")).IsSuccessStatusCode);

        var unlinked = await ReadAsync<DocumentDetails>(await staff.DeleteAsync($"{url}/links/{replaced.Links[0].Id}"), HttpStatusCode.OK);
        Assert.Equal(3, unlinked.Links.Count);
    }

    [Fact]
    public async Task A_download_is_named_from_the_code_version_type_and_date()
    {
        var staff = await factory.NewAgentsStaffAsync();
        var receipt = await CreateAsync(staff, Receipt("إيصال"));

        var response = await staff.GetAsync($"/api/files/{receipt.File!.Id}?download=true");

        Assert.Equal($"{receipt.Code}_v1_Receipt_{Today:yyyy-MM-dd}.pdf", response.Content.Headers.ContentDisposition!.FileNameStar);
    }

    [Fact]
    public async Task A_version_can_be_a_cloud_link_instead_of_a_file()
    {
        var staff = await factory.NewAgentsStaffAsync();
        var fields = new (string, object?)[] { ("category", "CompanyInfo"), ("title", "ملف التراخيص"), ("startsOn", Today) };

        foreach (var bad in new[] { "http://drive.example.com/x", "not a link", "javascript:alert(1)" })
        {
            Assert.Equal(HttpStatusCode.BadRequest,
                (await staff.PostAsync("/api/documents", Form(null, [.. fields, ("url", bad)]))).StatusCode);
        }

        Assert.Equal(HttpStatusCode.BadRequest, (await staff.PostAsync(
            "/api/documents", Form(DocumentScenario.Pdf, [.. fields, ("url", "https://drive.example.com/f/1")]))).StatusCode);

        var created = await CreateAsync(staff, Form(null, [.. fields, ("url", "https://drive.example.com/f/1")]));
        Assert.Null(created.File);
        Assert.Equal("https://drive.example.com/f/1", created.Url);

        // A file replaces the link, and the link stays as the earlier version.
        var replaced = await ReadAsync<DocumentDetails>(await staff.PostAsync(
            $"/api/documents/{created.Item.Id}/versions", Form(DocumentScenario.Pdf, ("startsOn", Today))), HttpStatusCode.Created);
        Assert.NotNull(replaced.File);
        Assert.Equal("https://drive.example.com/f/1", Assert.Single(replaced.OldVersions).Url);
        var list = await ReadAsync<DocumentPage>(await staff.GetAsync("/api/documents?search=التراخيص"), HttpStatusCode.OK);
        Assert.Contains(list.Items, i => i.Id == created.Item.Id);
    }

    [Fact]
    public async Task A_department_manager_archives_inside_the_department_and_the_deputy_is_told()
    {
        var officer = await factory.NewUserAsync("Staff", position: "AdmissionsOfficer");
        var manager = await factory.NewUserAsync("Staff", position: "AdmissionsManager");
        var otherManager = await factory.NewUserAsync("Staff", position: "SalesManager");
        var (deputy, _) = await DeputyAsync();
        var mine = await CreateAsync(officer, Receipt($"إيصال {Guid.NewGuid():N}"));
        var url = $"/api/documents/{mine.Item.Id}/archive";
        Assert.False(mine.CanArchive);

        Assert.Equal(HttpStatusCode.Forbidden, (await officer.PostAsJsonAsync(url, new { reason = "غلط" })).StatusCode);
        var other = await otherManager.PostAsJsonAsync(url, new { reason = "غلط" });
        Assert.Equal("not_your_department", await CodeAsync(other));
        Assert.Equal(HttpStatusCode.BadRequest, (await manager.PostAsJsonAsync(url, new { reason = " " })).StatusCode);
        Assert.True((await ReadAsync<DocumentDetails>(await manager.GetAsync($"/api/documents/{mine.Item.Id}"), HttpStatusCode.OK)).CanArchive);

        Assert.Equal(HttpStatusCode.NoContent, (await manager.PostAsJsonAsync(url, new { reason = "مكرر" })).StatusCode);

        // Gone from the department, kept for the management with its file.
        Assert.Equal(HttpStatusCode.NotFound, (await manager.GetAsync($"/api/documents/{mine.Item.Id}")).StatusCode);
        Assert.True((await ReadAsync<DocumentDetails>(await deputy.GetAsync($"/api/documents/{mine.Item.Id}"), HttpStatusCode.OK)).Archived);
        Assert.True((await deputy.GetAsync($"/api/files/{mine.File!.Id}")).IsSuccessStatusCode);
        var notice = await factory.WithDbAsync(db => db.Notifications
            .Where(n => n.Type == NotificationType.DocumentArchived && n.Link == $"/documents/{mine.Item.Id}").ToListAsync());
        // Every deputy, and nobody else.
        Assert.NotEmpty(notice);
        Assert.All(notice, n => Assert.Equal("مكرر", n.Data["reason"]));
        var deputies = await factory.WithDbAsync(db => db.Users.Where(u => u.Position == "Deputy").Select(u => u.Id).ToListAsync());
        Assert.All(notice, n => Assert.Contains(n.UserId, deputies));
    }

    [Fact]
    public async Task The_secret_archive_is_closed_to_the_deputy_until_one_document_is_opened_for_a_time()
    {
        var ceo = await factory.AdminAsync();
        var (deputy, deputyId) = await DeputyAsync();
        var tag = Guid.NewGuid().ToString("N")[..8];
        var secret = await CreateAsync(ceo, Receipt($"سري {tag} أول", secret: true));
        var other = await CreateAsync(ceo, Receipt($"سري {tag} تاني", secret: true));
        var url = $"/api/documents/{secret.Item.Id}";
        async Task<int> SeenAsync() =>
            (await ReadAsync<DocumentPage>(await deputy.GetAsync($"/api/documents?search={tag}"), HttpStatusCode.OK)).Total;

        // Only the CEO puts a document there.
        Assert.Equal(HttpStatusCode.Forbidden, (await deputy.PostAsync("/api/documents", Receipt("x", secret: true))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await deputy.PostAsJsonAsync($"{url}/secret", new { secret = false })).StatusCode);

        // Without a grant the deputy's link is refused: the page, the file, the list.
        Assert.Equal(HttpStatusCode.NotFound, (await deputy.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await deputy.GetAsync($"/api/files/{secret.File!.Id}")).StatusCode);
        Assert.Equal(0, await SeenAsync());
        Assert.Equal(HttpStatusCode.Forbidden, (await deputy.PostAsJsonAsync(
            $"{url}/grants", new { userId = deputyId, endsAt = FixedTimeProvider.Now.AddDays(1) })).StatusCode);

        // A grant has an end, within the limit.
        Assert.Equal(HttpStatusCode.BadRequest, (await ceo.PostAsJsonAsync(
            $"{url}/grants", new { userId = deputyId, endsAt = FixedTimeProvider.Now.AddDays(200) })).StatusCode);
        var grants = await ReadAsync<List<DocumentGrantRow>>(await ceo.PostAsJsonAsync(
            $"{url}/grants", new { userId = deputyId, endsAt = FixedTimeProvider.Now.AddDays(2), reason = "مراجعة العقد" }), HttpStatusCode.OK);
        Assert.True(Assert.Single(grants).InForce);

        // Now exactly that document shows, to read only.
        var seen = await ReadAsync<DocumentDetails>(await deputy.GetAsync(url), HttpStatusCode.OK);
        Assert.False(seen.CanEdit);
        Assert.True((await deputy.GetAsync($"/api/files/{secret.File.Id}")).IsSuccessStatusCode);
        Assert.Equal(1, await SeenAsync());
        Assert.Equal(HttpStatusCode.NotFound, (await deputy.GetAsync($"/api/documents/{other.Item.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await deputy.GetAsync($"/api/files/{other.File!.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await deputy.PostAsJsonAsync($"{url}/archive", new { reason = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await deputy.PutAsJsonAsync(
            url, new { fileId = secret.File.Id, title = "غيّرته", startsOn = Today, endsOn = (DateOnly?)null })).StatusCode);

        // When the time is over the same links stop, with nobody doing anything.
        await factory.WithServicesAsync(async services =>
        {
            var db = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<Everest.Infrastructure.Persistence.EverestDbContext>(services);
            var past = FixedTimeProvider.Now.AddMinutes(-1);
            await db.Database.ExecuteSqlAsync($"UPDATE document_grants SET ends_at = {past} WHERE document_id = {secret.Item.Id}");
            return 0;
        });
        Assert.Equal(HttpStatusCode.NotFound, (await deputy.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await deputy.GetAsync($"/api/files/{secret.File.Id}")).StatusCode);
        Assert.Equal(0, await SeenAsync());

        // A new grant can be ended early by the CEO.
        grants = await ReadAsync<List<DocumentGrantRow>>(await ceo.PostAsJsonAsync(
            $"{url}/grants", new { userId = deputyId, endsAt = FixedTimeProvider.Now.AddDays(2) }), HttpStatusCode.OK);
        var running = Assert.Single(grants, g => g.InForce);
        Assert.Equal(HttpStatusCode.OK, (await deputy.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ceo.PostAsync($"/api/documents/grants/{running.Id}/revoke", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await deputy.GetAsync(url)).StatusCode);

        // Taken out of the secret archive, it is an ordinary document again.
        await ReadAsync<DocumentDetails>(await ceo.PostAsJsonAsync($"{url}/secret", new { secret = false }), HttpStatusCode.OK);
        Assert.Equal(HttpStatusCode.OK, (await deputy.GetAsync(url)).StatusCode);
    }

    private async Task<(HttpClient Client, Guid Id)> DeputyAsync()
    {
        var (client, email) = await factory.NewUserWithEmailAsync("Admin", position: "Deputy");
        var id = await factory.WithDbAsync(db => db.Users.Where(u => u.Email == email).Select(u => u.Id).SingleAsync());
        return (client, id);
    }
}
