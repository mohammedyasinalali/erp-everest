using Everest.Domain.Common;
using Everest.Domain.Employees;
using Everest.Domain.Files;
using Everest.Domain.Universities;

namespace Everest.Domain.Documents;

/// <summary>A company document and its versions. Never deleted: mistakes are archived.</summary>
public class Document : Entity
{
    private readonly List<DocumentVersion> _versions = [];
    private readonly List<DocumentLink> _links = [];

    /// <summary>Given by the database; shown as <see cref="Code"/>.</summary>
    public long Number { get; private set; }

    public string Code => $"DOC-{Number:D6}";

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

    /// <summary>The department of whoever added it: its manager may archive it (R10-02). Null for older documents.</summary>
    public Department? Department { get; private set; }

    /// <summary>In the secret archive: the CEO alone, and whoever the CEO names for a time (R10-02).</summary>
    public bool IsSecret { get; private set; }

    public IReadOnlyCollection<DocumentVersion> Versions => _versions;

    /// <summary>What the document belongs to: one receipt can cover many students (R10-01).</summary>
    public IReadOnlyCollection<DocumentLink> Links => _links;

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

    /// <summary>A receipt or proof that stands for many records: what it covers is in its links.</summary>
    public static Document Receipt(string title) => new(DocumentCategory.Receipt, title);

    public void OwnedBy(Department? department) => Department = department;

    public DocumentVersion AddVersion(DateOnly startsOn, DateOnly? endsOn, StoredFile file, Guid uploadedById)
    {
        RequireNotArchived();
        var version = new DocumentVersion(this, NextNumber(), startsOn, endsOn, file, uploadedById);
        _versions.Add(version);
        return version;
    }

    /// <summary>A version kept elsewhere: a link to cloud storage instead of an uploaded file.</summary>
    public DocumentVersion AddLinkedVersion(DateOnly startsOn, DateOnly? endsOn, string url, Guid uploadedById)
    {
        RequireNotArchived();
        var version = new DocumentVersion(this, NextNumber(), startsOn, endsOn, url, uploadedById);
        _versions.Add(version);
        return version;
    }

    private int NextNumber() => _versions.Count == 0 ? 1 : Current.Number + 1;

    /// <summary>Links must be loaded. Linking twice changes nothing; returns whether it was added.</summary>
    public bool LinkTo(DocumentLinkKind kind, Guid targetId, Guid byId)
    {
        RequireNotArchived();
        if (_links.Any(l => l.Kind == kind && l.TargetId == targetId))
        {
            return false;
        }

        _links.Add(new DocumentLink(this, kind, targetId, byId));
        return true;
    }

    public bool Unlink(Guid linkId)
    {
        RequireNotArchived();
        return _links.RemoveAll(l => l.Id == linkId) > 0;
    }

    public void SetSecret(bool secret) => IsSecret = secret;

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
