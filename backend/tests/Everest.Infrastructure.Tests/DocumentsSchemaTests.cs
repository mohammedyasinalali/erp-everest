using Everest.Domain.Agents;
using Everest.Domain.Documents;
using Everest.Domain.Employees;
using Everest.Domain.Files;
using Everest.Infrastructure.Identity;
using Everest.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Everest.Infrastructure.Tests;

[Collection(DatabaseCollection.Name)]
public class DocumentsSchemaTests(DatabaseFixture fixture)
{
    private static readonly DateOnly Start = new(2026, 1, 1);
    private static readonly DateOnly End = new(2026, 12, 31);

    private static StoredFile NewFile() => new("contract.pdf", "application/pdf", 100, $"documents/{Guid.NewGuid():N}.pdf");

    private static async Task<Guid> NewUserAsync(EverestDbContext db)
    {
        var name = $"{Guid.NewGuid():N}@everest.test";
        var user = new ApplicationUser { Id = Guid.NewGuid(), UserName = name, Email = name, FullName = "لينا" };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user.Id;
    }

    private async Task<Document> NewDocumentAsync()
    {
        await using var db = fixture.CreateContext();
        var document = Document.ForParty(DocumentCategory.Company, "عقد إيجار", "شركة العقارات");
        document.AddVersion(Start, End, NewFile(), await NewUserAsync(db));
        db.Documents.Add(document);
        await db.SaveChangesAsync();
        return document;
    }

    private async Task<Agent> NewAgentAsync(params (AgentDocumentType Type, string Title)[] papers)
    {
        await using var db = fixture.CreateContext();
        var agent = new Agent($"وكيل {Guid.NewGuid():N}", "Turkey", "Istanbul", "+90");
        agent.SetContract(Start, End);
        db.Agents.Add(agent);
        foreach (var (type, title) in papers)
        {
            db.AgentDocuments.Add(new AgentDocument(agent, type, title, NewFile()));
            await db.SaveChangesAsync();
        }

        await db.SaveChangesAsync();
        return agent;
    }

    private async Task AssertViolatesAsync(string constraint, FormattableString sql)
    {
        await using var db = fixture.CreateContext();
        var ex = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlAsync(sql));
        Assert.Equal(constraint, ex.ConstraintName);
    }

    [Fact]
    public async Task Document_with_versions_round_trips()
    {
        var id = (await NewDocumentAsync()).Id;
        await using var db = fixture.CreateContext();
        var document = await db.Documents.Include(d => d.Versions).SingleAsync(d => d.Id == id);
        document.AddVersion(End, null, NewFile(), document.Current.UploadedById);
        await db.SaveChangesAsync();

        await using var read = fixture.CreateContext();
        var loaded = await read.Documents.Include(d => d.Versions).SingleAsync(d => d.Id == id);
        Assert.Equal(2, loaded.Versions.Count);
        Assert.Null(loaded.Current.EndsOn);
    }

    [Theory]
    [InlineData("Employee")]
    [InlineData("University")]
    [InlineData("CompanyInfo")]
    public async Task Party_must_match_the_category(string category)
    {
        var id = (await NewDocumentAsync()).Id;
        await AssertViolatesAsync("ck_documents_party", $"UPDATE documents SET category = {category} WHERE id = {id}");
    }

    [Fact]
    public async Task Agent_papers_cannot_be_stored_as_documents()
    {
        var id = (await NewDocumentAsync()).Id;
        await AssertViolatesAsync("ck_documents_party", $"UPDATE documents SET category = 'Agent' WHERE id = {id}");
    }

    [Fact]
    public async Task Version_cannot_end_before_it_starts()
    {
        var id = (await NewDocumentAsync()).Id;
        await AssertViolatesAsync(
            "ck_document_versions_dates", $"UPDATE document_versions SET ends_on = starts_on - 1 WHERE document_id = {id}");
    }

    [Fact]
    public async Task Archive_details_are_all_or_nothing()
    {
        var id = (await NewDocumentAsync()).Id;
        await AssertViolatesAsync("ck_documents_archive", $"UPDATE documents SET archived_at = now() WHERE id = {id}");
    }

    [Fact]
    public async Task Version_numbers_are_unique()
    {
        var id = (await NewDocumentAsync()).Id;
        var file = NewFile();
        await using (var db = fixture.CreateContext())
        {
            db.Add(file);
            await db.SaveChangesAsync();
        }

        await AssertViolatesAsync(
            "ix_document_versions_document_id_number",
            $"INSERT INTO document_versions (id, document_id, number, starts_on, file_id, uploaded_by_id, created_at, updated_at) SELECT {Guid.NewGuid()}, document_id, number, starts_on, {file.Id}, uploaded_by_id, now(), now() FROM document_versions WHERE document_id = {id}");
    }

    public static TheoryData<string, string> Races => new()
    {
        { "upload", "upload" }, { "archive", "upload" }, { "archive", "edit" }, { "upload", "edit" }, { "edit", "edit" }, { "edit", "archive" },
    };

    [Theory]
    [MemberData(nameof(Races))]
    public async Task Two_changes_at_once_never_both_succeed(string first, string second)
    {
        var id = (await NewDocumentAsync()).Id;
        await using var a = fixture.CreateContext();
        await using var b = fixture.CreateContext();
        var one = await a.Documents.Include(d => d.Versions).SingleAsync(d => d.Id == id);
        var two = await b.Documents.Include(d => d.Versions).SingleAsync(d => d.Id == id);

        static void Change(Document document, string change, int day)
        {
            switch (change)
            {
                case "upload":
                    document.AddVersion(Start, null, NewFile(), document.Current.UploadedById);
                    break;
                case "archive":
                    document.Archive(document.Current.UploadedById, "غلط", DateTimeOffset.UtcNow);
                    break;
                default:
                    document.Edit(document.Title, Start, End.AddDays(day));
                    break;
            }
        }

        Change(one, first, 1);
        Change(two, second, 2);
        await a.SaveChangesAsync();

        // A stale row version, or the unique version number: whichever the database checks first.
        await Assert.ThrowsAnyAsync<DbUpdateException>(() => b.SaveChangesAsync());
    }

    [Fact]
    public async Task File_belongs_to_one_version()
    {
        var one = await NewDocumentAsync();
        var two = await NewDocumentAsync();
        await AssertViolatesAsync(
            "ix_document_versions_file_id",
            $"UPDATE document_versions SET file_id = {one.Current.FileId} WHERE document_id = {two.Id}");
    }

    [Fact]
    public async Task Employee_with_a_document_cannot_be_deleted()
    {
        await using var db = fixture.CreateContext();
        var employee = new Employee("خالد", "محاسب", Department.Finance, "+90", Start);
        var document = Document.ForEmployee("عقد عمل", employee);
        document.AddVersion(Start, End, NewFile(), await NewUserAsync(db));
        db.Add(document);
        await db.SaveChangesAsync();

        await AssertViolatesAsync("fk_documents_employees_employee_id", $"DELETE FROM employees WHERE id = {employee.Id}");
    }

    [Fact]
    public async Task Index_shows_the_current_version_once()
    {
        var id = (await NewDocumentAsync()).Id;
        await using (var db = fixture.CreateContext())
        {
            var document = await db.Documents.Include(d => d.Versions).SingleAsync(d => d.Id == id);
            document.AddVersion(End, null, NewFile(), document.Current.UploadedById);
            await db.SaveChangesAsync();
        }

        await using var read = fixture.CreateContext();
        var row = await read.DocumentIndex.SingleAsync(r => r.Id == id);
        Assert.Equal(DocumentIndexRow.DocumentSource, row.Source);
        Assert.Equal("شركة العقارات", row.Party);
        Assert.Equal(End, row.StartsOn);
        Assert.Null(row.EndsOn);
    }

    [Fact]
    public async Task Index_shows_the_newest_agency_contract_with_the_agents_dates()
    {
        var agent = await NewAgentAsync((AgentDocumentType.AgencyContract, "القديم"), (AgentDocumentType.AgencyContract, "الجديد"));

        await using var read = fixture.CreateContext();
        var row = await read.DocumentIndex.SingleAsync(r => r.Party == agent.FullName);
        Assert.Equal(DocumentIndexRow.AgentSource, row.Source);
        Assert.Equal(DocumentCategory.Agent, row.Category);
        Assert.Equal("الجديد", row.Title);
        Assert.Equal(Start, row.StartsOn);
        Assert.Equal(End, row.EndsOn);
    }

    [Fact]
    public async Task Index_keeps_every_payout_receipt_under_handovers_without_dates()
    {
        var agent = await NewAgentAsync((AgentDocumentType.PayoutReceipt, "1"), (AgentDocumentType.PayoutReceipt, "2"));

        await using var read = fixture.CreateContext();
        var rows = await read.DocumentIndex.Where(r => r.Party == agent.FullName).ToListAsync();
        Assert.Equal(2, rows.Count);
        Assert.All(rows, r => Assert.Equal(DocumentCategory.Handover, r.Category));
        Assert.All(rows, r => Assert.Null(r.EndsOn));
    }

    [Theory]
    [InlineData("أحمدُ جامعة", "احمد جامعه")]
    [InlineData("إسراء آدم مصطفى", "اسراء ادم مصطفي")]
    [InlineData("عقـــد ABC", "عقد abc")]
    public async Task Search_text_ignores_arabic_spelling_variants(string input, string expected)
    {
        await using var db = fixture.CreateContext();
        var result = await db.Database.SqlQuery<string>($"SELECT everest_normalize({input}) AS \"Value\"").SingleAsync();
        Assert.Equal(expected, result);
    }
}
