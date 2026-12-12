using Everest.Domain.Common;
using Everest.Domain.Documents;
using Everest.Domain.Employees;
using Everest.Domain.Files;
using Everest.Domain.Universities;

namespace Everest.Domain.Tests;

public class DocumentTests
{
    private static readonly DateOnly Today = new(2026, 11, 16);
    private static readonly Guid User = Guid.NewGuid();

    private static StoredFile File() => new("contract.pdf", "application/pdf", 1024, $"documents/{Guid.NewGuid()}");

    private static Document WithVersion()
    {
        var document = Document.ForParty(DocumentCategory.Company, "عقد إيجار", "شركة العقارات");
        document.AddVersion(Today, Today.AddYears(1), File(), User);
        return document;
    }

    [Fact]
    public void Newest_version_is_the_current_one()
    {
        var document = WithVersion();
        var second = document.AddVersion(Today.AddYears(1), Today.AddYears(2), File(), User);

        Assert.Equal([1, 2], document.Versions.Select(v => v.Number).Order());
        Assert.Same(second, document.Current);
    }

    [Fact]
    public void Version_cannot_end_before_it_starts() =>
        Assert.Throws<DomainException>(() => WithVersion().AddVersion(Today, Today.AddDays(-1), File(), User));

    [Fact]
    public void Version_may_start_and_end_on_the_same_day() =>
        Assert.Equal(Today, WithVersion().AddVersion(Today, Today, File(), User).EndsOn);

    [Theory]
    [InlineData(DocumentCategory.Agent)]
    [InlineData(DocumentCategory.Employee)]
    [InlineData(DocumentCategory.University)]
    [InlineData(DocumentCategory.CompanyInfo)]
    public void A_free_text_party_is_only_for_companies_and_handovers(DocumentCategory category) =>
        Assert.Throws<DomainException>(() => Document.ForParty(category, "عنوان", "طرف"));

    [Fact]
    public void Party_is_required() =>
        Assert.Throws<DomainException>(() => Document.ForParty(DocumentCategory.Handover, "محضر", " "));

    [Fact]
    public void Linked_documents_carry_their_employee_or_university()
    {
        var employee = new Employee("خالد", "محاسب", Department.Finance, "+90", Today);
        var university = new University("Medipol", "Turkey");

        Assert.Equal(employee.Id, Document.ForEmployee("عقد عمل", employee).EmployeeId);
        Assert.Equal(university.Id, Document.ForUniversity("اتفاقية", university).UniversityId);
        Assert.Equal(DocumentCategory.CompanyInfo, Document.ForCompany("ملف الشركة").Category);
    }

    [Fact]
    public void Edit_changes_the_title_and_current_dates_only()
    {
        var document = WithVersion();
        document.AddVersion(Today.AddYears(1), null, File(), User);

        document.Edit("عقد جديد", Today.AddDays(2), Today.AddDays(9));

        Assert.Equal("عقد جديد", document.Title);
        Assert.Equal(Today.AddDays(2), document.Current.StartsOn);
        Assert.Equal(Today.AddDays(9), document.Current.EndsOn);
        Assert.Equal(Today, document.Versions.Single(v => v.Number == 1).StartsOn);
    }

    [Fact]
    public void Edit_cannot_end_before_it_starts() =>
        Assert.Throws<DomainException>(() => WithVersion().Edit("عقد", Today, Today.AddDays(-1)));

    [Fact]
    public void Archiving_needs_a_reason() =>
        Assert.Throws<DomainException>(() => WithVersion().Archive(User, " ", TestData.Now));

    [Fact]
    public void Archived_document_cannot_change_until_restored()
    {
        var document = WithVersion();
        document.Archive(User, "رُفع بالغلط", TestData.Now);

        Assert.True(document.IsArchived);
        Assert.Throws<DomainException>(() => document.AddVersion(Today, null, File(), User));
        Assert.Throws<DomainException>(() => document.Edit("عنوان", Today, null));

        document.Restore();

        Assert.False(document.IsArchived);
        Assert.Null(document.ArchiveReason);
        Assert.Null(document.ArchivedById);
        document.Edit("عنوان", Today, null);
    }

    [Theory]
    [InlineData(-1, DocumentState.Ended)]
    [InlineData(0, DocumentState.EndingSoon)]
    [InlineData(30, DocumentState.EndingSoon)]
    [InlineData(31, DocumentState.Active)]
    public void State_follows_the_end_date(int days, DocumentState expected) =>
        Assert.Equal(expected, DocumentStates.Of(Today.AddDays(days), Today));

    [Fact]
    public void No_end_date_means_open() => Assert.Equal(DocumentState.Open, DocumentStates.Of(null, Today));
}
