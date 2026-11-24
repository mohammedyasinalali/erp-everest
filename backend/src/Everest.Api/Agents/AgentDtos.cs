using System.ComponentModel.DataAnnotations;
using Everest.Api.Common;
using Everest.Domain.Agents;

namespace Everest.Api.Agents;

public enum AgentListFilter
{
    All,
    MissingReceipts,
    Active,
    Suspended,
}

public record AgentListItem(
    Guid Id,
    string FullName,
    string City,
    string Country,
    string Phone,
    AgentStatus Status,
    int StudentCount,
    int MissingReceipts,
    int PendingReview,
    List<MoneyDto> CommissionsDue);

public record AgentsSummary(
    int ActiveAgents,
    int SuspendedAgents,
    int PendingReview,
    int MissingReceipts,
    int AgentsWithMissingReceipts,
    List<MoneyDto> CommissionsDue);

public record AgentProfile(
    Guid Id,
    string FullName,
    string Country,
    string City,
    string Phone,
    string? Email,
    AgentStatus Status,
    DateOnly? ContractStartsOn,
    DateOnly? ContractEndsOn,
    string? Notes,
    string? LoginEmail,
    int StudentCount,
    int NewStudentsThisMonth,
    int MissingReceipts,
    int PendingReview,
    int DueCommissionCount,
    List<MoneyDto> CommissionsDue,
    int InstallmentCount,
    int DocumentCount,
    int CommissionCount,
    bool HasLogo = false);

public record SaveAgentRequest(
    [Required, MaxLength(200)] string FullName,
    [Required, MaxLength(100)] string Country,
    [Required, MaxLength(100)] string City,
    [Required, MaxLength(40)] string Phone,
    [EmailAddress, MaxLength(254)] string? Email,
    DateOnly? ContractStartsOn,
    DateOnly? ContractEndsOn,
    [MaxLength(4000)] string? Notes);
