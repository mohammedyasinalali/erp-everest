using Everest.Domain.Common;

namespace Everest.Domain.Treasury;

public enum CashCountStatus
{
    /// <summary>The count agreed with the books.</summary>
    Matched,

    /// <summary>A difference waiting to be looked into.</summary>
    Open,

    /// <summary>Looked into, with what was found.</summary>
    Resolved,
}

/// <summary>
/// Counting a location against its books (R07-05): expected = opening + in − out; difference = counted − expected.
/// A difference stays open for investigation. It is never taken from the holder automatically, and it changes no
/// balance: a mistake is corrected with a reversal.
/// </summary>
public class CashCount : Entity
{
    public Guid LocationId { get; private set; }

    public DateOnly CountedOn { get; private set; }

    public DateTimeOffset CountedAt { get; private set; }

    public Guid ById { get; private set; }

    public decimal Expected { get; private set; }

    public decimal Counted { get; private set; }

    public decimal Difference { get; private set; }

    public CashCountStatus Status { get; private set; }

    public string? Resolution { get; private set; }

    public Guid? ResolvedById { get; private set; }

    public DateTimeOffset? ResolvedAt { get; private set; }

    private CashCount()
    {
    }

    public CashCount(Guid locationId, DateOnly countedOn, DateTimeOffset countedAt, Guid byId, decimal expected, decimal counted)
    {
        if (counted < 0 || decimal.Round(counted, 2) != counted)
        {
            throw new DomainException("The counted amount must be zero or more, with at most two decimals.");
        }

        LocationId = locationId;
        CountedOn = countedOn;
        CountedAt = countedAt;
        ById = byId;
        Expected = expected;
        Counted = counted;
        Difference = counted - expected;
        Status = Difference == 0 ? CashCountStatus.Matched : CashCountStatus.Open;
    }

    public void Resolve(Guid byId, DateTimeOffset at, string? note)
    {
        if (Status != CashCountStatus.Open)
        {
            throw new DomainException("Only an open difference can be resolved.");
        }

        Resolution = Guard.Optional(note) ?? throw new DomainException("Say what was found.");
        if (Resolution.Length > CashMovement.MaxNoteLength)
        {
            throw new DomainException("The note is too long.");
        }

        ResolvedById = byId;
        ResolvedAt = at;
        Status = CashCountStatus.Resolved;
    }
}
