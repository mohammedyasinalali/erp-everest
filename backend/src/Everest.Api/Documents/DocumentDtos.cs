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
/// <param name="File">Null when the version is a link to cloud storage; then <paramref name="Url"/> is set.</param>
public record DocumentVersionRow(FileDto? File, string? Url, DateOnly? StartsOn, DateOnly? EndsOn, DateTimeOffset UploadedAt);

/// <param name="Code">The student's code.</param>
public record DocumentLinkRow(Guid Id, DocumentLinkKind Kind, Guid TargetId, string Code, string Name);

/// <param name="UploadedBy">Null when it wasn't recorded.</param>
/// <param name="AgentDocumentType">Only for an agent's paper.</param>
public record DocumentDetails(
    DocumentItem Item,
    Guid? PartyId,
    AgentDocumentType? AgentDocumentType,
    FileDto? File,
    string? UploadedBy,
    DateTimeOffset UploadedAt,
    List<DocumentVersionRow> OldVersions,
    bool Archived,
    string? ArchiveReason)
{
    /// <summary>DOC-000123; null for an agent's paper.</summary>
    public string? Code { get; init; }

    /// <summary>Where the current version is kept when it is a cloud link.</summary>
    public string? Url { get; init; }

    public List<DocumentLinkRow> Links { get; init; } = [];

    public bool Secret { get; init; }

    /// <summary>False for someone who only reads it through a grant.</summary>
    public bool CanEdit { get; init; }

    public bool CanArchive { get; init; }

    /// <summary>The CEO: moves it in and out of the secret archive and names who may read it.</summary>
    public bool CanManageSecret { get; init; }
}

public record PartyOption(Guid Id, string Name);

/// <param name="FileId">The current file when the form was opened; a newer one means the correction is out of date.</param>
public record EditDocumentRequest(Guid? FileId, string? Title, DateOnly? StartsOn, DateOnly? EndsOn);

public record ArchiveDocumentRequest(string? Reason);

public record LinkStudentsRequest(List<string>? Codes);

public record SecretRequest(bool Secret);

public record GrantRequest(Guid? UserId, DateTimeOffset? EndsAt, string? Reason);

public record DocumentGrantRow(
    Guid Id, Everest.Api.Students.NamedRef User, DateTimeOffset GrantedAt, DateTimeOffset EndsAt, string? Reason, bool InForce,
    DateTimeOffset? RevokedAt);
