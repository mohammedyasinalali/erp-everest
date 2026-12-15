using System.ComponentModel.DataAnnotations;
using Everest.Api.Common;
using Everest.Api.Students;
using Everest.Domain.Applications;
using Everest.Domain.Students;
using Everest.Domain.Universities;

namespace Everest.Api.Applications;

public record ApplicationRow(
    Guid Id,
    string Code,
    NamedRef Student,
    string StudentCode,
    NamedRef University,
    NamedRef Program,
    string? Faculty,
    Degree Degree,
    StudyLanguage Language,
    int IntakeYear,
    IntakeTerm IntakeTerm,
    MoneyDto Fee,
    ApplicationStage Stage,
    DateTimeOffset StageChangedAt,
    string? StageNote,
    VisaStatus VisaStatus,
    DateOnly? OfferExpiresOn,
    NamedRef? Agent,
    DateTimeOffset CreatedAt);

/// <summary>One step of the application's history. <c>By</c> is null for the system, or for Everest staff when an agent reads it.</summary>
public record ApplicationStepRow(ApplicationStage? From, ApplicationStage To, string? Note, string? By, DateTimeOffset At, long WaitedMinutes);

public record ApplicationFileRow(Guid Id, ApplicationFileKind Kind, FileDto File, DateTimeOffset UploadedAt, bool ByAgent);

public record ApplicationDetail(
    ApplicationRow Application,
    List<ApplicationStepRow> History,
    List<ApplicationFileRow> Files,
    Guid? EnrollmentId,
    string? VisaNote,
    string? CancelReason,
    /// <summary>Stages staff can move it to from here (empty for agents).</summary>
    List<ApplicationStage> NextStages,
    bool CanEdit,
    bool CanCancel,
    /// <summary>Staff who move stages, upload letters and follow up the visa.</summary>
    bool CanProcess = false,
    /// <summary>The agreement version it goes through (staff only).</summary>
    Everest.Api.Partners.ApplicationRoute? Route = null,
    /// <summary>The CEO chooses the route (R04-01).</summary>
    bool CanChooseRoute = false,
    /// <summary>Everest's commission on it, for those who manage commissions.</summary>
    Everest.Api.Commissions.ApplicationCommission? Commission = null);

public record ApplicationsPage(List<ApplicationRow> Items, bool HasMore, Dictionary<ApplicationStage, int> Counts);

public record CreateApplicationRequest(Guid ProgramId, int IntakeYear, IntakeTerm IntakeTerm, decimal? Fee = null);

public record UpdateApplicationRequest(Guid ProgramId, int IntakeYear, IntakeTerm IntakeTerm, decimal Fee);

public record VisaRequest(VisaStatus Status, [MaxLength(500)] string? Note);

public record CancelApplicationRequest([Required, MaxLength(500)] string Reason, [MaxLength(1500)] string? Notes);

public record ResubmitRequest([MaxLength(2000)] string? Note);

public record StudentFileRow(Guid Id, StudentFileKind Kind, FileDto File, DateTimeOffset UploadedAt, bool ByAgent);

public record PortalStudentRow(
    Guid Id,
    string Code,
    string FullName,
    string? PassportNumber,
    string? PassportCountry,
    int Applications,
    ApplicationStage? LatestStage,
    DateTimeOffset CreatedAt);

public record PortalStudentProfile(
    Guid Id,
    string Code,
    string FullName,
    string? Nationality,
    string? PassportNumber,
    string? PassportCountry,
    DateOnly? BirthDate,
    string? Phone,
    string? Email,
    List<StudentFileRow> Files,
    List<ApplicationRow> Applications);

public record PortalSaveStudentRequest(
    [Required, MaxLength(200)] string FullName,
    [MaxLength(100)] string? Nationality,
    [MaxLength(50)] string? PassportNumber,
    [MaxLength(2)] string? PassportCountry,
    DateOnly? BirthDate,
    [MaxLength(40)] string? Phone,
    [EmailAddress, MaxLength(254)] string? Email);
