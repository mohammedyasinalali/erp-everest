using System.ComponentModel.DataAnnotations;
using Everest.Api.Common;
using Everest.Domain.Agents;
using Everest.Domain.Students;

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
    Guid Id, string StudentName, string UniversityName, MoneyDto Amount, CommissionStatus Status, DateOnly? PaidOn);

public record PayDueCommissionsRequest(DateOnly? PaidOn);

public record PayDueCommissionsResult(int Paid, List<MoneyDto> Total);

public record RejectReceiptRequest([Required, MaxLength(500)] string Reason);

public record AgentReportMonth(int Year, int Month, int NewStudents, int ReceiptsUploaded, List<MoneyDto> Commissions);

public record AgentReport(
    int ConfirmedInstallments,
    List<MoneyDto> TotalCommissions,
    int StudentCount,
    List<AgentReportMonth> Months);
