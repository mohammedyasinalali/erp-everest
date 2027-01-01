using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Everest.Api.Audit;
using Everest.Api.Auth;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Everest.Api.Tests;

[Collection(ApiCollection.Name)]
public class AuditTests(ApiFactory factory)
{
    private static async Task<List<AuditEntryDto>> LogAsync(HttpClient client, string query) =>
        (await client.GetFromJsonAsync<AuditPage>("/api/audit?" + query))!.Items;

    private static async Task<Guid> NewAgentAsync(HttpClient client, string name)
    {
        var created = await client.PostAsJsonAsync("/api/agents", new { marketId = Everest.Domain.Agents.Market.ArabId, fullName = name, country = "Turkey", city = "Istanbul", phone = "+90 1" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var json = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("id").GetGuid();
    }

    [Fact]
    public async Task Records_who_added_changed_and_opened_a_record()
    {
        var (manager, _) = await factory.NewUserWithEmailAsync("Staff", position: "MarketManager");
        var managerId = (await manager.GetFromJsonAsync<CurrentUser>("/api/auth/me"))!.Id;
        var id = await NewAgentAsync(manager, "قبل");
        var updated = await manager.PutAsJsonAsync($"/api/agents/{id}", new { fullName = "بعد", country = "Turkey", city = "Istanbul", phone = "+90 1" });
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await manager.GetAsync($"/api/agents/{id}")).StatusCode);

        var lines = await LogAsync(await factory.AdminAsync(), $"entityType=Agent&entityId={id}");
        Assert.Equal(["view", "update", "create"], lines.Select(l => l.Action));
        Assert.All(lines, l => Assert.Equal(managerId, l.UserId));
        Assert.All(lines, l => Assert.Equal("MarketManager", l.UserPosition));
        Assert.Equal("قبل", lines[2].Details!.Value.GetProperty("FullName").GetString());
        var change = lines[1].Details!.Value.GetProperty("FullName");
        Assert.Equal("قبل", change[0].GetString());
        Assert.Equal("بعد", change[1].GetString());
    }

    [Fact]
    public async Task Records_sign_ins_and_never_password_hashes()
    {
        var (client, _) = await factory.NewUserWithEmailAsync("Staff", position: "Marketing");
        var id = (await client.GetFromJsonAsync<CurrentUser>("/api/auth/me"))!.Id;
        var lines = await LogAsync(await factory.AdminAsync(), $"userId={id}");
        Assert.Contains(lines, l => l.Action == "sign_in");

        var all = await factory.WithDbAsync(db => db.AuditEntries.Where(a => a.Details != null).Select(a => a.Details!).ToListAsync());
        Assert.DoesNotContain(all, d => d.Contains("PasswordHash") || d.Contains("SecurityStamp") || d.Contains("AQAAAA"));
    }

    [Fact]
    public async Task Deputy_does_not_see_the_ceos_own_activity_and_staff_see_nothing()
    {
        var ceo = await factory.AdminAsync();
        var ceoAgent = await NewAgentAsync(ceo, "وكيل المدير");
        var deputy = await factory.NewUserAsync("Admin", position: "Deputy");
        var deputyAgent = await NewAgentAsync(deputy, "وكيل النائب");

        Assert.Empty(await LogAsync(deputy, $"entityType=Agent&entityId={ceoAgent}"));
        Assert.NotEmpty(await LogAsync(deputy, $"entityType=Agent&entityId={deputyAgent}"));
        Assert.NotEmpty(await LogAsync(ceo, $"entityType=Agent&entityId={ceoAgent}"));
        Assert.NotEmpty(await LogAsync(ceo, $"entityType=Agent&entityId={deputyAgent}"));

        var manager = await factory.NewMarketManagerAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.GetAsync("/api/audit")).StatusCode);
    }

    [Fact]
    public async Task Records_prints_and_deletes_and_what_is_opened_on_every_screen()
    {
        var ceo = await factory.AdminAsync();
        var deputy = await factory.NewUserAsync("Admin", position: "Deputy");
        var me = (await deputy.GetFromJsonAsync<CurrentUser>("/api/auth/me"))!.Id;

        // A deleted program and a deleted holiday leave what they were behind them.
        var program = await PartnersTests.ReadAsync<Everest.Api.Programs.ProgramRow>(await deputy.PostAsJsonAsync("/api/programs", new
        {
            universityId = await ProgramsTests.UniversityAsync(ceo), name = "برنامج للحذف", degree = "Bachelor", language = "English", annualFee = 1000, currency = "USD",
        }), HttpStatusCode.Created);
        Assert.Equal(HttpStatusCode.NoContent, (await deputy.DeleteAsync($"/api/programs/{program.Id}")).StatusCode);
        // One that students applied to stays.
        var applied = await PartnersTests.ApplicationAsync(ceo, await ProgramsTests.UniversityAsync(ceo));
        var used = await factory.WithDbAsync(db => db.Applications.Where(a => a.Id == applied.Application.Id).Select(a => a.ProgramId).SingleAsync());
        var refused = await deputy.DeleteAsync($"/api/programs/{used}");
        Assert.Equal((HttpStatusCode.Conflict, "in_use"), (refused.StatusCode, await PartnersTests.CodeAsync(refused)));
        var holiday = await PartnersTests.ReadAsync<Everest.Api.Calendar.HolidayDto>(
            await deputy.PostAsJsonAsync("/api/calendar/holidays", new { name = "عطلة للحذف", startsOn = "2031-05-01", endsOn = "2031-05-01" }), HttpStatusCode.Created);
        Assert.Equal(HttpStatusCode.NoContent, (await deputy.DeleteAsync($"/api/calendar/holidays/{holiday.Id}")).StatusCode);
        var deleted = await LogAsync(ceo, $"userId={me}&action=delete");
        Assert.Equal(["عطلة للحذف", "برنامج للحذف"], deleted.Select(l => l.Details!.Value.GetProperty("Name").GetString()));

        // The dashboard, a figure's details and the treasury: once, however often the open page reloads.
        foreach (var url in new[] { "/api/reports/management", "/api/reports/management", "/api/reports/management/profit", "/api/treasury", "/api/payroll/months/2026-11" })
        {
            Assert.Equal(HttpStatusCode.OK, (await deputy.GetAsync(url)).StatusCode);
        }

        // What wasn't found wasn't opened.
        Assert.Equal(HttpStatusCode.NotFound, (await deputy.GetAsync($"/api/grants/{Guid.NewGuid()}")).StatusCode);
        Assert.Equal(
            [("ManagementReport", null), ("ManagementReport", "profit"), ("PayrollMonth", "2026-11"), ("Treasury", (string?)null)],
            (await LogAsync(ceo, $"userId={me}&action=view")).Select(l => (l.EntityType!, l.EntityId)).Order());

        // R10-03: a print is told by the page: the record behind it, or the page alone.
        var id = Guid.NewGuid();
        foreach (var path in new[] { $"/payroll/payslips/{id}", "/treasury/budgets" })
        {
            Assert.Equal(HttpStatusCode.NoContent, (await deputy.PostAsJsonAsync("/api/audit/print", new { path })).StatusCode);
        }

        Assert.Equal(HttpStatusCode.BadRequest, (await deputy.PostAsJsonAsync("/api/audit/print", new { path = "/students?search=N1234567" })).StatusCode);
        var prints = await LogAsync(ceo, $"userId={me}&action=print");
        Assert.Equal([("/treasury/budgets", null), ($"/payroll/payslips/{id}", "Payslip")],
            prints.Select(l => (l.Details!.Value.GetProperty("page").GetString()!, l.EntityType)));
        Assert.Equal(id.ToString(), prints[1].EntityId);
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClient().PostAsJsonAsync("/api/audit/print", new { path = "/" })).StatusCode);

        // The log itself stays closed to everyone else, whoever they are.
        var marketing = await factory.NewUserAsync("Staff", position: "Marketing");
        Assert.Equal(HttpStatusCode.Forbidden, (await marketing.GetAsync("/api/audit")).StatusCode);
    }

    /// <summary>What a line says was taken: the record it belongs to, the file, and the record's name at the time.</summary>
    private static (string? Type, string? Id, string? File, string? Paper, string? Label) Taken(AuditEntryDto line)
    {
        string? Of(string name) =>
            line.Details is { ValueKind: JsonValueKind.Object } details && details.TryGetProperty(name, out var value) ? value.GetString() : null;
        return (line.EntityType, line.EntityId, Of("file"), Of("paper"), Of("label"));
    }

    [Fact]
    public async Task A_download_names_the_file_and_the_record_it_belongs_to()
    {
        var ceo = await factory.AdminAsync();
        var deputy = await factory.NewUserAsync("Admin", position: "Deputy");
        var me = (await deputy.GetFromJsonAsync<CurrentUser>("/api/auth/me"))!.Id;

        // A student's paper, alone and in the zip of them all.
        var created = await ceo.PostAsJsonAsync("/api/students",
            new { firstName = "طالب", lastName = "السجل", passportNumber = TestPapers.NewPassport(), passportCountry = "SY" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var profile = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        var studentId = profile.RootElement.GetProperty("id").GetGuid();
        var code = profile.RootElement.GetProperty("code").GetString()!;
        await TestPapers.UploadAsync(ceo, $"/api/students/{studentId}", "Passport");
        var passport = await factory.WithDbAsync(db => db.StudentFiles.Where(f => f.StudentId == studentId).Select(f => f.FileId).SingleAsync());

        // A receipt an agent sent for a student, the agent's own paper, and the agent's report.
        var scenario = await AgentScenario.CreateAsync(factory, "وكيل السجل");
        var payer = await factory.WithDbAsync(db => db.PaymentReceipts.Where(r => r.Id == scenario.PendingReceiptId)
            .Select(r => new { r.Installment.Enrollment.StudentId, r.Installment.Enrollment.Student.FullName }).SingleAsync());
        var paper = await factory.WithDbAsync(db => db.AgentDocuments.Where(d => d.AgentId == scenario.AgentId)
            .Select(d => new { d.FileId, Name = d.File.FileName, Type = d.Type.ToString() }).FirstAsync());

        // A company contract in the archive, and the proof of a money movement.
        var contract = await DocumentScenario.CompanyContractAsync(factory, "عقد السجل");
        var safe = await TreasuryTests.LocationAsync(ceo, me, 0);
        var receipt = await TreasuryTests.MoveAsync(ceo, TreasuryTests.Form("Receipt", to: safe.Id, amount: 10, exception: null, file: true));

        foreach (var url in new[]
                 {
                     $"/api/files/{passport}", $"/api/students/{studentId}/papers.zip", $"/api/files/{scenario.PendingReceiptFileId}?download=true",
                     $"/api/files/{paper.FileId}", $"/api/agents/{scenario.AgentId}/report", $"/api/files/{contract.FileId}",
                     $"/api/files/{receipt.EvidenceFileId}",
                 })
        {
            Assert.Equal(HttpStatusCode.OK, (await deputy.GetAsync(url)).StatusCode);
        }

        var taken = (await LogAsync(ceo, $"userId={me}&action=download")).Select(Taken).ToList();
        Assert.Equal(7, taken.Count);
        // Every line is a record's: none is a bare file id.
        Assert.DoesNotContain(taken, t => t.Type == "File");
        Assert.Contains(("Student", studentId.ToString(), "scan.pdf", "Passport", $"طالب السجل · {code}"), taken);
        Assert.Contains(("Student", studentId.ToString(), $"{code}.zip", (string?)null, $"طالب السجل · {code}"), taken);
        Assert.Contains(taken, t => (t.Type, t.Id, t.File, t.Paper) == ("Student", payer.StudentId.ToString(), "decont.pdf", "PaymentReceipt")
                                    && t.Label!.StartsWith(payer.FullName, StringComparison.Ordinal));
        Assert.Contains(("Agent", scenario.AgentId.ToString(), paper.Name, paper.Type, "وكيل السجل"), taken);
        Assert.Contains(("Agent", scenario.AgentId.ToString(), (string?)null, "Report", "وكيل السجل"), taken);
        // An archived document's file goes by the name it is handed out under.
        Assert.Contains(taken, t => (t.Type, t.Id, t.Paper) == ("Document", contract.Id.ToString(), "v1")
                                    && System.Text.RegularExpressions.Regex.IsMatch(t.File!, "^DOC-[0-9]{6}_v1_Company_[0-9]{4}-[0-9]{2}-[0-9]{2}[.]pdf$")
                                    && t.Label == $"{t.File![..10]} · عقد السجل");
        Assert.Contains(("CashLocation", safe.Id.ToString(), "proof.pdf", "MovementProof", safe.Name), taken);

        // So the record's own lines hold who took its files, and which stored file each was.
        var ofStudent = await LogAsync(ceo, $"entityType=Student&entityId={studentId}&action=download");
        Assert.Equal(2, ofStudent.Count);
        Assert.All(ofStudent, l => Assert.Equal(me, l.UserId));
        Assert.Equal(passport.ToString(), ofStudent.Single(l => Taken(l).File == "scan.pdf").Details!.Value.GetProperty("fileId").GetString());
        Assert.False(ofStudent.Single(l => Taken(l).File != "scan.pdf").Details!.Value.TryGetProperty("fileId", out _));
    }

    [Fact]
    public async Task A_secret_documents_title_stays_out_of_the_log()
    {
        var ceo = await factory.AdminAsync();
        var ceoId = (await ceo.GetFromJsonAsync<CurrentUser>("/api/auth/me"))!.Id;
        var contract = await DocumentScenario.CompanyContractAsync(factory, "اتفاق سري جداً");
        await factory.WithDbAsync(db => db.Documents.Where(d => d.Id == contract.Id).ExecuteUpdateAsync(s => s.SetProperty(d => d.IsSecret, true)));
        await factory.WithDbAsync(db => db.StoredFiles.Where(f => f.Id == contract.FileId).ExecuteUpdateAsync(s => s.SetProperty(f => f.FileName, "اتفاق سري.pdf")));

        Assert.Equal(HttpStatusCode.OK, (await ceo.GetAsync($"/api/files/{contract.FileId}")).StatusCode);
        var line = Taken(Assert.Single(await LogAsync(ceo, $"userId={ceoId}&entityType=Document&entityId={contract.Id}&action=download")));
        // Neither its title nor the name its file was uploaded with: the code, and the name the file is handed out under.
        Assert.Matches("^DOC-[0-9]{6}$", line.Label);
        Assert.Matches($"^{line.Label}_v1_Company_[0-9]{{4}}-[0-9]{{2}}-[0-9]{{2}}[.]pdf$", line.File);
    }

    [Fact]
    public async Task A_file_on_no_record_is_logged_by_its_own_name()
    {
        var ceo = await factory.AdminAsync();
        var fileId = await factory.WithServicesAsync(async services =>
        {
            var key = $"test/{Guid.NewGuid():N}.pdf";
            await services.GetRequiredService<Everest.Infrastructure.Files.IFileStorage>().SaveAsync(key, new MemoryStream(DocumentScenario.Pdf));
            var file = new Everest.Domain.Files.StoredFile("loose.pdf", "application/pdf", DocumentScenario.Pdf.Length, key);
            var db = services.GetRequiredService<Everest.Infrastructure.Persistence.EverestDbContext>();
            db.StoredFiles.Add(file);
            await db.SaveChangesAsync();
            return file.Id;
        });

        Assert.Equal(HttpStatusCode.OK, (await ceo.GetAsync($"/api/files/{fileId}")).StatusCode);
        var line = Taken(Assert.Single(await LogAsync(ceo, $"entityType=File&entityId={fileId}&action=download")));
        Assert.Equal(("loose.pdf", null, null), (line.File, line.Paper, line.Label));
    }

    [Fact]
    public async Task A_records_lines_are_found_under_either_name_the_log_writes_it_by()
    {
        var ceo = await factory.AdminAsync();
        var application = (await PartnersTests.ApplicationAsync(ceo, await ProgramsTests.UniversityAsync(ceo))).Application.Id;
        Assert.Equal(HttpStatusCode.OK, (await ceo.GetAsync($"/api/applications/{application}")).StatusCode);

        // Saving writes a line under the record's own name, opening it under its page's: one record, and its lines are
        // all of them whichever name asks (R10-03).
        foreach (var name in new[] { "Application", "StudentApplication" })
        {
            var lines = await LogAsync(ceo, $"entityType={name}&entityId={application}");
            Assert.Contains(lines, l => l.Action == "create");
            Assert.Contains(lines, l => l.Action == "view");
        }

        // The same for a file: stored under one name, taken under the other.
        var fileId = await factory.WithServicesAsync(async services =>
        {
            var key = $"test/{Guid.NewGuid():N}.pdf";
            await services.GetRequiredService<Everest.Infrastructure.Files.IFileStorage>().SaveAsync(key, new MemoryStream(DocumentScenario.Pdf));
            var file = new Everest.Domain.Files.StoredFile("loose.pdf", "application/pdf", DocumentScenario.Pdf.Length, key);
            var db = services.GetRequiredService<Everest.Infrastructure.Persistence.EverestDbContext>();
            db.StoredFiles.Add(file);
            await db.SaveChangesAsync();
            return file.Id;
        });
        Assert.Equal(HttpStatusCode.OK, (await ceo.GetAsync($"/api/files/{fileId}")).StatusCode);
        foreach (var name in new[] { "File", "StoredFile" })
        {
            var lines = await LogAsync(ceo, $"entityType={name}&entityId={fileId}");
            Assert.Contains(lines, l => l.Action == "create");
            Assert.Contains(lines, l => l.Action == "download");
        }

        // Narrowed by the kind alone, it is the same: both names' lines.
        var ofKind = await LogAsync(ceo, "entityType=Application");
        Assert.Contains(ofKind, l => l.EntityType == "StudentApplication" && l.EntityId == application.ToString());
    }

    [Fact]
    public async Task The_log_lists_the_accounts_it_is_filtered_by()
    {
        var ceo = await factory.AdminAsync();
        var ceoId = (await ceo.GetFromJsonAsync<CurrentUser>("/api/auth/me"))!.Id;
        var deputy = await factory.NewUserAsync("Admin", position: "Deputy");
        var deputyId = (await deputy.GetFromJsonAsync<CurrentUser>("/api/auth/me"))!.Id;
        var scenario = await AgentScenario.CreateAsync(factory);
        var agent = await factory.NewUserAsync("Agent", agentId: scenario.AgentId);
        var agentUser = (await agent.GetFromJsonAsync<CurrentUser>("/api/auth/me"))!.Id;

        async Task<List<(Guid Id, string? Position, bool Agent)>> AccountsAsync(HttpClient client)
        {
            var response = await client.GetAsync("/api/audit/accounts");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.All(json.RootElement.EnumerateArray(), a => Assert.False(string.IsNullOrWhiteSpace(a.GetProperty("name").GetString())));
            return json.RootElement.EnumerateArray()
                .Select(a => (a.GetProperty("id").GetGuid(), a.GetProperty("position").GetString(), a.GetProperty("agent").GetBoolean())).ToList();
        }

        var all = await AccountsAsync(ceo);
        Assert.Contains((ceoId, "Ceo", false), all);
        Assert.Contains((deputyId, "Deputy", false), all);
        Assert.Contains((agentUser, null, true), all);

        // The deputy isn't offered the CEO's account: its lines aren't theirs to read.
        var forDeputy = await AccountsAsync(deputy);
        Assert.DoesNotContain(forDeputy, a => a.Id == ceoId);
        Assert.Contains((deputyId, "Deputy", false), forDeputy);
        Assert.Contains((agentUser, null, true), forDeputy);
        Assert.Equal(all.Count(a => a.Position != "Ceo"), forDeputy.Count);

        var marketing = await factory.NewUserAsync("Staff", position: "Marketing");
        Assert.Equal(HttpStatusCode.Forbidden, (await marketing.GetAsync("/api/audit/accounts")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await agent.GetAsync("/api/audit/accounts")).StatusCode);
    }

    [Fact]
    public async Task The_database_refuses_to_change_or_delete_the_log()
    {
        await NewAgentAsync(await factory.AdminAsync(), "أي وكيل");
        await Assert.ThrowsAnyAsync<Exception>(() => factory.WithDbAsync(db =>
            db.Database.ExecuteSqlRawAsync("UPDATE audit_entries SET action = 'x'")));
        await Assert.ThrowsAnyAsync<Exception>(() => factory.WithDbAsync(db =>
            db.Database.ExecuteSqlRawAsync("DELETE FROM audit_entries")));
    }
}
