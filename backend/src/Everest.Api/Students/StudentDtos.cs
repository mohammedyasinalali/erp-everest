using System.ComponentModel.DataAnnotations;
using Everest.Api.Agents;
using Everest.Api.Common;
using Everest.Domain.Common;
using Everest.Domain.Students;
using Everest.Domain.Universities;

namespace Everest.Api.Students;

public enum StudentListFilter
{
    All,
    /// <summary>Came to the company directly, without an agent.</summary>
    Direct,
    MissingReceipts,
    PendingReview,
    /// <summary>Required papers for the degree they want aren't all on file.</summary>
    MissingPapers,
}

public record NamedRef(Guid Id, string Name);

public record StudentListItem(
    Guid Id,
    string Code,
    string FullName,
    string? Nationality,
    string? Phone,
    NamedRef? Agent,
    List<string> Universities,
    int Installments,
    int MissingReceipts,
    int PendingReview,
    /// <summary>The next installment still waiting for a receipt, if any.</summary>
    DateOnly? NextDueOn,
    /// <summary>Required papers still missing for the degree they want.</summary>
    int MissingPapers = 0);

public record StudentsSummary(int Total, int Direct, int WithMissingReceipts, int ReceiptsToReview);

public record StudentInstallmentRow(
    Guid Id,
    int Number,
    MoneyDto Amount,
    DateOnly DueOn,
    InstallmentStatus Status,
    int DaysOverdue,
    ReceiptDto? LatestReceipt,
    /// <summary>Amount and due date can change (no pending or confirmed receipt).</summary>
    bool CanEdit,
    /// <summary>Can be removed (no receipts at all).</summary>
    bool CanDelete);

public record EnrollmentCommission(
    MoneyDto Amount, CommissionStatus Status, DateOnly? PaidOn, NamedRef Agent,
    /// <summary>What the agent's own table gave when the share was entered, and why the share isn't that (R05-01).</summary>
    MoneyDto? Agreed = null,
    string? DifferenceReason = null);

/// <summary>The application that made the registration was cancelled (R01-04): it is kept, and counts nowhere.</summary>
public record EnrollmentCancellation(DateTimeOffset At, string? By, string Reason);

public record EnrollmentView(
    Guid Id,
    NamedRef University,
    string? Program,
    DateOnly EnrolledOn,
    EnrollmentCommission? Commission,
    List<StudentInstallmentRow> Installments,
    /// <summary>All installments, per currency.</summary>
    List<MoneyDto> Total,
    /// <summary>Installments with a confirmed receipt, per currency.</summary>
    List<MoneyDto> Paid,
    bool CanDelete,
    /// <summary>Whose book the profit counts in, fixed at the first confirmed payment (R03-04).</summary>
    string? CreditedTo = null,
    /// <summary>The signed-in user enters the agent's share on it (the account owner, the deputy, the CEO).</summary>
    bool CanSetCommission = false,
    /// <summary>What the agent's own commission table gives for this registration, for whoever enters the share.</summary>
    Everest.Api.Agents.AgreedShare? Agreed = null,
    /// <summary>
    /// The agent a share on this registration is for: the one it was recorded for, otherwise the agent the registration
    /// came through, who isn't always the student's (R03-03). Null when nobody is owed one.
    /// </summary>
    NamedRef? ShareAgent = null,
    /// <summary>Made from an application: its university and program are changed there, and it is cancelled there.</summary>
    bool FromApplication = false,
    EnrollmentCancellation? Cancelled = null,
    /// <summary>On a cancelled registration: the signed-in user may take away the share that wasn't paid.</summary>
    bool CanClearCommission = false);

public record StudentProfile(
    Guid Id,
    string FullName,
    string? Nationality,
    string? PassportNumber,
    string? Phone,
    string? Email,
    NamedRef? Agent,
    DateTimeOffset CreatedAt,
    List<EnrollmentView> Enrollments,
    string Code,
    string? PassportCountry,
    DateOnly? BirthDate,
    List<Everest.Api.Applications.StudentFileRow> Files,
    List<Everest.Api.Applications.ApplicationRow> Applications,
    /// <summary>The signed-in user may change a passport already on file.</summary>
    bool CanChangePassport,
    /// <summary>The student's ID in the old Excel files, when they came from an import.</summary>
    string? LegacyCode = null,
    Everest.Api.Applications.ApplicantDetails? Applicant = null,
    string FirstName = "",
    string? LastName = null,
    /// <summary>The signed-in user enters the agent's share when registering the student (the agent's account owner).</summary>
    bool CanSetCommission = false,
    /// <summary>The employee responsible for the student now.</summary>
    NamedRef? Responsible = null,
    /// <summary>Everyone who was responsible, the current one first.</summary>
    List<ResponsibleRow>? Responsibles = null,
    bool CanAssign = false,
    /// <summary>The signed-in user may open the agent's page (not another market's).</summary>
    bool CanOpenAgent = false,
    /// <summary>The signed-in user may change the student's details.</summary>
    bool CanEdit = false,
    /// <summary>The signed-in user may give the student to another agent, or to none.</summary>
    bool CanMoveAgent = false,
    /// <summary>
    /// A registration added by hand is an old one, dated before this day: the day the books opened (R01-02). Null
    /// while they aren't open yet.
    /// </summary>
    DateOnly? HandRegistrationsBefore = null);

/// <summary>One employee's time with a student. <see cref="SetBy"/> is null for those taken from the old inquiries.</summary>
public record ResponsibleRow(NamedRef Employee, DateTimeOffset StartedAt, DateTimeOffset? EndedAt, string? SetBy);

/// <summary>Null for nobody.</summary>
public record SetResponsibleRequest(Guid? UserId);

public record SaveStudentRequest(
    // Together with the space between them they fit the full name (200).
    [Required, MaxLength(100)] string FirstName,
    [Required, MaxLength(99)] string LastName,
    [MaxLength(100)] string? Nationality,
    /// <summary>Needed, with its country, to open a file (R01-01); only a file from the old records is saved without it.</summary>
    [MaxLength(50)] string? PassportNumber,
    [MaxLength(40)] string? Phone,
    [EmailAddress, MaxLength(254)] string? Email,
    /// <summary>The agent who brought the student; null if they came directly.</summary>
    Guid? AgentId,
    /// <summary>The passport's issuing country, ISO two letters (SY, IR, TR…). Required with a passport number.</summary>
    [MaxLength(2)] string? PassportCountry = null,
    DateOnly? BirthDate = null,
    /// <summary>The degree they want to study: it decides which papers their file needs.</summary>
    Degree? Degree = null,
    Gender? Gender = null,
    [MaxLength(200)] string? FatherName = null,
    [MaxLength(200)] string? MotherName = null);

public record InstallmentInput(decimal Amount, Currency Currency, DateOnly DueOn);

public record CreateEnrollmentRequest(
    Guid UniversityId,
    [MaxLength(200)] string? Program,
    DateOnly EnrolledOn,
    List<InstallmentInput>? Installments = null,
    /// <summary>The agent's commission, for students who came through an agent.</summary>
    MoneyDto? Commission = null,
    /// <summary>Why the share isn't what the agent's commission table gives.</summary>
    [MaxLength(Everest.Domain.Agents.AgentRate.MaxNoteLength)] string? CommissionReason = null);

public record UpdateEnrollmentRequest(Guid UniversityId, [MaxLength(200)] string? Program, DateOnly EnrolledOn);

/// <summary>Why a registration added by hand is cancelled (R01-04).</summary>
public record CancelEnrollmentRequest([Required, MaxLength(Everest.Domain.Students.Enrollment.MaxCancelReasonLength)] string Reason);

/// <summary>Null amount removes a commission that isn't paid yet.</summary>
/// <param name="Reason">Why the share isn't what the agent's commission table gives.</param>
public record SetCommissionRequest(MoneyDto? Amount, [MaxLength(Everest.Domain.Agents.AgentRate.MaxNoteLength)] string? Reason = null);

public record UniversityRow(Guid Id, string Name, string Country, string? City, int Students, bool HasLogo = false, int? ProtectionDays = null);

public record SaveUniversityRequest(
    [Required, MaxLength(200)] string Name,
    [Required, MaxLength(100)] string Country,
    [MaxLength(100)] string? City,
    /// <summary>Days the university protects the first source of a student's papers (R03-03); null for no limit.</summary>
    int? ProtectionDays = null);
