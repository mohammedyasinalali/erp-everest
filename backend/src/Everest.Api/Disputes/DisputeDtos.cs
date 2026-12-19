using Everest.Api.Students;
using Everest.Domain.Applications;

namespace Everest.Api.Disputes;

/// <param name="ClaimantId">The agent, or the consultant's account.</param>
/// <param name="SubmittedOn">The day this source first sent eligible papers.</param>
/// <param name="IncumbentSubmittedOn">When the source on record sent its papers; defaults to the day the application was entered.</param>
public record OpenDisputeRequest(
    ClaimantKind ClaimantKind,
    Guid ClaimantId,
    DateOnly SubmittedOn,
    string? Evidence,
    DateOnly? IncumbentSubmittedOn,
    string? Note);

public record ResolveDisputeRequest(Guid WinnerClaimId, string? Decision);

public record ClaimRow(Guid Id, ClaimantKind Kind, NamedRef Claimant, DateOnly SubmittedOn, string? Evidence, bool IsIncumbent);

public record DisputeView(
    Guid Id,
    Guid ApplicationId,
    string ApplicationCode,
    NamedRef Student,
    string University,
    /// <summary>Days the university protects the first source; null for no limit.</summary>
    int? ProtectionDays,
    DisputeStatus Status,
    DisputeAuthority Authority,
    string? Note,
    NamedRef OpenedBy,
    DateTimeOffset OpenedAt,
    List<ClaimRow> Claims,
    /// <summary>The claim the rule favours: first eligible papers while the university protects them.</summary>
    Guid SuggestedClaimId,
    Guid? WinnerClaimId,
    string? Decision,
    NamedRef? ResolvedBy,
    DateTimeOffset? ResolvedAt,
    /// <summary>The signed-in user may settle it.</summary>
    bool CanResolve);
