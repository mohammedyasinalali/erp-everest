using System.ComponentModel.DataAnnotations;
using Everest.Api.Common;
using Everest.Api.Students;
using Everest.Domain.Common;
using Everest.Domain.Partners;

namespace Everest.Api.Partners;

public record PartnerRow(
    Guid Id,
    string Name,
    PartnerKind Kind,
    string? Country,
    /// <summary>The version in force, if any.</summary>
    int? ActiveVersion,
    DateOnly? ActiveSince,
    bool HasDraft,
    /// <summary>For a company: the universities its version in force covers.</summary>
    int Universities);

public record AgreementView(
    Guid Id,
    int Version,
    AgreementStatus Status,
    DateOnly EffectiveFrom,
    EffectiveBasis EffectiveBasis,
    DateOnly? EndsOn,
    Currency Currency,
    CommissionBase Base,
    RateKind RateKind,
    /// <summary>0 when the rules decide.</summary>
    decimal Rate,
    List<AgreementRule> Rules,
    bool Exclusive,
    List<AgreementDiscount> Discounts,
    List<EligibilityCondition> Conditions,
    CollectionType Collection,
    List<NamedRef> Universities,
    string? Exceptions,
    string? Notes,
    string? ActivatedBy,
    DateTimeOffset? ActivatedAt,
    /// <summary>How many applications went through this version: a version with applications is history.</summary>
    int Applications);

public record PartnerDetail(
    Guid Id,
    string Name,
    PartnerKind Kind,
    NamedRef? University,
    string? Country,
    string? Contact,
    string? Notes,
    /// <summary>Newest first.</summary>
    List<AgreementView> Versions);

public record CreatePartnerRequest(
    PartnerKind Kind,
    /// <summary>For a university partner: which university in the catalog.</summary>
    Guid? UniversityId,
    /// <summary>For a company: its name.</summary>
    [MaxLength(200)] string? Name,
    [MaxLength(100)] string? Country,
    [MaxLength(300)] string? Contact,
    [MaxLength(2000)] string? Notes);

public record UpdatePartnerRequest(
    [Required, MaxLength(200)] string Name,
    [MaxLength(100)] string? Country,
    [MaxLength(300)] string? Contact,
    [MaxLength(2000)] string? Notes);

public record NewDraftRequest(Currency Currency, DateOnly EffectiveFrom);

public record SaveTermsRequest(
    DateOnly EffectiveFrom,
    EffectiveBasis EffectiveBasis,
    DateOnly? EndsOn,
    Currency Currency,
    CommissionBase Base,
    RateKind RateKind,
    decimal Rate,
    List<AgreementDiscount>? Discounts,
    List<EligibilityCondition>? Conditions,
    CollectionType Collection,
    List<Guid>? UniversityIds,
    [MaxLength(2000)] string? Exceptions,
    [MaxLength(2000)] string? Notes,
    /// <summary>
    /// The commission by nationality, degree, faculty, language and semester, and for a company by university; none
    /// when every student gets <c>Rate</c>.
    /// </summary>
    List<AgreementRule>? Rules = null,
    bool Exclusive = false);

/// <summary>Null when it can't be worked out here (another currency).</summary>
public record CalculationResult(MoneyDto? Commission);

public record EndAgreementRequest(DateOnly LastDay);

/// <summary>An agreement version an application could go through, with what it would give.</summary>
public record RouteOption(Guid AgreementId, Guid PartnerId, string PartnerName, PartnerKind Kind, int Version, MoneyDto? ExpectedCommission,
    /// <summary>False when none of its rules fits the student: the commission would be entered by hand.</summary>
    bool Fits,
    /// <summary>This partner alone brings such a student to the university: another route needs its reason.</summary>
    bool Exclusive);

public record RouteRequest(Guid AgreementId, [MaxLength(1000)] string? Note);

/// <summary>The route an application goes through, as staff see it.</summary>
public record ApplicationRoute(
    Guid PartnerId,
    string PartnerName,
    PartnerKind Kind,
    Guid AgreementId,
    int Version,
    AgreementStatus Status,
    string? Note,
    DateTimeOffset? SetAt,
    /// <summary>Only for those who see agreements: what this version gives for this application.</summary>
    MoneyDto? ExpectedCommission);
