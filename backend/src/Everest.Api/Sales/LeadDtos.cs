using System.ComponentModel.DataAnnotations;
using Everest.Api.Students;
using Everest.Domain.Common;
using Everest.Domain.Sales;

namespace Everest.Api.Sales;

public record LeadRow(
    Guid Id,
    string FullName,
    string Phone,
    LeadSource Source,
    LeadStatus Status,
    string? Interest,
    DateOnly? FollowUpOn,
    NamedRef Consultant,
    bool IsAttributed,
    OfferStatus? OfferStatus,
    DateTimeOffset CreatedAt,
    /// <summary>The offer's date passed while the inquiry is still open: it is made again or the inquiry is closed.</summary>
    bool OfferExpired = false);

public record LeadsPage(List<LeadRow> Items, int Total, int Page, int PageSize, int FollowUpsDue, int OffersPending);

public record LeadNoteRow(Guid Id, string Text, string? By, DateTimeOffset At);

public record OfferView(
    Guid Id,
    Guid? ProgramId,
    string? ProgramName,
    string? UniversityName,
    Currency Currency,
    decimal BasePrice,
    decimal MinimumPrice,
    decimal FirstPrice,
    DateTimeOffset FirstOfferedAt,
    decimal FinalPrice,
    decimal Discount,
    decimal Cashback,
    DateOnly? ValidUntil,
    string? Exception,
    OfferStatus Status,
    bool NeedsApproval,
    string? OfferedBy,
    DateTimeOffset OfferedAt,
    string? DecidedBy,
    DateTimeOffset? DecidedAt,
    string? DecisionNote,
    Guid? ApplicationId,
    /// <summary>Its date passed while the inquiry is still open: it is made again with a new date before anything else.</summary>
    bool Expired = false);

public record LeadDetail(
    Guid Id,
    string FullName,
    string Phone,
    LeadSource Source,
    LeadStatus Status,
    string? Interest,
    DateOnly? FollowUpOn,
    NamedRef Consultant,
    string? BroadcastRef,
    string? ReferrerName,
    NamedRef? ReferrerStudent,
    bool IsAttributed,
    string? LostReason,
    NamedRef? Student,
    string? StudentCode,
    DateTimeOffset? ConvertedAt,
    DateTimeOffset CreatedAt,
    string? CreatedBy,
    List<LeadNoteRow> Notes,
    OfferView? Offer,
    bool CanReassign,
    bool CanApproveOffer);

public record SaveLeadRequest(
    [Required, MaxLength(200)] string FullName,
    [Required, MaxLength(40)] string Phone,
    LeadSource Source,
    [MaxLength(500)] string? Interest = null,
    DateOnly? FollowUpOn = null,
    [MaxLength(100)] string? BroadcastRef = null,
    [MaxLength(200)] string? ReferrerName = null,
    Guid? ReferrerStudentId = null,
    /// <summary>Only the sales manager (and above) gives an inquiry to another consultant.</summary>
    Guid? ConsultantId = null);

public record AddLeadNoteRequest([Required, MaxLength(2000)] string Text, DateOnly? NextFollowUpOn = null);

public record LostLeadRequest([Required, MaxLength(500)] string Reason);

public record ConvertLeadRequest(
    [Required, MaxLength(50)] string PassportNumber,
    [Required, MaxLength(2)] string PassportCountry,
    [MaxLength(100)] string? Nationality = null,
    DateOnly? BirthDate = null,
    [EmailAddress, MaxLength(254)] string? Email = null);

public record SaveOfferRequest(
    Guid ProgramId,
    decimal Price,
    decimal Cashback = 0,
    DateOnly? ValidUntil = null,
    [MaxLength(1000)] string? Exception = null,
    /// <summary>Once the student has applied: the application the offer is for.</summary>
    Guid? ApplicationId = null);

public record DecideOfferRequest([MaxLength(1000)] string? Note = null);

/// <summary>A program's price for sales: the base (its fee) and the minimum that needs no approval.</summary>
public record ProgramPrice(Guid ProgramId, string ProgramName, string UniversityName, Currency Currency, decimal BasePrice, decimal MinimumPrice, decimal? SalesFloor);

public record SalesFloorRequest(decimal? MinimumPrice);
