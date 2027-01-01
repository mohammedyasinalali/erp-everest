using System.ComponentModel.DataAnnotations;
using Everest.Api.Common;
using Everest.Api.Students;
using Everest.Domain.Common;
using Everest.Domain.Treasury;

namespace Everest.Api.StudentServices;

/// <param name="AdvanceDueOn">Required with an advance: the day the student is due to pay Everest back.</param>
/// <param name="LocationId">The safe or account a new advance is paid from, posted in the same step.</param>
/// <param name="MovementId">Or the payment already entered that it went out with.</param>
/// <param name="PaymentNote">Why the payment has no proof yet; the proof is attached to it in the treasury.</param>
/// <param name="ActualRecipient">
/// Who took the money of a new advance in hand, when it was not the student themself (R07-03). Said only with the
/// payment this step posts: one already entered says it in the treasury.
/// </param>
public record FundingRequest(
    decimal StudentShare,
    decimal Cashback,
    decimal Advance,
    DateOnly? AdvanceDueOn,
    Guid? ResponsibleId,
    string? Guarantors,
    string? Note,
    Guid? LocationId = null,
    Guid? MovementId = null,
    decimal? UsdRate = null,
    string? PaymentNote = null,
    [MaxLength(CashMovement.MaxTextLength)] string? ActualRecipient = null);

/// <summary>Where a student's advance can come from: a location, or a payment already entered and not used.</summary>
public record AdvanceCash(List<NamedRef> Locations, List<Treasury.FreeMovement> Payments);

public record FundingRow(
    Guid Id,
    Guid InstallmentId,
    Guid EnrollmentId,
    int InstallmentNumber,
    string University,
    Currency Currency,
    decimal InstallmentAmount,
    decimal StudentShare,
    decimal Cashback,
    decimal Advance,
    /// <summary>Still owed to the university: the installment less the three parts.</summary>
    decimal UniversityRemaining,
    DateOnly? AdvanceDueOn,
    Guid? AdvanceObligationId,
    /// <summary>What the student still owes Everest on the advance.</summary>
    decimal? AdvanceOwed,
    bool AdvanceLate,
    NamedRef? Responsible,
    string? Guarantors,
    FileRef? Agreement,
    string? Note,
    /// <summary>The treasury payment the advance went out with.</summary>
    Guid? AdvanceMovementId,
    /// <summary>
    /// Whether the user may remove the split. While the student's advance stands, removing it cancels that debt, which
    /// is the deputy's or the CEO's (R07-04).
    /// </summary>
    bool CanRemove = false);

public record FileRef(Guid Id, string FileName);

/// <summary>The cashback the manager approved on a registration's offers, and how much of it splits already use.</summary>
public record CashbackLine(Guid EnrollmentId, Currency Currency, decimal Approved, decimal Used);

public record StudentFundingView(List<FundingRow> Rows, List<CashbackLine> Cashback);
