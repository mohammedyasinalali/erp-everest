using Everest.Domain.Common;

namespace Everest.Domain.Grants;

/// <summary>What the university answered to an attempt.</summary>
public enum GrantAttemptOutcome
{
    Waiting,
    Accepted,
    Refused,

    /// <summary>Its sale was cancelled or the grant swapped before an answer.</summary>
    Dropped,
}

/// <summary>
/// One attempt to use a sold grant for a student at the university (R06-03, محاولات الاستخدام). The agreement may
/// allow only so many: see <see cref="Grant.AllowedAttempts"/>.
/// </summary>
public class GrantAttempt : Entity
{
    public Guid GrantId { get; private set; }

    public Guid SaleId { get; private set; }

    public Guid ApplicationId { get; private set; }

    public DateOnly On { get; private set; }

    public GrantAttemptOutcome Outcome { get; private set; } = GrantAttemptOutcome.Waiting;

    public DateOnly? AnsweredOn { get; private set; }

    public string? Note { get; private set; }

    public Guid RecordedById { get; private set; }

    public DateTimeOffset RecordedAt { get; private set; }

    private GrantAttempt()
    {
    }

    internal GrantAttempt(Guid grantId, Guid saleId, Guid applicationId, DateOnly on, string? note, Guid byId, DateTimeOffset at)
    {
        GrantId = grantId;
        SaleId = saleId;
        ApplicationId = applicationId;
        On = on;
        Note = Grant.Text(note, "The note", Grant.MaxNoteLength);
        RecordedById = byId;
        RecordedAt = at;
    }

    /// <summary>The university's answer. Accepted issues the grant to the student.</summary>
    public void Answer(bool accepted, GrantSale sale, DateOnly on, string? note)
    {
        if (Outcome != GrantAttemptOutcome.Waiting || sale.Id != SaleId)
        {
            throw new DomainException("This attempt already has its answer.");
        }

        if (on < On)
        {
            throw new DomainException("The answer can't come before the attempt.", "on");
        }

        if (!accepted && string.IsNullOrWhiteSpace(note))
        {
            throw new DomainException("Say why it was refused.", "note");
        }

        Note = Grant.Text(note, "The note", Grant.MaxNoteLength) ?? Note;
        Outcome = accepted ? GrantAttemptOutcome.Accepted : GrantAttemptOutcome.Refused;
        AnsweredOn = on;
        if (accepted)
        {
            sale.Track(ApplicationId, GrantIssuance.Issued, sale.DeliveredOn);
        }
    }

    public void Drop(DateOnly on)
    {
        if (Outcome == GrantAttemptOutcome.Waiting)
        {
            Outcome = GrantAttemptOutcome.Dropped;
            AnsweredOn = on;
        }
    }
}
