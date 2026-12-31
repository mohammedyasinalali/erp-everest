using Everest.Domain.Common;
using Everest.Domain.Treasury;

namespace Everest.Api.Treasury;

public record CountSummary(Guid Id, DateOnly CountedOn, decimal Expected, decimal Counted, decimal Difference, CashCountStatus Status);

public record LocationRow(
    Guid Id,
    string Name,
    CashLocationKind Kind,
    Currency Currency,
    Guid HolderId,
    string Holder,
    decimal OpeningBalance,
    DateOnly OpenedOn,
    string? LegacyRef,
    DateOnly? ClosedOn,
    decimal Balance,
    decimal Incoming,
    decimal Sending,
    CountSummary? LastCount,
    bool CountedToday);

public record MovementRow(
    Guid Id,
    CashMovementKind Kind,
    CashMovementStatus Status,
    Guid? FromId,
    string? From,
    Guid? ToId,
    string? To,
    decimal Amount,
    Currency Currency,
    decimal? ToAmount,
    Currency? ToCurrency,
    decimal UsdRate,
    decimal UsdEquivalent,
    DateOnly OperationOn,
    DateTimeOffset RecordedAt,
    string? RecordedBy,
    string? Counterparty,
    string? ActualRecipient,
    string? Description,
    Guid? EvidenceFileId,
    string? ExceptionReason,
    bool NeedsEvidence,
    string? DeclineReason,
    Guid? ReversalOfId,
    Guid? ReversedById,
    Guid? CostCentreId = null,
    SpendingClass? SpendingClass = null,
    Guid? EnrollmentId = null,
    /// <summary>Who recorded it: they may refuse it in transit, and may not approve their own funding.</summary>
    Guid RecordedById = default,
    /// <summary>What's left of it not set against anything. Given only for a payment that no longer says what it's for.</summary>
    decimal? Free = null);

public record CountRow(
    Guid Id,
    Guid LocationId,
    string Location,
    Currency Currency,
    DateOnly CountedOn,
    DateTimeOffset CountedAt,
    string? By,
    decimal Expected,
    decimal Counted,
    decimal Difference,
    CashCountStatus Status,
    string? Resolution);

/// <summary>
/// One currency's liquidity (R08-03): the company's own money in safes, custodies and banks, against the approved
/// monthly spending. Money on its way between locations and money held for others are shown apart, never counted.
/// The monthly spending is what the cost centres add up to (R08-02), each by its budget of this month or, with none, by
/// what was really booked to it; or the CEO's own figure when that is more.
/// </summary>
public record LiquidityLine(
    Currency Currency, decimal Available, decimal InTransit, decimal HeldForOthers, decimal? MonthlySpending, decimal? Months, bool Warning,
    /// <summary>The figure is the cost centres' own, from their budgets and spending, not the one the CEO entered.</summary>
    bool SpendingFromBudgets = false);

/// <summary>Company money in and out over a period. Transfers and exchanges between locations are left out.</summary>
public record FlowLine(Currency Currency, decimal In, decimal Out);

public record SpendingView(int Version, Dictionary<Currency, decimal> Monthly, string? SetBy, DateTimeOffset SetAt);

public record TreasuryOverview(
    DateOnly Today,
    DateOnly? ClosedThrough,
    List<LiquidityLine> Liquidity,
    List<LocationRow> Locations,
    List<MovementRow> Waiting,
    List<MovementRow> NeedsEvidence,
    List<CountRow> OpenDifferences,
    DateOnly FlowsFrom,
    List<FlowLine> Flows,
    SpendingView? Spending,
    List<ObligationTotal> Obligations,
    /// <summary>The day the books opened: what's dated before it is an opening balance (R08-01). Null while no safe or account is open.</summary>
    DateOnly? BooksOpenedOn = null,
    /// <summary>
    /// Payments that went out and no longer say what they're for (R08-02): the advance they opened was cancelled, or what
    /// they paid was taken back. They wait here to be set against something again, or reversed.
    /// </summary>
    List<MovementRow>? FreePayments = null);

public record LocationView(LocationRow Location, List<MovementRow> Movements, List<CountRow> Counts, DateOnly Today, DateOnly? ClosedThrough);

public record MineView(List<LocationRow> Locations, List<MovementRow> Incoming);

public record HolderOption(Guid Id, string Name);

public record SaveLocationRequest(
    string? Name, CashLocationKind Kind, Currency Currency, Guid HolderId, decimal OpeningBalance, DateOnly? OpenedOn, string? LegacyRef);

public record UpdateLocationRequest(string? Name, Guid HolderId, bool Close = false);

public record ReasonRequest(string? Reason);

public record CountRequest(decimal Counted);

public record CloseRequest(DateOnly Through, string? Note);

public record CloseRow(DateOnly Through, string? By, DateTimeOffset At, string? Note);

public record SaveSpendingRequest(Dictionary<Currency, decimal>? Monthly);
