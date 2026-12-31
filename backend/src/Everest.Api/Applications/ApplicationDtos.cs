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
    DateTimeOffset CreatedAt,
    /// <summary>The acceptance letters that came out, on a student's file only.</summary>
    List<ApplicationFileRow>? Letters = null);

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
    Everest.Api.Commissions.ApplicationCommission? Commission = null,
    /// <summary>The viewer sees the agent's page too; one who is only responsible for the student doesn't.</summary>
    bool CanOpenAgent = false,
    /// <summary>For whoever chooses the route: another one now needs its reason in writing (R04-01, after payment).</summary>
    bool RouteNeedsReason = false);

public record ApplicationsPage(List<ApplicationRow> Items, bool HasMore, Dictionary<ApplicationStage, int> Counts);

public record CreateApplicationRequest(Guid ProgramId, int IntakeYear, IntakeTerm IntakeTerm, decimal? Fee = null);

public record ProgramChoice(Guid ProgramId, decimal? Fee = null);

/// <summary>Several programs for one student in one step, all for the same semester.</summary>
public record ApplyRequest(
    int IntakeYear, IntakeTerm IntakeTerm, [Required, MinLength(1), MaxLength(StudentRecords.MaxPrograms)] List<ProgramChoice> Programs);

public record UpdateApplicationRequest(Guid ProgramId, int IntakeYear, IntakeTerm IntakeTerm, decimal Fee);

public record VisaRequest(VisaStatus Status, [MaxLength(500)] string? Note);

/// <summary>Both are written down: the reason in a line, and what happened in the notes.</summary>
public record CancelApplicationRequest([Required, MaxLength(500)] string Reason, [Required, MaxLength(1500)] string Notes);

public record ResubmitRequest([MaxLength(2000)] string? Note);

/// <summary><paramref name="CanRemove"/>: the viewer may take it off the file (until the student applies).</summary>
public record StudentFileRow(Guid Id, StudentFileKind Kind, FileDto File, DateTimeOffset UploadedAt, bool ByAgent, bool CanRemove);

public record PortalStudentRow(
    Guid Id,
    string Code,
    string FullName,
    string? PassportNumber,
    string? PassportCountry,
    /// <summary>Where each of their applications stands, the latest change first.</summary>
    List<ApplicationStage> Stages,
    DateTimeOffset CreatedAt,
    /// <summary>Papers still missing for the degree they want.</summary>
    int MissingPapers);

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
    List<ApplicationRow> Applications,
    ApplicantDetails Applicant,
    /// <summary>The kinds Everest has on file, including papers another agent sent (which this one doesn't open).</summary>
    List<StudentFileKind> PapersOnFile,
    string FirstName,
    string? LastName);

public record ApplicantDetails(Degree? Degree, Gender? Gender, string? FatherName, string? MotherName)
{
    public static ApplicantDetails Of(Student s) => new(s.Degree, s.Gender, s.FatherName, s.MotherName);
}

public record PortalSaveStudentRequest(
    // Together with the space between them they fit the full name (200).
    [Required, MaxLength(100)] string FirstName,
    [Required, MaxLength(99)] string LastName,
    [MaxLength(100)] string? Nationality,
    // The passport and its country are needed every time an agent saves a file: StudentRecords.PassportMissing.
    [MaxLength(50)] string? PassportNumber,
    [MaxLength(2)] string? PassportCountry,
    DateOnly? BirthDate,
    [MaxLength(40)] string? Phone,
    [EmailAddress, MaxLength(254)] string? Email,
    Degree? Degree = null,
    Gender? Gender = null,
    [MaxLength(200)] string? FatherName = null,
    [MaxLength(200)] string? MotherName = null);
