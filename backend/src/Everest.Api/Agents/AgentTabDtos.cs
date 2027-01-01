using System.ComponentModel.DataAnnotations;
using Everest.Api.Common;
using Everest.Domain.Agents;
using Everest.Domain.Common;
using Everest.Domain.Students;
using Everest.Domain.Treasury;

namespace Everest.Api.Agents;

public record ReceiptDto(
    Guid Id,
    DateOnly PaidOn,
    MoneyDto AmountPaid,
    DateTimeOffset SubmittedAt,
    ReceiptStatus Status,
    string? RejectionReason,
    DateTimeOffset? ReviewedAt,
    /// <summary>Null in the portal when another agent sent the receipt (the student was theirs then).</summary>
    FileDto? File);

public record AgentInstallmentRow(
    Guid Id,
    string StudentName,
    string UniversityName,
    int Number,
    MoneyDto Amount,
    DateOnly DueOn,
    InstallmentStatus Status,
    /// <summary>Days since the due date while the receipt is missing; 0 otherwise.</summary>
    int DaysOverdue,
    ReceiptDto? LatestReceipt);

public record AgentDocumentRow(Guid Id, AgentDocumentType Type, string Title, DateTimeOffset UploadedAt, FileDto File);

public record AgentDocumentsResponse(List<AgentDocumentRow> Documents, List<AgentDocumentType> MissingRequired);

public record AgentCommissionRow(
    Guid Id, string StudentName, string UniversityName, MoneyDto Amount, CommissionStatus Status, DateOnly? PaidOn,
    /// <summary>Still owed: less what was set against a grant or an advance.</summary>
    decimal Remaining,
    /// <summary>Its registration was cancelled: nothing more is paid on it.</summary>
    bool RegistrationCancelled = false);

/// <summary>A row on the agent's commissions tab, for staff. Everest's own commission only for those who manage commissions.</summary>
public record StaffCommissionRow(
    Guid Id,
    Guid EnrollmentId,
    Guid StudentId,
    string StudentName,
    string UniversityName,
    MoneyDto Amount,
    CommissionStatus Status,
    DateOnly? PaidOn,
    string? EnteredBy,
    string? ApprovedBy,
    /// <summary>Accounting may approve it: entered, and by someone else.</summary>
    bool CanApprove,
    MoneyDto? EverestCommission,
    /// <summary>
    /// How far the share is above Everest's commission now (R05-02): a difference to review, never a debt. A share
    /// already paid shows it too.
    /// </summary>
    MoneyDto? Difference,
    DateOnly? EverestReducedOn,
    /// <summary>A review claim is open on Everest's commission.</summary>
    bool EverestUnderReview,
    /// <summary>Still owed: less what was set against a grant or an advance.</summary>
    decimal Remaining,
    /// <summary>What the company owes the agent for it in the treasury.</summary>
    Guid? ObligationId,
    /// <summary>What the agent's own table gave when the share was entered, and why the share isn't that (R05-01).</summary>
    MoneyDto? Agreed = null,
    string? DifferenceReason = null,
    /// <summary>
    /// Its registration was cancelled (R01-04): nothing more is paid on it, and what was already paid or set against it
    /// is the <see cref="Difference"/> to review.
    /// </summary>
    bool RegistrationCancelled = false);

public record StaffCommissions(
    List<StaffCommissionRow> Rows,
    bool CanEnter,
    bool CanRequestPayout,
    bool CanApprovePayout,
    /// <summary>A payout was asked for and the viewer may take the request back.</summary>
    bool CanWithdrawPayout = false);

/// <summary>The safe or account a currency is paid from, with its rate to the dollar when it isn't dollars.</summary>
public record PayoutSource(Currency Currency, Guid LocationId, decimal? UsdRate = null);

/// <summary>Each currency asked for is paid from one location. The transfer's proof is attached to the payment later.</summary>
/// <param name="ActualRecipient">Who took the money in hand, when it was not the agent themself (R07-03).</param>
public record ApprovePayoutRequest(
    DateOnly? PaidOn,
    List<PayoutSource>? From = null,
    [MaxLength(500)] string? Note = null,
    [MaxLength(CashMovement.MaxTextLength)] string? ActualRecipient = null);

/// <summary>How many were asked for or paid, their total, and how many were held for review.</summary>
public record PayoutResult(int Count, List<MoneyDto> Total, int Held);

public record RejectReceiptRequest([Required, MaxLength(500)] string Reason);

public record AgentReportMonth(int Year, int Month, int NewStudents, int ReceiptsUploaded, List<MoneyDto> Commissions);

public record AgentReport(
    int ConfirmedInstallments,
    List<MoneyDto> TotalCommissions,
    int StudentCount,
    List<AgentReportMonth> Months);
