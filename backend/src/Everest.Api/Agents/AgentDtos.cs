using System.ComponentModel.DataAnnotations;
using Everest.Api.Common;
using Everest.Api.Students;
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
    List<MoneyDto> CommissionsDue,
    MarketRef? Market = null,
    NamedRef? Owner = null,
    /// <summary>
    /// True for an agent of a market the user doesn't work with: name and owner only (R03-02).
    /// Every other field is blank and the profile can't be opened.
    /// </summary>
    bool Limited = false,
    /// <summary>The main agent this one works under, when the user sees it.</summary>
    NamedRef? Parent = null);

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
    int StudentCount,
    int NewStudentsThisMonth,
    int MissingReceipts,
    int PendingReview,
    int DueCommissionCount,
    List<MoneyDto> CommissionsDue,
    int InstallmentCount,
    int DocumentCount,
    int CommissionCount,
    bool HasLogo = false,
    MarketRef? Market = null,
    NamedRef? Owner = null,
    List<AgentOwnerRow>? Owners = null,
    AgentTransferRow? PendingTransfer = null,
    bool CanTransfer = false,
    bool CanApproveTransfer = false,
    bool CanChangeMarket = false,
    /// <summary>The agent's sign-ins, one for each of its staff who uses the portal; all see the same account.</summary>
    List<AgentLoginRow>? Logins = null,
    /// <summary>The agent's staff to call; none has an account of their own (R03-01).</summary>
    List<AgentContactRow>? Contacts = null,
    /// <summary>The main agent this one works under, when the user sees it.</summary>
    NamedRef? Parent = null,
    /// <summary>The agents under this one that the user sees, each with its own statement.</summary>
    List<SubAgentRow>? SubAgents = null,
    /// <summary>The signed-in user sees the agent's own commission table.</summary>
    bool CanSeeRates = false);

public record AgentLoginRow(Guid Id, string FullName, string Email, bool IsActive);

public record AgentContactRow(Guid Id, string FullName, string? JobTitle, string Phone, string? Email);

public record SubAgentRow(Guid Id, string FullName, AgentStatus Status, int StudentCount);

public record SaveAgentContactRequest(
    [Required, MaxLength(200)] string FullName,
    [MaxLength(100)] string? JobTitle,
    [Required, MaxLength(40)] string Phone,
    [EmailAddress, MaxLength(254)] string? Email);

/// <summary>One owner's period on an agent's account.</summary>
public record AgentOwnerRow(
    NamedRef Owner, DateTimeOffset StartedAt, DateTimeOffset? EndedAt, string? Reason, int AppliesFromYear, string? ApprovedBy);

public record AgentTransferRow(
    Guid Id,
    Guid AgentId,
    string AgentName,
    NamedRef? From,
    NamedRef To,
    string Reason,
    int AppliesFromYear,
    string RequestedBy,
    DateTimeOffset RequestedAt,
    AgentTransferStatus Status,
    string? ReviewedBy,
    DateTimeOffset? ReviewedAt,
    string? ReviewNote);

public record OwnerOption(Guid Id, string Name, string? Position);

public record RequestTransferRequest(Guid ToOwnerId, [Required, MaxLength(1000)] string Reason, int AppliesFromYear);

public record ReviewTransferRequest([MaxLength(1000)] string? Note);

public record SaveAgentRequest(
    [Required, MaxLength(200)] string FullName,
    [Required, MaxLength(100)] string Country,
    [Required, MaxLength(100)] string City,
    [Required, MaxLength(40)] string Phone,
    [EmailAddress, MaxLength(254)] string? Email,
    DateOnly? ContractStartsOn,
    DateOnly? ContractEndsOn,
    [MaxLength(4000)] string? Notes,
    /// <summary>Required when adding, unless the user works in one market only. On edit, null leaves it as it is.</summary>
    Guid? MarketId = null,
    /// <summary>The first owner when adding an agent (the person adding it when empty). Ignored on edit: use a transfer.</summary>
    Guid? OwnerId = null,
    /// <summary>The main agent this one works under; null for none.</summary>
    Guid? ParentId = null);
