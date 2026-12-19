using Everest.Api.Common;
using Everest.Api.Students;
using Everest.Domain.Common;

namespace Everest.Api.StudentServices;

/// <param name="AdvanceDueOn">Required with an advance: the day the student is due to pay Everest back.</param>
public record FundingRequest(
    decimal StudentShare,
    decimal Cashback,
    decimal Advance,
    DateOnly? AdvanceDueOn,
    Guid? ResponsibleId,
    string? Guarantors,
    string? Note);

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
    string? Note);

public record FileRef(Guid Id, string FileName);

/// <summary>The cashback the manager approved on a registration's offers, and how much of it splits already use.</summary>
public record CashbackLine(Guid EnrollmentId, Currency Currency, decimal Approved, decimal Used);

public record StudentFundingView(List<FundingRow> Rows, List<CashbackLine> Cashback);
