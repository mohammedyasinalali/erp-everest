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

public record ClaimRow(
    Guid Id,
    ClaimReason Reason,
    string Details,
    PartnerCommissionStatus StatusBefore,
    string? OpenedBy,
    DateTimeOffset OpenedAt,
    ClaimDecision? Decision,
    decimal? ApprovedLoss,
    bool RecoverFromAgent,
    string? DecisionNote,
    string? DecidedBy,
    DateTimeOffset? DecidedAt);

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
    List<EligibilityCondition> Met,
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
    bool NeedsReconfirmation);

public record SaveAmountsRequest(decimal Gross, decimal Tax, decimal Bonus, DateOnly? ExpectedOn, [MaxLength(1000)] string? Reason);

public record SetConditionsRequest(List<EligibilityCondition> Met);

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

public record OpenClaimRequest(ClaimReason Reason, [MaxLength(2000)] string Details);

public record DecideClaimRequest(ClaimDecision Decision, decimal? ApprovedLoss, bool RecoverFromAgent, [MaxLength(2000)] string? Note);

/// <summary>The commission on an application, as those who manage commissions see it.</summary>
public record ApplicationCommission(Guid Id, PartnerCommissionStatus Status, MoneyDto Entitlement, MoneyDto Outstanding);
