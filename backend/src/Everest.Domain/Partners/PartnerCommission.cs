using Everest.Domain.Applications;
using Everest.Domain.Common;
using Everest.Domain.Files;

namespace Everest.Domain.Partners;

/// <summary>Where Everest's commission on one application stands (R05-03).</summary>
public enum PartnerCommissionStatus
{
    /// <summary>متوقعة: the route is set, no eligibility condition is met yet.</summary>
    Expected,

    /// <summary>مشروطة: some of the agreement's conditions are met.</summary>
    Conditional,

    /// <summary>مستوفية: every condition is met; waiting for the deputy's review.</summary>
    Met,

    /// <summary>مؤكدة: the deputy reviewed and confirmed the amount.</summary>
    Confirmed,

    /// <summary>مفوترة: an invoice was sent to the partner (only when the partner needs one).</summary>
    Invoiced,

    /// <summary>محصّلة جزئياً.</summary>
    PartlyCollected,

    /// <summary>محصّلة كلياً.</summary>
    Collected,

    /// <summary>A review claim is open: nothing moves until it is decided.</summary>
    UnderReview,

    /// <summary>Settled: what was not collected was written off as an approved loss.</summary>
    Closed,
}

/// <summary>Why a review claim was opened (R05-04).</summary>
public enum ClaimReason
{
    /// <summary>The partner refused to pay the commission.</summary>
    PartnerRejected,

    /// <summary>The partner disputes the amount or the eligibility.</summary>
    PartnerDisputed,

    /// <summary>The university rejected or the application was cancelled after the student paid.</summary>
    ApplicationClosed,
}

public enum ClaimDecision
{
    /// <summary>The commission stands as it was.</summary>
    Restored,

    /// <summary>Part or all of what was not collected is written off.</summary>
    LossApproved,
}

/// <summary>Raised when an entered amount differs from what the agreement gives and no reason was written.</summary>
public sealed class CommissionReasonRequired(string message, string field) : DomainException(message, field);

/// <summary>
/// Everest's commission from the paying partner on one application (R05-01, R05-03, R05-04). It is opened when the
/// CEO chooses the route, priced from that agreement version, moves with the agreement's eligibility conditions, is
/// confirmed by the deputy, then invoiced and collected in cash, restricted balance or scholarships. A refusal or a
/// dispute opens a review claim; nothing is ever settled automatically.
/// </summary>
public class PartnerCommission : Entity
{
    private readonly List<CommissionCollection> _collections = [];
    private readonly List<CommissionClaim> _claims = [];
    private readonly List<CommissionEvidence> _evidence = [];

    public Guid ApplicationId { get; private set; }

    public StudentApplication Application { get; private set; } = null!;

    public Guid AgreementId { get; private set; }

    public Agreement Agreement { get; private set; } = null!;

    public Currency Currency { get; private set; }

    /// <summary>
    /// What the agreement gives on the application's fee, or on what the student paid the university so far; null when it
    /// can't tell (none of its rules fits the student, nothing paid yet, or another currency).
    /// </summary>
    public decimal? Calculated { get; private set; }

    /// <summary>The commission before tax, as entered (the agreement's figure unless someone changed it).</summary>
    public decimal Gross { get; private set; }

    public decimal Tax { get; private set; }

    /// <summary>Additions on top of the commission (bonus).</summary>
    public decimal Bonus { get; private set; }

    /// <summary>Why the entered commission differs from the agreement (R05-01: the difference and its reason are kept).</summary>
    public string? ExceptionReason { get; private set; }

    public Guid? EnteredById { get; private set; }

    public DateTimeOffset? EnteredAt { get; private set; }

    public DateOnly? ExpectedOn { get; private set; }

    /// <summary>The agreement's eligibility conditions, copied when the route was chosen.</summary>
    public List<EligibilityCondition> Required { get; private set; } = [];

    /// <summary>What proves each condition, and when (R04-03).</summary>
    public IReadOnlyCollection<CommissionEvidence> Evidence => _evidence;

    public List<EligibilityCondition> MetConditions => Required.Where(c => _evidence.Any(e => e.Condition == c)).ToList();

    public PartnerCommissionStatus Status { get; private set; }

    public decimal? ConfirmedAmount { get; private set; }

    public string? ConfirmNote { get; private set; }

    public Guid? ConfirmedById { get; private set; }

    public DateTimeOffset? ConfirmedAt { get; private set; }

    public string? InvoiceNumber { get; private set; }

    public DateOnly? InvoicedOn { get; private set; }

    /// <summary>The entitlement before it last went down, and when (R05-02: kept for the agent's share to be reviewed).</summary>
    public decimal? ReducedFrom { get; private set; }

    public DateOnly? ReducedOn { get; private set; }

    public IReadOnlyCollection<CommissionCollection> Collections => _collections;

    public IReadOnlyCollection<CommissionClaim> Claims => _claims;

    public decimal Total => Gross - Tax + Bonus;

    /// <summary>What the partner owes: the confirmed amount once confirmed, the entered total before.</summary>
    public decimal Entitlement => ConfirmedAmount ?? Total;

    public decimal CollectedTotal => _collections.Where(c => c.ReversedAt is null).Sum(c => c.Amount);

    public decimal Losses => _claims.Sum(c => c.ApprovedLoss ?? 0);

    public decimal Outstanding => Entitlement - CollectedTotal - Losses;

    /// <summary>What Everest can still count on: the entitlement less approved losses. The agent's share never goes above it (R05-02).</summary>
    public decimal Net => Entitlement - Losses;

    public CommissionClaim? OpenClaim => _claims.SingleOrDefault(c => c.Decision is null);

    public bool IsConfirmed => ConfirmedAmount is not null;

    /// <summary>
    /// The student paid more after the deputy confirmed a commission on the amount paid: the agreement now gives another
    /// figure, shown for the deputy to confirm again. Nothing changes by itself.
    /// </summary>
    public bool NeedsReconfirmation => CanReconfirm && ExceptionReason is null && Calculated is { } c && c != Gross;

    private bool CanReconfirm =>
        IsConfirmed && Agreement?.Base == CommissionBase.AmountPaid && OpenClaim is null && Status != PartnerCommissionStatus.Closed;

    private PartnerCommission()
    {
    }

    /// <summary>Opens the commission when the route is chosen.</summary>
    public static PartnerCommission Open(StudentApplication application, Agreement agreement, Money? paid = null)
    {
        var commission = new PartnerCommission { Application = application, ApplicationId = application.Id };
        commission.Price(agreement, application.Fee, paid, AgreementSubject.Of(application));
        return commission;
    }

    /// <summary>The CEO chose another route: priced again from the new agreement. Not once the deputy confirmed it.</summary>
    public void Reroute(Agreement agreement, Money fee, Money? paid, AgreementSubject subject, DateOnly today)
    {
        EnsureBeforeConfirmation();
        if (agreement.Id == AgreementId)
        {
            return;
        }

        var before = Total;
        Price(agreement, fee, paid, subject);
        NoteReduction(before, today);
    }

    /// <summary>
    /// The application changed, or the student paid the university: the agreement's figure follows, and so does the
    /// entered one unless it was changed by hand. A confirmed commission keeps its amount; one on the amount paid shows
    /// the new figure for the deputy to confirm again.
    /// </summary>
    public void Reprice(Money fee, Money? paid, AgreementSubject subject, DateOnly today)
    {
        if (OpenClaim is not null || Status == PartnerCommissionStatus.Closed)
        {
            return;
        }

        var calculated = Agreement.Calculate(fee, paid, subject)?.Amount;
        if (IsConfirmed)
        {
            if (Agreement.Base == CommissionBase.AmountPaid && calculated is not null)
            {
                Calculated = calculated;
            }

            return;
        }

        var before = Total;
        if (ExceptionReason is null && calculated is { } amount)
        {
            Gross = amount;
        }
        else if (calculated is null && Calculated == Gross)
        {
            // The agreement no longer says: its old figure isn't left standing as if it did.
            Gross = 0;
        }

        Calculated = calculated;
        NoteReduction(before, today);
    }

    public void SetAmounts(decimal gross, decimal tax, decimal bonus, DateOnly? expectedOn, string? reason, Guid byUserId, DateTimeOffset at, DateOnly today)
    {
        EnsureBeforeConfirmation();
        foreach (var amount in new[] { gross, tax, bonus })
        {
            _ = new Money(amount, Currency);
        }

        if (tax > gross + bonus)
        {
            throw new DomainException("The tax can't be more than the commission.", "tax");
        }

        reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        if (reason is { Length: > 1000 })
        {
            throw new DomainException("The reason is too long.");
        }

        if (Calculated is { } calculated && gross != calculated && reason is null)
        {
            throw new CommissionReasonRequired(
                $"The agreement gives {calculated:0.##} {Currency}. Write why this commission is different.", "reason");
        }

        var before = Total;
        Gross = gross;
        Tax = tax;
        Bonus = bonus;
        ExpectedOn = expectedOn;
        ExceptionReason = Calculated is { } c && gross != c ? reason : null;
        EnteredById = byUserId;
        EnteredAt = at;
        NoteReduction(before, today);
    }

    /// <summary>
    /// Records what proves a condition and its date (R04-03): a file, or its reference in writing such as the acceptance
    /// code. Proving it again corrects it. No money is recorded.
    /// </summary>
    public CommissionEvidence Prove(EligibilityCondition condition, DateOnly on, string? reference, Guid? fileId, Guid byUserId,
        DateTimeOffset at, DateOnly today)
    {
        EnsureBeforeConfirmation();
        if (!Required.Contains(condition))
        {
            throw new DomainException("That condition isn't in this agreement.", "condition");
        }

        if (on > today)
        {
            throw new DomainException("The date can't be in the future.", "provenOn");
        }

        var evidence = _evidence.SingleOrDefault(e => e.Condition == condition);
        if (evidence is null)
        {
            _evidence.Add(evidence = new CommissionEvidence(this, condition));
        }

        evidence.Set(on, reference, fileId, byUserId, at);
        Status = StatusFromConditions();
        return evidence;
    }

    /// <summary>It was recorded by mistake: the condition is open again.</summary>
    public void Withdraw(EligibilityCondition condition)
    {
        EnsureBeforeConfirmation();
        _evidence.RemoveAll(e => e.Condition == condition);
        Status = StatusFromConditions();
    }

    /// <summary>
    /// The deputy's review (R05-01). A different amount from the entered total needs a note. A commission on the amount
    /// paid is confirmed again when the student pays more, never under what was already collected.
    /// </summary>
    public void Confirm(decimal? amount, string? note, Guid byUserId, DateTimeOffset at, DateOnly today)
    {
        var again = CanReconfirm;
        if (Status != PartnerCommissionStatus.Met && !again)
        {
            throw new DomainException("Only a commission whose conditions are all met can be confirmed.");
        }

        var before = Entitlement;
        var total = again && ExceptionReason is null && Calculated is { } now ? now - Tax + Bonus : Total;
        var confirmed = amount ?? total;
        _ = new Money(confirmed, Currency);
        if (confirmed <= 0)
        {
            throw new DomainException("Enter the confirmed amount.", "amount");
        }

        note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (confirmed != total && note is null)
        {
            throw new CommissionReasonRequired("Write why the confirmed amount differs from the entered one.", "note");
        }

        if (confirmed < Losses + CollectedTotal)
        {
            throw new DomainException("The confirmed amount can't be less than what was collected and the losses already approved.", "amount");
        }

        if (total != Total)
        {
            Gross = Calculated!.Value;
        }

        ConfirmedAmount = confirmed;
        ConfirmNote = note;
        ConfirmedById = byUserId;
        ConfirmedAt = at;
        NoteReduction(before, today);
        Status = Settled();
    }

    public void Invoice(string number, DateOnly on)
    {
        if (Status != PartnerCommissionStatus.Confirmed)
        {
            throw new DomainException("Only a confirmed commission with nothing collected yet can be invoiced.");
        }

        number = number?.Trim() ?? string.Empty;
        if (number.Length is 0 or > 64)
        {
            throw new DomainException("Write the invoice number.", "number");
        }

        InvoiceNumber = number;
        InvoicedOn = on;
        Status = PartnerCommissionStatus.Invoiced;
    }

    /// <summary>
    /// Money, restricted balance or scholarships received from the partner (R05-03). Never more than what is outstanding.
    /// Cash comes with the treasury receipt that brought it in (<paramref name="movementId"/>), so it's entered once.
    /// </summary>
    public CommissionCollection Collect(CollectionType kind, decimal amount, DateOnly on, string? note, Guid byUserId, DateTimeOffset at,
        Guid? movementId = null)
    {
        if (Status is not (PartnerCommissionStatus.Confirmed or PartnerCommissionStatus.Invoiced or PartnerCommissionStatus.PartlyCollected))
        {
            throw new DomainException("Collections are recorded on a confirmed commission with something outstanding.");
        }

        _ = new Money(amount, Currency);
        if (amount <= 0)
        {
            throw new DomainException("Enter the amount received.", "amount");
        }

        if (amount > Outstanding)
        {
            throw new DomainException(
                $"Only {Outstanding:0.##} {Currency} is outstanding. Record the extra as an advance or a difference for review.", "amount");
        }

        if (movementId is not null && kind != CollectionType.Cash)
        {
            throw new DomainException("Only cash comes in through the treasury.");
        }

        var collection = new CommissionCollection(this, kind, amount, on, note, byUserId, at, movementId);
        _collections.Add(collection);
        Status = Settled();
        return collection;
    }

    /// <summary>The treasury receipt a cash collection came with was reversed: that amount is outstanding again.</summary>
    public void TakeBack(CommissionCollection collection, Guid byUserId, DateTimeOffset at)
    {
        if (!_collections.Contains(collection))
        {
            throw new DomainException("That collection isn't on this commission.");
        }

        collection.Reverse(byUserId, at);
        // A review claim, or a loss already written off, stays as it was decided.
        if (OpenClaim is null)
        {
            Status = Settled();
        }
    }

    /// <summary>
    /// Whether a review claim can be opened: none is open, and there is something left to review. A commission already
    /// collected can still be claimed back by the partner (R05-04: the university refuses the student after it paid);
    /// only one written off with nothing collected has nothing left.
    /// </summary>
    public bool CanBeReviewed => OpenClaim is null && (Status != PartnerCommissionStatus.Closed || CollectedTotal > 0);

    /// <summary>Opens a review claim (R05-04). The commission stays where it is until the claim is decided.</summary>
    public CommissionClaim OpenReview(ClaimReason reason, string details, Guid? byUserId, DateTimeOffset at)
    {
        if (OpenClaim is not null)
        {
            throw new DomainException("A review claim is already open on this commission.");
        }

        if (!CanBeReviewed)
        {
            throw new DomainException("This commission was written off and nothing of it was collected: there is nothing left to review.");
        }

        var claim = new CommissionClaim(this, reason, details, Status, byUserId, at);
        _claims.Add(claim);
        Status = PartnerCommissionStatus.UnderReview;
        return claim;
    }

    /// <summary>
    /// The deputy or the CEO decides a claim. A loss is written off, and they say how much of it the agent gives back by
    /// their agreement: nothing is taken from an agent without that decision.
    /// </summary>
    public void Decide(CommissionClaim claim, ClaimDecision decision, decimal? approvedLoss, decimal? recoverFromAgent, string? note, Guid byUserId, DateTimeOffset at, DateOnly today)
    {
        if (!_claims.Contains(claim) || claim.Decision is not null)
        {
            throw new DomainException("This claim is already decided.");
        }

        if (decision == ClaimDecision.LossApproved)
        {
            if (approvedLoss is not { } loss || loss <= 0)
            {
                throw new DomainException("Enter the approved loss.", "approvedLoss");
            }

            _ = new Money(loss, Currency);
            if (loss > Outstanding)
            {
                // What was collected is still held: it is a loss only once it went back to the partner.
                throw new DomainException(Outstanding == 0 && CollectedTotal > 0
                    ? "All of it was collected, so nothing is lost yet. Reverse in the treasury what the partner takes back, then approve the loss."
                    : $"The loss can't be more than what is outstanding ({Outstanding:0.##} {Currency}).", "approvedLoss");
            }

            if (recoverFromAgent is { } back)
            {
                _ = new Money(back, Currency);
                if (Application.AgentId is null)
                {
                    throw new DomainException("This student has no agent to recover it from.", "recoverFromAgent");
                }

                if (back <= 0 || back > loss)
                {
                    throw new DomainException("What is recovered from the agent is part of the loss, or all of it.", "recoverFromAgent");
                }
            }
        }

        var before = Net;
        claim.Close(decision, decision == ClaimDecision.LossApproved ? approvedLoss : null,
            decision == ClaimDecision.LossApproved ? recoverFromAgent : null, note, byUserId, at);
        Status = Settled();

        // A written-off loss lowers what Everest gets: keep when, so an agent's share above it shows for review (R05-02).
        if (Net < before)
        {
            ReducedFrom = before;
            ReducedOn = today;
        }
    }

    private void Price(Agreement agreement, Money fee, Money? paid, AgreementSubject subject)
    {
        Agreement = agreement;
        AgreementId = agreement.Id;
        Currency = agreement.Currency;
        Calculated = agreement.Calculate(fee, paid, subject)?.Amount;
        Gross = Calculated ?? 0;
        Tax = 0;
        Bonus = 0;
        ExceptionReason = null;
        Required = [.. agreement.Conditions];
        Status = StatusFromConditions();
    }

    private void EnsureBeforeConfirmation()
    {
        if (OpenClaim is not null)
        {
            throw new DomainException("A review claim is open: decide it first.", "commission");
        }

        if (IsConfirmed || Status == PartnerCommissionStatus.Closed)
        {
            throw new DomainException("The deputy already confirmed this commission: it can't be changed.", "commission");
        }
    }

    private PartnerCommissionStatus StatusFromConditions() =>
        MetConditions.Count == Required.Count ? PartnerCommissionStatus.Met
        : MetConditions.Count == 0 ? PartnerCommissionStatus.Expected
        : PartnerCommissionStatus.Conditional;

    private PartnerCommissionStatus Settled()
    {
        if (Losses > 0 && Outstanding == 0)
        {
            return PartnerCommissionStatus.Closed;
        }

        if (!IsConfirmed)
        {
            return StatusFromConditions();
        }

        return Outstanding == 0 ? PartnerCommissionStatus.Collected
            : CollectedTotal > 0 ? PartnerCommissionStatus.PartlyCollected
            : InvoiceNumber is not null ? PartnerCommissionStatus.Invoiced
            : PartnerCommissionStatus.Confirmed;
    }

    private void NoteReduction(decimal before, DateOnly today)
    {
        if (Entitlement < before)
        {
            ReducedFrom = before;
            ReducedOn = today;
        }
    }
}

/// <summary>What the partner paid against a commission, and in what form (R05-03).</summary>
public class CommissionCollection : Entity
{
    public Guid CommissionId { get; private set; }

    public CollectionType Kind { get; private set; }

    public decimal Amount { get; private set; }

    public DateOnly ReceivedOn { get; private set; }

    public string? Note { get; private set; }

    public Guid RecordedById { get; private set; }

    public DateTimeOffset RecordedAt { get; private set; }

    /// <summary>The treasury receipt the cash came in with; null for a balance or scholarships, which never touch the treasury.</summary>
    public Guid? MovementId { get; private set; }

    /// <summary>Taken back with the receipt it came with, entered by mistake. Kept, and no longer counted.</summary>
    public DateTimeOffset? ReversedAt { get; private set; }

    public Guid? ReversedById { get; private set; }

    private CommissionCollection()
    {
    }

    internal CommissionCollection(PartnerCommission commission, CollectionType kind, decimal amount, DateOnly on, string? note, Guid byUserId,
        DateTimeOffset at, Guid? movementId)
    {
        note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (note is { Length: > 1000 })
        {
            throw new DomainException("The note is too long.");
        }

        CommissionId = commission.Id;
        Kind = kind;
        Amount = amount;
        ReceivedOn = on;
        Note = note;
        RecordedById = byUserId;
        RecordedAt = at;
        MovementId = movementId;
    }

    internal void Reverse(Guid byUserId, DateTimeOffset at)
    {
        if (ReversedAt is not null)
        {
            throw new DomainException("It's already taken back.");
        }

        ReversedAt = at;
        ReversedById = byUserId;
    }
}

/// <summary>What proves one of the agreement's conditions, and its date (R04-03).</summary>
public class CommissionEvidence : Entity
{
    public const int MaxReferenceLength = 500;

    public Guid CommissionId { get; private set; }

    public EligibilityCondition Condition { get; private set; }

    /// <summary>The date on the proof: of the payment, the acceptance, the confirmation…</summary>
    public DateOnly ProvenOn { get; private set; }

    /// <summary>The acceptance code, the receipt's number, or what was checked.</summary>
    public string? Reference { get; private set; }

    public Guid? FileId { get; private set; }

    /// <summary>Null for one ticked before proofs were kept.</summary>
    public Guid? RecordedById { get; private set; }

    public DateTimeOffset RecordedAt { get; private set; }

    private CommissionEvidence()
    {
    }

    internal CommissionEvidence(PartnerCommission commission, EligibilityCondition condition)
    {
        CommissionId = commission.Id;
        Condition = condition;
    }

    internal void Set(DateOnly on, string? reference, Guid? fileId, Guid byUserId, DateTimeOffset at)
    {
        reference = Guard.Optional(reference);
        if (reference?.Length > MaxReferenceLength)
        {
            throw new DomainException("The reference is too long.", "reference");
        }

        if (reference is null && fileId is null)
        {
            throw new DomainException("Attach the proof, or write its reference.", "reference");
        }

        ProvenOn = on;
        Reference = reference;
        FileId = fileId;
        RecordedById = byUserId;
        RecordedAt = at;
    }
}

/// <summary>A paper kept with a claim: the partner's refusal, a letter, a statement (R05-04).</summary>
public class CommissionClaimFile : Entity
{
    public Guid ClaimId { get; private set; }

    public Guid FileId { get; private set; }

    public StoredFile File { get; private set; } = null!;

    public Guid AddedById { get; private set; }

    public DateTimeOffset AddedAt { get; private set; }

    private CommissionClaimFile()
    {
    }

    internal CommissionClaimFile(CommissionClaim claim, StoredFile file, Guid byUserId, DateTimeOffset at)
    {
        ClaimId = claim.Id;
        File = file;
        FileId = file.Id;
        AddedById = byUserId;
        AddedAt = at;
    }
}

/// <summary>A refused or disputed commission under review (R05-04): reason, papers, decision and the approved loss.</summary>
public class CommissionClaim : Entity
{
    private readonly List<CommissionClaimFile> _files = [];

    public Guid CommissionId { get; private set; }

    public ClaimReason Reason { get; private set; }

    public string Details { get; private set; } = string.Empty;

    /// <summary>Where the commission was when the claim opened; a restored commission goes back there.</summary>
    public PartnerCommissionStatus StatusBefore { get; private set; }

    /// <summary>Null when the system opened it (the application was closed after payment).</summary>
    public Guid? OpenedById { get; private set; }

    public DateTimeOffset OpenedAt { get; private set; }

    public ClaimDecision? Decision { get; private set; }

    public decimal? ApprovedLoss { get; private set; }

    /// <summary>How much of the loss the agent gives back, as their agreement says. Null when nothing.</summary>
    public decimal? RecoverFromAgent { get; private set; }

    /// <summary>What the agent owes for it in the treasury: it's settled there, by a receipt or against what they're owed.</summary>
    public Guid? RecoveryId { get; private set; }

    public IReadOnlyCollection<CommissionClaimFile> Files => _files;

    public string? DecisionNote { get; private set; }

    public Guid? DecidedById { get; private set; }

    public DateTimeOffset? DecidedAt { get; private set; }

    private CommissionClaim()
    {
    }

    internal CommissionClaim(PartnerCommission commission, ClaimReason reason, string details, PartnerCommissionStatus before, Guid? byUserId, DateTimeOffset at)
    {
        details = details?.Trim() ?? string.Empty;
        if (details.Length is 0 or > 2000)
        {
            throw new DomainException("Write what the partner said or why the claim is opened.", "details");
        }

        CommissionId = commission.Id;
        Reason = reason;
        Details = details;
        StatusBefore = before;
        OpenedById = byUserId;
        OpenedAt = at;
    }

    /// <summary>Papers can come in at any time, after the decision too.</summary>
    public CommissionClaimFile Attach(StoredFile file, Guid byUserId, DateTimeOffset at)
    {
        var added = new CommissionClaimFile(this, file, byUserId, at);
        _files.Add(added);
        return added;
    }

    public void RecoverThrough(Guid obligationId) => RecoveryId = obligationId;

    internal void Close(ClaimDecision decision, decimal? loss, decimal? recoverFromAgent, string? note, Guid byUserId, DateTimeOffset at)
    {
        note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (note is null || note.Length > 2000)
        {
            throw new DomainException("Write the decision.", "note");
        }

        Decision = decision;
        ApprovedLoss = loss;
        RecoverFromAgent = recoverFromAgent;
        DecisionNote = note;
        DecidedById = byUserId;
        DecidedAt = at;
    }
}
