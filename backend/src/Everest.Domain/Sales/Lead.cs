using Everest.Domain.Common;
using Everest.Domain.Students;

namespace Everest.Domain.Sales;

/// <summary>Where an inquiry came from (R02-01).</summary>
public enum LeadSource
{
    Referral,
    Broadcast,
    Social,
    Website,
    WalkIn,
    PhoneCall,
    Other,
}

public enum LeadStatus
{
    New,
    Contacted,
    Negotiating,
    Converted,
    Lost,
}

/// <summary>
/// An inquiry handled by a sales consultant (R02-01): who asked, where they came from, what they want and when to
/// follow up. It becomes a student by passport, without entering anything twice; the referral and its date stay here.
/// </summary>
public class Lead : Entity
{
    private readonly List<LeadNote> _notes = [];

    public string FullName { get; private set; } = null!;

    public string Phone { get; private set; } = null!;

    public LeadSource Source { get; private set; }

    public string? Interest { get; private set; }

    public DateOnly? FollowUpOn { get; private set; }

    public Guid ConsultantId { get; private set; }

    /// <summary>The broadcast it answered, when known. A broadcast lead without one is not attributed to any broadcast.</summary>
    public string? BroadcastRef { get; private set; }

    /// <summary>Who referred them: a name, and the student when the referrer is one of ours.</summary>
    public string? ReferrerName { get; private set; }

    public Guid? ReferrerStudentId { get; private set; }

    public Student? ReferrerStudent { get; private set; }

    public LeadStatus Status { get; private set; } = LeadStatus.New;

    public string? LostReason { get; private set; }

    public Guid? StudentId { get; private set; }

    public Student? Student { get; private set; }

    public DateTimeOffset? ConvertedAt { get; private set; }

    public Guid CreatedById { get; private set; }

    public Offer? Offer { get; private set; }

    public IReadOnlyCollection<LeadNote> Notes => _notes;

    /// <summary>Counts toward a broadcast's or a referral's results only when it is linked to one (R02-05).</summary>
    public bool IsAttributed => Source switch
    {
        LeadSource.Broadcast => BroadcastRef is not null,
        LeadSource.Referral => ReferrerName is not null || ReferrerStudentId is not null,
        _ => true,
    };

    private Lead()
    {
    }

    public Lead(string fullName, string phone, LeadSource source, Guid consultantId, Guid createdById)
    {
        ConsultantId = consultantId;
        CreatedById = createdById;
        Update(fullName, phone, source, null, null, null, null, null);
    }

    public void Update(
        string fullName,
        string phone,
        LeadSource source,
        string? interest,
        DateOnly? followUpOn,
        string? broadcastRef,
        string? referrerName,
        Student? referrerStudent)
    {
        FullName = Guard.Required(fullName, nameof(FullName));
        Phone = Guard.Required(phone, nameof(Phone));
        Source = source;
        Interest = Guard.Optional(interest);
        FollowUpOn = followUpOn;
        BroadcastRef = source == LeadSource.Broadcast ? Guard.Optional(broadcastRef) : null;
        ReferrerName = source == LeadSource.Referral ? Guard.Optional(referrerName) ?? referrerStudent?.FullName : null;
        ReferrerStudent = source == LeadSource.Referral ? referrerStudent : null;
        ReferrerStudentId = ReferrerStudent?.Id;
    }

    public void AssignTo(Guid consultantId) => ConsultantId = consultantId;

    /// <summary>A call or a meeting: what was said and when to follow up next.</summary>
    public LeadNote AddNote(string text, DateOnly? nextFollowUpOn, Guid byUserId, DateTimeOffset at)
    {
        EnsureOpen();
        var note = new LeadNote(this, text, byUserId, at);
        _notes.Add(note);
        FollowUpOn = nextFollowUpOn;
        if (Status == LeadStatus.New)
        {
            Status = LeadStatus.Contacted;
        }

        return note;
    }

    public void MarkLost(string reason)
    {
        EnsureOpen();
        LostReason = Guard.Required(reason, nameof(LostReason));
        Status = LeadStatus.Lost;
        FollowUpOn = null;
    }

    public void Reopen()
    {
        if (Status != LeadStatus.Lost)
        {
            throw new DomainException("Only a lost inquiry can be reopened.");
        }

        LostReason = null;
        Status = Offer is null ? LeadStatus.Contacted : LeadStatus.Negotiating;
    }

    /// <summary>The inquiry becomes this student (new, or found by passport). It stays as the record of how they came.</summary>
    public void ConvertTo(Student student, DateTimeOffset at)
    {
        EnsureOpen();
        Student = student;
        StudentId = student.Id;
        ConvertedAt = at;
        Status = LeadStatus.Converted;
        FollowUpOn = null;
    }

    /// <summary>A price offer: the first one is kept; later rounds change only the final price (R02-02).</summary>
    public Offer MakeOffer(Money basePrice, decimal minimum, decimal price, decimal cashback, DateOnly? validUntil, string? exception, Guid byUserId, DateTimeOffset at)
    {
        if (Status == LeadStatus.Lost)
        {
            throw new DomainException("Reopen the inquiry first.");
        }

        if (Offer is null)
        {
            Offer = new Offer(this, basePrice, minimum, price, cashback, validUntil, exception, byUserId, at);
        }
        else
        {
            Offer.Revise(basePrice, minimum, price, cashback, validUntil, exception, byUserId, at);
        }

        if (Status is LeadStatus.New or LeadStatus.Contacted)
        {
            Status = LeadStatus.Negotiating;
        }

        return Offer;
    }

    private void EnsureOpen()
    {
        if (Status is LeadStatus.Converted or LeadStatus.Lost)
        {
            throw new DomainException("This inquiry is closed.");
        }
    }
}

public class LeadNote : Entity
{
    public Guid LeadId { get; private set; }

    public string Text { get; private set; } = null!;

    public Guid ById { get; private set; }

    public DateTimeOffset At { get; private set; }

    private LeadNote()
    {
    }

    internal LeadNote(Lead lead, string text, Guid byId, DateTimeOffset at)
    {
        LeadId = lead.Id;
        Text = Guard.Required(text, nameof(Text));
        ById = byId;
        At = at;
    }
}
