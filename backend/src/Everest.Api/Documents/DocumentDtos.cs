using Everest.Api.Common;
using Everest.Domain.Agents;
using Everest.Domain.Documents;

namespace Everest.Api.Documents;

/// <param name="Source">"document", or "agent" for an agent's paper.</param>
/// <param name="DaysLeft">Days until the end date, negative once ended; null without one.</param>
public record DocumentItem(
    string Source,
    Guid Id,
    DocumentCategory Category,
    string Title,
    string? Party,
    DateOnly? StartsOn,
    DateOnly? EndsOn,
    DocumentState State,
    int? DaysLeft);

public record DocumentPage(List<DocumentItem> Items, int Total, int Page, int PageSize);

/// <param name="StartsOn">Null for an agent's old papers, which have no dates of their own.</param>
public record DocumentVersionRow(FileDto File, DateOnly? StartsOn, DateOnly? EndsOn, DateTimeOffset UploadedAt);

/// <param name="UploadedBy">Null when it wasn't recorded.</param>
/// <param name="AgentDocumentType">Only for an agent's paper.</param>
public record DocumentDetails(
    DocumentItem Item,
    Guid? PartyId,
    AgentDocumentType? AgentDocumentType,
    FileDto File,
    string? UploadedBy,
    DateTimeOffset UploadedAt,
    List<DocumentVersionRow> OldVersions,
    bool Archived,
    string? ArchiveReason);

public record PartyOption(Guid Id, string Name);

/// <param name="FileId">The current file when the form was opened; a newer one means the correction is out of date.</param>
public record EditDocumentRequest(Guid? FileId, string? Title, DateOnly? StartsOn, DateOnly? EndsOn);

public record ArchiveDocumentRequest(string? Reason);
