using Everest.Api.Common;
using Everest.Domain.Agents;

namespace Everest.Api.Portal;

/// <summary>The numbers on the agent portal's home page.</summary>
public record PortalSummary(
    string FullName,
    string City,
    int MissingReceipts,
    int PendingReview,
    int DueCommissionCount,
    List<MoneyDto> CommissionsDue,
    int StudentCount,
    int NewStudentsThisMonth,
    int MissingDocuments);

public record PortalCommissions(
    List<MoneyDto> Due,
    int DueCount,
    List<MoneyDto> PaidSinceStart,
    DateOnly? LastPaidOn,
    List<MoneyDto> LastPayment,
    List<Agents.AgentCommissionRow> Rows);

/// <summary>Document types an agent may upload themselves. Contracts and payout receipts come from the company.</summary>
internal static class AgentUploadableDocuments
{
    public static readonly AgentDocumentType[] Types =
    [
        AgentDocumentType.IdentityDocument,
        AgentDocumentType.CommercialRegistration,
        AgentDocumentType.BankDetails,
        AgentDocumentType.Other,
    ];
}
