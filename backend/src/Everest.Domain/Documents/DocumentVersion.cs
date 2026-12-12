using Everest.Domain.Common;
using Everest.Domain.Files;

namespace Everest.Domain.Documents;

/// <summary>One uploaded copy of a document. Renewing adds a version; older ones are kept.</summary>
public class DocumentVersion : Entity
{
    public Guid DocumentId { get; private set; }

    public Document Document { get; private set; } = null!;

    public int Number { get; private set; }

    public DateOnly StartsOn { get; private set; }

    /// <summary>Null when the document doesn't expire.</summary>
    public DateOnly? EndsOn { get; private set; }

    public Guid FileId { get; private set; }

    public StoredFile File { get; private set; } = null!;

    public Guid UploadedById { get; private set; }

    private DocumentVersion()
    {
    }

    internal DocumentVersion(Document document, int number, DateOnly startsOn, DateOnly? endsOn, StoredFile file, Guid uploadedById)
    {
        SetDates(startsOn, endsOn);
        Document = document;
        DocumentId = document.Id;
        Number = number;
        File = file;
        FileId = file.Id;
        UploadedById = uploadedById;
    }

    internal void SetDates(DateOnly startsOn, DateOnly? endsOn)
    {
        if (endsOn < startsOn)
        {
            throw new DomainException("The end date must be on or after the start date.");
        }

        StartsOn = startsOn;
        EndsOn = endsOn;
    }
}
