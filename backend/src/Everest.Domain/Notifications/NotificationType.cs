namespace Everest.Domain.Notifications;

/// <summary>What happened. The app shows each type with its own wording, in the reader's language.</summary>
public enum NotificationType
{
    /// <summary>To staff: an agent uploaded a bank receipt.</summary>
    ReceiptUploaded,

    /// <summary>To the agent: staff confirmed their receipt.</summary>
    ReceiptConfirmed,

    /// <summary>To the agent: staff rejected their receipt (with the reason).</summary>
    ReceiptRejected,

    /// <summary>To the agent: their due commissions were paid.</summary>
    CommissionsPaid,

    /// <summary>To admins: an employee asked for leave.</summary>
    LeaveRequested,

    /// <summary>To the employee: their leave was approved.</summary>
    LeaveApproved,

    /// <summary>To the employee: their leave was rejected (with the reason).</summary>
    LeaveRejected,

    /// <summary>To a staff member: someone gave them a task.</summary>
    TaskAssigned,

    /// <summary>To the task's creator: it was finished and needs their approval.</summary>
    TaskAwaitingApproval,

    /// <summary>To the task's creator: someone else finished it (no approval needed).</summary>
    TaskCompleted,

    /// <summary>To the assignee: their finished task was approved.</summary>
    TaskApproved,

    /// <summary>To the assignee: their task was sent back (with the note).</summary>
    TaskReturned,
    ApplicationSubmitted,
    ApplicationStageChanged,
    ApplicationChanged,
    AgentTransferRequested,
    AgentTransferReviewed,

    /// <summary>To the management: a large amount or a sensitive change, as it happened (R12-03). Data["kind"] says which.</summary>
    Alert,

    /// <summary>To the management: the day's report is ready.</summary>
    DailyReportReady,

    /// <summary>To whoever holds a location: money was sent to it and waits for them to confirm it arrived (R07-02).</summary>
    CashTransferIncoming,

    /// <summary>To the deputy and the CEO: an employee put their own money into their custody (R07-02).</summary>
    PersonalFundingRequested,

    /// <summary>To the CEO: a pay contract, item or adjustment waits for approval. Never carries the amount.</summary>
    PayrollApprovalNeeded,

    /// <summary>To an employee: their payslip for a month is ready.</summary>
    PayslipReady,

    /// <summary>To the CEO: a cost centre's budget for a month waits for approval (R08-02).</summary>
    BudgetApprovalNeeded,

    /// <summary>To whoever proposed a budget: the CEO approved or rejected it.</summary>
    BudgetDecided,

    /// <summary>To the CEO: spending would pass a budget and waits for leave to overrun it (R08-02).</summary>
    OverrunRequested,

    /// <summary>To whoever asked: the CEO allowed or refused an overrun.</summary>
    OverrunDecided,

    /// <summary>To the CEO and the deputy: a seller asks to sell a grant at or under its capital (R06-02).</summary>
    GrantLossRequested,

    /// <summary>To the sellers: a sale at or under a grant's capital was approved down to a price.</summary>
    GrantLossApproved,

    /// <summary>
    /// To the consultant answerable for it, their manager and the deputy: a student's advance from Everest is past due
    /// (R02-04). Once a day while it stays unpaid.
    /// </summary>
    AdvanceLate,

    /// <summary>
    /// To whoever settles it: two sources claim the same application (R03-03). The sales manager for a dispute inside
    /// the team, the deputy and the CEO for one that involves an agent.
    /// </summary>
    SourceDisputeOpened,

    /// <summary>To those who decide claims: a partner refused or disputes a commission, or its application closed after payment (R05-04).</summary>
    CommissionClaimOpened,

    /// <summary>To whoever opened a claim: it was decided.</summary>
    CommissionClaimDecided,

    /// <summary>To whoever opened it and the consultants who claimed: a source dispute was settled.</summary>
    SourceDisputeResolved,

    /// <summary>To the employee: a manager gave them permissions on top of their position's.</summary>
    PermissionsGranted,

    /// <summary>To the employee: permissions given to them were taken back.</summary>
    PermissionsRevoked,

    /// <summary>To the CEO and the deputy: an employee is leaving and their account waits for a decision (R09-04).</summary>
    DepartureOpened,

    /// <summary>To the deputy: a document was archived, with the reason (R10-02).</summary>
    DocumentArchived,

    /// <summary>To the person named: the CEO opened one secret document for them until a time (R10-02).</summary>
    DocumentShared,

    /// <summary>To an employee: they are now responsible for a student.</summary>
    StudentAssigned,

    /// <summary>To an employee's manager: an excuse, overtime or a correction of a day's times waits for them (R09-01).</summary>
    AttendanceRequested,

    /// <summary>To the employee: their manager decided on something about their attendance.</summary>
    AttendanceDecided,

    /// <summary>To the admissions manager: an application was cancelled before registration, with the reason (R01-04).</summary>
    ApplicationCancelled,

    /// <summary>To whoever approves offers: an offer below the minimum, with cashback or an exception waits (R02-02).</summary>
    OfferApprovalNeeded,

    /// <summary>To whoever made the offer: it was approved or rejected. Data["status"] says which.</summary>
    OfferDecided,

    /// <summary>
    /// To those who review commissions: Everest's own commission is below the agent's share on a registration, entered
    /// or already paid, because it went down or was opened below it (R05-02). A difference to review; nothing is taken
    /// back by itself.
    /// </summary>
    AgentShareAboveEverest,

    /// <summary>To admissions: an agent uploaded the student certificate and it waits for their check (R01-02).</summary>
    CertificateUploaded,

    /// <summary>
    /// To whoever chooses routes (the CEO): an application moved to another university, so the route chosen for the
    /// old one was withdrawn and waits to be chosen again (R04-01).
    /// </summary>
    ApplicationRouteWithdrawn,

    /// <summary>
    /// To the deputy, the admissions manager and the employee who answers for the student: the application's route was
    /// moved after the student paid, with the reason written for it (R04-01: a documented exception, told to those concerned).
    /// </summary>
    ApplicationRouteChanged,
}
