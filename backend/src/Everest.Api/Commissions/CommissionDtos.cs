using System.ComponentModel.DataAnnotations;
using Everest.Api.Common;
using Everest.Api.Students;
using Everest.Domain.Applications;
using Everest.Domain.Common;
using Everest.Domain.Partners;

namespace Everest.Api.Commissions;

public record CommissionRow(
    Guid Id,
    Guid ApplicationId,
    string ApplicationCode,
    NamedRef Student,
    string University,
    string Partner,
    int Version,
    PartnerCommissionStatus Status,
    MoneyDto Entitlement,
    MoneyDto Collected,
    MoneyDto Outstanding,
    DateOnly? ExpectedOn,
    DateOnly? ReducedOn);

/// <summary>Totals by status, one line per currency: currencies are never added together.</summary>
public record CommissionTotal(PartnerCommissionStatus Status, Currency Currency, int Count, decimal Amount);

public record CommissionsPage(List<CommissionRow> Items, bool HasMore, List<CommissionTotal> Totals);

public record CollectionRow(Guid Id, CollectionType Kind, decimal Amount, DateOnly ReceivedOn, string? Note, string? RecordedBy, DateTimeOffset RecordedAt,
    /// <summary>The treasury receipt the cash came in with.</summary>
    Guid? MovementId = null,
    /// <summary>Taken back with its receipt: kept, not counted.</summary>
    DateTimeOffset? ReversedAt = null);

/// <summary>Where a cash collection can go: a location, or a receipt already in the treasury.</summary>
public record CollectionCash(List<NamedRef> Locations, List<Treasury.FreeMovement> Receipts);

/// <summary>A stored file and its name.</summary>
public record Paper(Guid FileId, string Name);

/// <summary>A paper already on the application, which can prove a condition without being uploaded again.</summary>
public record ApplicationPaper(Guid FileId, ApplicationFileKind Kind, string Name);

/// <summary>What proves one of the agreement's conditions. Without a file or a reference when it was ticked before proofs were kept.</summary>
public record EvidenceRow(EligibilityCondition Condition, DateOnly ProvenOn, string? Reference, Paper? File, string? RecordedBy, DateTimeOffset RecordedAt);

public record ClaimPaper(Guid FileId, string Name, string? AddedBy, DateTimeOffset AddedAt);

/// <summary>What the agent gives back of a loss: decided in the claim, settled in the treasury.</summary>
public record ClaimRecovery(decimal Amount, decimal Recovered,
    /// <summary>What the agent owes, in the treasury. Null on claims decided before it was kept there.</summary>
    Guid? ObligationId,
    /// <summary>What the agent owes was withdrawn in the treasury: nothing more is waited for.</summary>
    bool Cancelled);

public record ClaimRow(
    Guid Id,
    ClaimReason Reason,
    string Details,
    PartnerCommissionStatus StatusBefore,
    string? OpenedBy,
    DateTimeOffset OpenedAt,
    ClaimDecision? Decision,
    decimal? ApprovedLoss,
    ClaimRecovery? Recovery,
    string? DecisionNote,
    string? DecidedBy,
    DateTimeOffset? DecidedAt,
    List<ClaimPaper> Files);

/// <summary>One claim in the log of all of them (R05-04), for those who decide.</summary>
public record ClaimLogRow(
    Guid CommissionId,
    string ApplicationCode,
    NamedRef Student,
    string Partner,
    Currency Currency,
    ClaimRow Claim);

/// <summary>What claims cost in one currency, and what agents give back of it.</summary>
public record ClaimTotal(Currency Currency, decimal Losses, decimal ToRecover, decimal Recovered);

public record ClaimLog(List<ClaimLogRow> Items, bool HasMore, int Open, List<ClaimTotal> Totals);

public record CollectedByKind(CollectionType Kind, decimal Amount);

public record CommissionDetail(
    Guid Id,
    Guid ApplicationId,
    string ApplicationCode,
    ApplicationStage ApplicationStage,
    NamedRef Student,
    string University,
    MoneyDto Fee,
    Guid PartnerId,
    string Partner,
    Guid AgreementId,
    int Version,
    PartnerCommissionStatus Status,
    Currency Currency,
    decimal? Calculated,
    decimal Gross,
    decimal Tax,
    decimal Bonus,
    decimal Total,
    string? ExceptionReason,
    string? EnteredBy,
    DateTimeOffset? EnteredAt,
    DateOnly? ExpectedOn,
    List<EligibilityCondition> Required,
    List<EvidenceRow> Evidence,
    List<ApplicationPaper> ApplicationPapers,
    decimal? ConfirmedAmount,
    string? ConfirmNote,
    string? ConfirmedBy,
    DateTimeOffset? ConfirmedAt,
    string? InvoiceNumber,
    DateOnly? InvoicedOn,
    decimal Entitlement,
    decimal CollectedTotal,
    List<CollectedByKind> CollectedByKind,
    decimal Losses,
    decimal Outstanding,
    decimal? ReducedFrom,
    DateOnly? ReducedOn,
    List<CollectionRow> Collections,
    List<ClaimRow> Claims,
    /// <summary>The deputy and the CEO confirm and decide claims.</summary>
    bool CanReview,
    CommissionBase Base,
    /// <summary>The student paid more since it was confirmed: the agreement now gives <c>Calculated</c>.</summary>
    bool NeedsReconfirmation,
    /// <summary>None of the agreement's rules fits the student: nothing is worked out by itself.</summary>
    bool NoRule,
    /// <summary>Who a loss could be recovered from.</summary>
    string? Agent);

public record SaveAmountsRequest(decimal Gross, decimal Tax, decimal Bonus, DateOnly? ExpectedOn, [MaxLength(1000)] string? Reason);

public record ConfirmRequest(decimal? Amount, [MaxLength(1000)] string? Note);

public record InvoiceRequest([MaxLength(64)] string Number, DateOnly? InvoicedOn);

/// <summary>
/// What the partner paid. Paid in grants, the grant enters the stock at the amount collected (R06): its face value
/// (the tuition it takes off) and last day can be given, the face value defaulting to the amount. Cash goes into a
/// location of the treasury as a new receipt, with its proof or why there's none, or is a receipt already entered there.
/// </summary>
public record CollectRequest(CollectionType Kind, decimal Amount, DateOnly? ReceivedOn, [MaxLength(1000)] string? Note,
    decimal? GrantNominalValue = null, DateOnly? GrantValidUntil = null, Guid? LocationId = null, Guid? MovementId = null,
    decimal? UsdRate = null, [MaxLength(500)] string? ExceptionReason = null);

public record DecideClaimRequest(ClaimDecision Decision, decimal? ApprovedLoss, decimal? RecoverFromAgent, [MaxLength(2000)] string? Note);

/// <summary>The commission on an application, as those who manage commissions see it.</summary>
public record ApplicationCommission(Guid Id, PartnerCommissionStatus Status, MoneyDto Entitlement, MoneyDto Outstanding);
