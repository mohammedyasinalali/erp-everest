using Everest.Domain.Common;
using Everest.Domain.Treasury;

namespace Everest.Api.Treasury;

public record ObligationRow(
    Guid Id,
    ObligationKind Kind,
    ObligationDirection Direction,
    PartyKind PartyKind,
    Guid? PartyId,
    string PartyName,
    decimal Amount,
    Currency Currency,
    decimal Settled,
    decimal Balance,
    ObligationStatus Status,
    DateOnly OpenedOn,
    DateOnly? DueOn,
    int? DaysOverdue,
    string Reason,
    string? LegacyRef,
    Guid? OriginMovementId,
    CashMovementKind? OriginKind,
    string? CreatedBy,
    string? CancelReason,
    Guid? CostCentreId = null,
    SpendingClass? SpendingClass = null,
    Guid? EnrollmentId = null,
    /// <summary>An agent's commission: paid from the agent's page once the CEO approves the payout.</summary>
    bool IsCommission = false,
    /// <summary>What a payslip or its adjustment owes: corrected in payroll, never cancelled here (R09-03).</summary>
    bool IsPayroll = false,
    /// <summary>The payslip it comes from, for a payroll debt.</summary>
    Guid? PayslipId = null);

/// <summary>One allocation as seen from an obligation: what settled it, and what was on the other side.</summary>
public record AllocationRow(
    Guid Id,
    AllocationKind Kind,
    Guid? MovementId,
    CashMovementKind? MovementKind,
    string? MovementLocation,
    Guid? OtherId,
    string? OtherParty,
    decimal Amount,
    Currency Currency,
    DateOnly On,
    string? By,
    DateTimeOffset At,
    string? Note,
    Guid? AuthorizationFileId,
    DateTimeOffset? ReversedAt,
    string? ReverseReason);

/// <summary>A posted receipt or payment that still has something left to allocate.</summary>
public record CashSource(Guid Id, CashMovementKind Kind, DateOnly OperationOn, string? Location, string? Counterparty, decimal Amount, decimal Left);

public record ObligationView(
    ObligationRow Obligation,
    List<AllocationRow> Allocations,
    List<CashSource> CashSources,
    List<ObligationRow> Counterparts,
    DateOnly Today,
    DateOnly? ClosedThrough,
    /// <summary>The viewer sees the page of the agent it's with.</summary>
    bool CanOpenAgent = false,
    /// <summary>
    /// Something open with the same party isn't offered to this viewer to set against it: an agent's commission
    /// against an advance or another debt is the CEO's to set (R05-01).
    /// </summary>
    bool CommissionsWithheld = false);

/// <summary>What's open, per direction, kind and currency, with how many are late.</summary>
public record ObligationTotal(ObligationDirection Direction, ObligationKind Kind, Currency Currency, decimal Balance, int Count, int Overdue);

public record ObligationsView(List<ObligationTotal> Totals, List<ObligationRow> Items);

public record PartyOption(Guid Id, string Name);

public record SaveObligationRequest(
    ObligationKind Kind,
    ObligationDirection Direction,
    PartyKind PartyKind,
    Guid? PartyId,
    string? PartyName,
    decimal Amount,
    Currency Currency,
    DateOnly? OpenedOn,
    DateOnly? DueOn,
    string? Reason,
    string? LegacyRef,
    Guid? OriginMovementId,
    Guid? CostCentreId = null,
    SpendingClass? SpendingClass = null,
    string? Registration = null);
