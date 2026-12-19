using Everest.Domain.Documents;

namespace Everest.Infrastructure.Persistence;

/// <summary>
/// A row of the document_index view: the current version of every company document and agent paper,
/// so the list can search, sort and page over both.
/// </summary>
public class DocumentIndexRow
{
    public const string DocumentSource = "document";
    public const string AgentSource = "agent";

    public string Source { get; private set; } = null!;

    public Guid Id { get; private set; }

    public DocumentCategory Category { get; private set; }

    public string Title { get; private set; } = null!;

    public string? Party { get; private set; }

    public DateOnly? StartsOn { get; private set; }

    public DateOnly? EndsOn { get; private set; }

    /// <summary>Null when the current version is a link to cloud storage.</summary>
    public Guid? FileId { get; private set; }

    public Guid? UploadedById { get; private set; }

    public DateTimeOffset UploadedAt { get; private set; }

    public DateTimeOffset? ArchivedAt { get; private set; }

    /// <summary>Title and party, normalized by <see cref="EverestDbContext.Normalize"/>.</summary>
    public string SearchText { get; private set; } = null!;
}
