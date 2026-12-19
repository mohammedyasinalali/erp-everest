using Everest.Domain.Common;

namespace Everest.Domain.Documents;

public enum DocumentLinkKind
{
    Student,
}

/// <summary>One record a document belongs to. A receipt for forty students is one document with forty links (R10-01).</summary>
public class DocumentLink : Entity
{
    public Guid DocumentId { get; private set; }

    public Document Document { get; private set; } = null!;

    public DocumentLinkKind Kind { get; private set; }

    public Guid TargetId { get; private set; }

    public Guid CreatedById { get; private set; }

    private DocumentLink()
    {
    }

    internal DocumentLink(Document document, DocumentLinkKind kind, Guid targetId, Guid createdById)
    {
        Document = document;
        DocumentId = document.Id;
        Kind = kind;
        TargetId = targetId;
        CreatedById = createdById;
    }
}
