using Everest.Domain.Common;
using Everest.Domain.Employees;
using Everest.Domain.Files;
using Everest.Domain.Universities;

namespace Everest.Domain.Documents;

/// <summary>A company document and its versions. Never deleted: mistakes are archived.</summary>
public class Document : Entity
{
    private readonly List<DocumentVersion> _versions = [];

    public DocumentCategory Category { get; private set; }

    public string Title { get; private set; } = null!;

    public Guid? EmployeeId { get; private set; }

    public Employee? Employee { get; private set; }

    public Guid? UniversityId { get; private set; }

    public University? University { get; private set; }

    /// <summary>The other side, for companies and handovers.</summary>
    public string? PartyName { get; private set; }

    public DateTimeOffset? ArchivedAt { get; private set; }

    public Guid? ArchivedById { get; private set; }

    public string? ArchiveReason { get; private set; }

    public IReadOnlyCollection<DocumentVersion> Versions => _versions;

    public bool IsArchived => ArchivedAt is not null;

    /// <summary>The newest version. Versions must be loaded.</summary>
    public DocumentVersion Current =>
        _versions.MaxBy(v => v.Number) ?? throw new DomainException("The document has no version.");

    private Document()
    {
    }

    private Document(DocumentCategory category, string title)
    {
        Category = category;
        Title = Guard.Required(title, nameof(Title));
    }

    public static Document ForEmployee(string title, Employee employee) =>
        new(DocumentCategory.Employee, title) { Employee = employee, EmployeeId = employee.Id };

    public static Document ForUniversity(string title, University university) =>
        new(DocumentCategory.University, title) { University = university, UniversityId = university.Id };

    public static Document ForParty(DocumentCategory category, string title, string party)
    {
        if (category is not (DocumentCategory.Company or DocumentCategory.Handover))
        {
            throw new DomainException("Only company documents and handovers have a free-text party.");
        }

        return new(category, title) { PartyName = Guard.Required(party, nameof(PartyName)) };
    }

    public static Document ForCompany(string title) => new(DocumentCategory.CompanyInfo, title);

    public DocumentVersion AddVersion(DateOnly startsOn, DateOnly? endsOn, StoredFile file, Guid uploadedById)
    {
        RequireNotArchived();
        var number = _versions.Count == 0 ? 1 : Current.Number + 1;
        var version = new DocumentVersion(this, number, startsOn, endsOn, file, uploadedById);
        _versions.Add(version);
        return version;
    }

    /// <summary>Corrects a typing mistake. The file itself only changes with a new version.</summary>
    public void Edit(string title, DateOnly startsOn, DateOnly? endsOn)
    {
        RequireNotArchived();
        var newTitle = Guard.Required(title, nameof(Title));
        Current.SetDates(startsOn, endsOn);
        Title = newTitle;
    }

    public void Archive(Guid byId, string reason, DateTimeOffset at)
    {
        RequireNotArchived();
        ArchiveReason = Guard.Required(reason, nameof(ArchiveReason));
        ArchivedById = byId;
        ArchivedAt = at;
    }

    public void Restore()
    {
        ArchivedAt = null;
        ArchivedById = null;
        ArchiveReason = null;
    }

    private void RequireNotArchived()
    {
        if (IsArchived)
        {
            throw new DomainException("The document is archived.");
        }
    }
}
