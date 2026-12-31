using Everest.Domain.Common;
using Everest.Domain.Files;
using Everest.Domain.Partners;
using Everest.Domain.Students;
using Everest.Domain.Universities;

namespace Everest.Domain.Applications;

/// <summary>
/// An application (طلب) of one student to one program at one university. It becomes a registration
/// (تسجيل, an <see cref="Enrollment"/>) at final acceptance. Never deleted: cancelled with a reason.
/// </summary>
public class StudentApplication : Entity
{
    private readonly List<ApplicationStageChange> _history = [];
    private readonly List<ApplicationFile> _files = [];

    /// <summary>
    /// The student's code and this application's number among theirs, EVR-00013-2: given by the database when first saved.
    /// </summary>
    public string Code { get; private set; } = null!;

    public Guid StudentId { get; private set; }

    public Student Student { get; private set; } = null!;

    public Guid UniversityId { get; private set; }

    public University University { get; private set; } = null!;

    public Guid ProgramId { get; private set; }

    public UniversityProgram Program { get; private set; } = null!;

    public int IntakeYear { get; private set; }

    public IntakeTerm IntakeTerm { get; private set; }

    /// <summary>The program fee agreed for this student, copied from the program when applying.</summary>
    public Money Fee { get; private set; } = null!;

    /// <summary>The student's agent when the application was made; fixed afterwards.</summary>
    public Guid? AgentId { get; private set; }

    public ApplicationStage Stage { get; private set; } = ApplicationStage.Submitted;

    /// <summary>When the current stage began (server time).</summary>
    public DateTimeOffset StageChangedAt { get; private set; }

    /// <summary>What is missing, why it was rejected, …: the note of the latest stage change.</summary>
    public string? StageNote { get; private set; }

    public DateOnly? OfferExpiresOn { get; private set; }

    public VisaStatus VisaStatus { get; private set; } = VisaStatus.NotStarted;

    public string? VisaNote { get; private set; }

    public Guid? EnrollmentId { get; private set; }

    public Enrollment? Enrollment { get; private set; }

    public string? CancelReason { get; private set; }

    /// <summary>
    /// The route (مسار التقديم, R04-01): the agreement version the application goes through, directly with the
    /// university or through a company. Chosen by the CEO; the commission is worked out from this version.
    /// </summary>
    public Guid? AgreementId { get; private set; }

    public Agreement? Agreement { get; private set; }

    /// <summary>Why the route was changed after payment (the documented exception), or the CEO's note.</summary>
    public string? RouteNote { get; private set; }

    /// <summary>
    /// Who chose the route, and when. Both stay when the route of a paid application is withdrawn, so that the route
    /// chosen next is known to be a move after payment.
    /// </summary>
    public Guid? RouteSetById { get; private set; }

    public DateTimeOffset? RouteSetAt { get; private set; }

    /// <summary>
    /// Choosing another route now is the documented exception of R04-01: the student has paid, and the application
    /// has a route or had one that was withdrawn since.
    /// </summary>
    public bool RouteNeedsReason => IsPaid && (AgreementId is not null || RouteSetAt is not null);

    /// <summary>The student has paid (or a receipt is in): moving the route now is an exception.</summary>
    public bool IsPaid => Stage is ApplicationStage.PaymentUnderReview or ApplicationStage.FinalAcceptance or ApplicationStage.Completed;

    public IReadOnlyCollection<ApplicationStageChange> History => _history;

    public IReadOnlyCollection<ApplicationFile> Files => _files;

    /// <summary>Stages where the student is still waiting on the university: one such application per university.</summary>
    public static readonly ApplicationStage[] OpenStages =
    [
        ApplicationStage.Submitted,
        ApplicationStage.MissingPapers,
        ApplicationStage.PreliminaryAcceptance,
        ApplicationStage.PaymentUnderReview,
    ];

    private static readonly Dictionary<ApplicationStage, ApplicationStage[]> Next = new()
    {
        [ApplicationStage.Submitted] =
        [
            ApplicationStage.MissingPapers, ApplicationStage.PreliminaryAcceptance,
            ApplicationStage.PaymentUnderReview, ApplicationStage.Rejected,
        ],
        [ApplicationStage.MissingPapers] =
        [
            ApplicationStage.Submitted, ApplicationStage.PreliminaryAcceptance,
            ApplicationStage.PaymentUnderReview, ApplicationStage.Rejected,
        ],
        [ApplicationStage.PreliminaryAcceptance] =
        [
            ApplicationStage.MissingPapers, ApplicationStage.PaymentUnderReview,
            ApplicationStage.FinalAcceptance, ApplicationStage.Rejected,
        ],
        // Back to preliminary acceptance when the receipt isn't accepted.
        [ApplicationStage.PaymentUnderReview] =
        [
            ApplicationStage.MissingPapers, ApplicationStage.PreliminaryAcceptance,
            ApplicationStage.FinalAcceptance, ApplicationStage.Rejected,
        ],
        [ApplicationStage.FinalAcceptance] = [ApplicationStage.Completed],
        [ApplicationStage.Completed] = [],
        [ApplicationStage.Rejected] = [],
        [ApplicationStage.Cancelled] = [],
    };

    /// <summary>The file each stage needs before it can be reached.</summary>
    public static ApplicationFileKind? RequiredFile(ApplicationStage stage) => stage switch
    {
        ApplicationStage.PreliminaryAcceptance => ApplicationFileKind.PreliminaryAcceptance,
        ApplicationStage.PaymentUnderReview => ApplicationFileKind.PaymentReceipt,
        ApplicationStage.FinalAcceptance => ApplicationFileKind.FinalAcceptance,
        ApplicationStage.Completed => ApplicationFileKind.StudentCertificate,
        _ => null,
    };

    /// <summary>Stages that need a note explaining them.</summary>
    public static bool NeedsNote(ApplicationStage stage) =>
        stage is ApplicationStage.MissingPapers or ApplicationStage.Rejected;

    private StudentApplication()
    {
    }

    public StudentApplication(
        Student student, UniversityProgram program, int intakeYear, IntakeTerm intakeTerm, Money fee, Guid? byUserId, DateTimeOffset now)
    {
        Student = student;
        StudentId = student.Id;
        AgentId = student.AgentId;
        SetProgram(program, intakeYear, intakeTerm, fee);
        StageChangedAt = now;
        _history.Add(new ApplicationStageChange(this, null, ApplicationStage.Submitted, null, byUserId, now, TimeSpan.Zero));
    }

    public bool IsOpen => OpenStages.Contains(Stage);

    /// <summary>A registration exists: from here on only the deputy or the CEO may change or cancel it.</summary>
    public bool IsRegistered => Stage is ApplicationStage.FinalAcceptance or ApplicationStage.Completed;

    public bool IsClosed => Stage is ApplicationStage.Rejected or ApplicationStage.Cancelled;

    public IReadOnlyList<ApplicationStage> NextStages => Next[Stage];

    /// <summary>
    /// Another program, semester or fee. At another university the route chosen for the old one doesn't come along:
    /// choosing it is the CEO's alone (R04-01), so it waits for them again.
    /// </summary>
    /// <returns>True when the route was withdrawn.</returns>
    public bool Change(UniversityProgram program, int intakeYear, IntakeTerm intakeTerm, Money fee)
    {
        if (IsClosed)
        {
            throw new DomainException("A rejected or cancelled application can't be changed.");
        }

        var leavesRoute = AgreementId is not null && program.UniversityId != UniversityId;
        SetProgram(program, intakeYear, intakeTerm, fee);
        Enrollment?.Update(program.University, Enrollment.EnrolledOn, program.Name);
        if (!leavesRoute)
        {
            return false;
        }

        Agreement = null;
        AgreementId = null;
        RouteNote = null;
        if (!IsPaid)
        {
            RouteSetById = null;
            RouteSetAt = null;
        }

        return true;
    }

    public ApplicationFile AddFile(ApplicationFileKind kind, StoredFile file, Guid? uploadedById, Guid? agentId)
    {
        var added = new ApplicationFile(this, kind, file, uploadedById, agentId);
        _files.Add(added);
        return added;
    }

    /// <summary>
    /// Moves to the next stage, recording who, when (server time) and how long the last stage lasted.
    /// The visa status is never touched by this.
    /// </summary>
    public void MoveTo(ApplicationStage stage, string? note, Guid? byUserId, DateTimeOffset now, DateOnly? offerExpiresOn = null)
    {
        if (stage == ApplicationStage.Cancelled)
        {
            throw new DomainException("Use cancel, with a reason.");
        }

        if (!Next[Stage].Contains(stage))
        {
            throw new DomainException($"An application can't go from {Stage} to {stage}.");
        }

        note = Guard.Optional(note);
        if (NeedsNote(stage) && note is null)
        {
            throw new DomainException("Say what is missing or why it was rejected.", "note");
        }

        if (RequiredFile(stage) is { } kind && !_files.Any(f => f.Kind == kind))
        {
            throw new DomainException($"Upload the {kind} file first.", "file");
        }

        if (stage == ApplicationStage.FinalAcceptance && Enrollment is null)
        {
            throw new DomainException("Final acceptance creates the registration: call Register.");
        }

        if (stage == ApplicationStage.PreliminaryAcceptance && offerExpiresOn is not null)
        {
            OfferExpiresOn = offerExpiresOn;
        }

        Record(stage, note, byUserId, now);
    }

    /// <summary>Final acceptance: the application becomes a registration at the university.</summary>
    public Enrollment Register(DateOnly today, string? note, Guid? byUserId, DateTimeOffset now)
    {
        if (!Next[Stage].Contains(ApplicationStage.FinalAcceptance))
        {
            throw new DomainException($"An application can't go from {Stage} to {ApplicationStage.FinalAcceptance}.");
        }

        Enrollment = new Enrollment(Student, University, today, Program.Name);
        EnrollmentId = Enrollment.Id;
        MoveTo(ApplicationStage.FinalAcceptance, note, byUserId, now);
        return Enrollment;
    }

    public void Cancel(string reason, string notes, Guid? byUserId, DateTimeOffset now)
    {
        if (IsClosed)
        {
            throw new DomainException("The application is already closed.", "application");
        }

        var why = Guard.Required(reason, "reason");
        var what = Guard.Required(notes, "notes");
        CancelReason = why;
        // A registration it made is cancelled with it and kept (R01-04): it counts nowhere from here on.
        Enrollment?.Cancel(why, byUserId, now);
        Record(ApplicationStage.Cancelled, $"{why}\n{what}", byUserId, now);
    }

    /// <summary>
    /// Ties the application to an agreement version in force that covers its university. Once the student has
    /// paid, moving it to another route needs a written reason (R04-01: a documented exception).
    /// </summary>
    public void SetRoute(Agreement agreement, string? note, Guid byUserId, DateTimeOffset at)
    {
        if (IsClosed)
        {
            throw new DomainException("A rejected or cancelled application keeps its route.");
        }

        if (agreement.Status != AgreementStatus.Active)
        {
            throw new DomainException("Choose a version that is in force.");
        }

        if (!agreement.Partner.Covers(agreement, UniversityId))
        {
            throw new DomainException("That agreement doesn't cover this university.");
        }

        if (AgreementId == agreement.Id)
        {
            return;
        }

        note = Guard.Optional(note);
        if (RouteNeedsReason && note is null)
        {
            throw new RouteExceptionRequired();
        }

        Agreement = agreement;
        AgreementId = agreement.Id;
        RouteNote = note;
        RouteSetById = byUserId;
        RouteSetAt = at;
    }

    /// <summary>The agent who brought it, as a settled source dispute decided (R03-03); null for a direct one.</summary>
    public void SetSource(Guid? agentId) => AgentId = agentId;

    public void SetVisa(VisaStatus status, string? note)
    {
        VisaStatus = status;
        VisaNote = Guard.Optional(note);
    }

    private void Record(ApplicationStage stage, string? note, Guid? byUserId, DateTimeOffset now)
    {
        var waited = now - StageChangedAt;
        _history.Add(new ApplicationStageChange(this, Stage, stage, note, byUserId, now, waited < TimeSpan.Zero ? TimeSpan.Zero : waited));
        Stage = stage;
        StageNote = note;
        StageChangedAt = now;

        // The student certificate is what makes the agent's commission owed.
        if (stage == ApplicationStage.Completed)
        {
            Enrollment?.Commission?.BecomeDue();
        }
    }

    private void SetProgram(UniversityProgram program, int intakeYear, IntakeTerm intakeTerm, Money fee)
    {
        if (intakeYear is < 2000 or > 2100)
        {
            throw new DomainException("The intake year looks wrong.", "intakeYear");
        }

        if (fee.Amount <= 0)
        {
            throw new DomainException("The fee must be greater than zero.", "fee");
        }

        Program = program;
        ProgramId = program.Id;
        University = program.University;
        UniversityId = program.UniversityId;
        IntakeYear = intakeYear;
        IntakeTerm = intakeTerm;
        Fee = fee;
    }
}

/// <summary>One step in an application's life: from, to, who, when, and how long the previous stage lasted.</summary>
public class ApplicationStageChange : Entity
{
    public Guid ApplicationId { get; private set; }

    public ApplicationStage? From { get; private set; }

    public ApplicationStage To { get; private set; }

    public string? Note { get; private set; }

    public Guid? ById { get; private set; }

    public DateTimeOffset At { get; private set; }

    public TimeSpan Waited { get; private set; }

    private ApplicationStageChange()
    {
    }

    internal ApplicationStageChange(
        StudentApplication application, ApplicationStage? from, ApplicationStage to, string? note, Guid? byId, DateTimeOffset at, TimeSpan waited)
    {
        ApplicationId = application.Id;
        From = from;
        To = to;
        Note = note;
        ById = byId;
        At = at;
        Waited = waited;
    }
}

public class ApplicationFile : Entity
{
    public Guid ApplicationId { get; private set; }

    public ApplicationFileKind Kind { get; private set; }

    public Guid FileId { get; private set; }

    public StoredFile File { get; private set; } = null!;

    public Guid? UploadedById { get; private set; }

    /// <summary>Set when an agent uploaded it.</summary>
    public Guid? AgentId { get; private set; }

    private ApplicationFile()
    {
    }

    internal ApplicationFile(StudentApplication application, ApplicationFileKind kind, StoredFile file, Guid? uploadedById, Guid? agentId)
    {
        ApplicationId = application.Id;
        Kind = kind;
        File = file;
        FileId = file.Id;
        UploadedById = uploadedById;
        AgentId = agentId;
    }
}
