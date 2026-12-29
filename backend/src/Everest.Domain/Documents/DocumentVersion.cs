using Everest.Domain.Common;
using Everest.Domain.Files;

namespace Everest.Domain.Documents;

/// <summary>One uploaded copy of a document. Renewing adds a version; older ones are kept.</summary>
public class DocumentVersion : Entity
{
    public const int MaxUrlLength = 1000;

    public Guid DocumentId { get; private set; }

    public Document Document { get; private set; } = null!;

    public int Number { get; private set; }

    public DateOnly StartsOn { get; private set; }

    /// <summary>Null when the document doesn't expire.</summary>
    public DateOnly? EndsOn { get; private set; }

    /// <summary>Null when the version is a link to cloud storage.</summary>
    public Guid? FileId { get; private set; }

    public StoredFile? File { get; private set; }

    /// <summary>Where the version is kept when it was not uploaded here.</summary>
    public string? ExternalUrl { get; private set; }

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

    internal DocumentVersion(Document document, int number, DateOnly startsOn, DateOnly? endsOn, string url, Guid uploadedById)
    {
        if (!Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
        {
            throw new DomainException("The link must be a full https address.");
        }

        if (uri.AbsoluteUri.Length > MaxUrlLength)
        {
            throw new DomainException("The link is too long.");
        }

        SetDates(startsOn, endsOn);
        Document = document;
        DocumentId = document.Id;
        Number = number;
        ExternalUrl = uri.AbsoluteUri;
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
