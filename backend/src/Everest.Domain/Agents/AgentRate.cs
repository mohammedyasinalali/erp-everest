using Everest.Domain.Common;

namespace Everest.Domain.Agents;

/// <summary>How an agent's share of a registration is worked out.</summary>
public enum AgentRateKind
{
    /// <summary>A set amount for each registration.</summary>
    Fixed,

    /// <summary>A percentage of what Everest itself gets on the registration.</summary>
    PercentOfEverest,

    /// <summary>A percentage of the tuition fee on the student's application.</summary>
    PercentOfFee,
}

/// <summary>
/// A line of an agent's own commission table: what was agreed with this agent for a university, one of its programs, or
/// everything else. Nothing is shared between agents: two agents can have different lines for the same program. The
/// most specific line in force on the registration's day decides, and the share entered is compared with it (R05-01).
/// </summary>
public class AgentRate : Entity
{
    public const int MaxNoteLength = 500;

    public Guid AgentId { get; private set; }

    /// <summary>Null for every university.</summary>
    public Guid? UniversityId { get; private set; }

    /// <summary>Null for every program of the university.</summary>
    public Guid? ProgramId { get; private set; }

    public AgentRateKind Kind { get; private set; }

    /// <summary>The amount, or the percentage.</summary>
    public decimal Value { get; private set; }

    /// <summary>The currency of a set amount; a percentage takes the currency of what it is a part of.</summary>
    public Currency? Currency { get; private set; }

    /// <summary>The first registration day it applies to.</summary>
    public DateOnly StartsOn { get; private set; }

    /// <summary>The last registration day it applies to; null while it is open.</summary>
    public DateOnly? EndsOn { get; private set; }

    public string? Note { get; private set; }

    /// <summary>A program's line beats its university's, which beats the line for everything.</summary>
    public int Specificity => ProgramId is not null ? 2 : UniversityId is not null ? 1 : 0;

    private AgentRate()
    {
    }

    public AgentRate(
        Guid agentId, Guid? universityId, Guid? programId, AgentRateKind kind, decimal value, Currency? currency,
        DateOnly startsOn, DateOnly? endsOn, string? note)
    {
        AgentId = agentId;
        Update(universityId, programId, kind, value, currency, startsOn, endsOn, note);
    }

    public void Update(
        Guid? universityId, Guid? programId, AgentRateKind kind, decimal value, Currency? currency,
        DateOnly startsOn, DateOnly? endsOn, string? note)
    {
        if (programId is not null && universityId is null)
        {
            throw new DomainException("A program's line names its university.");
        }

        if (value <= 0)
        {
            throw new DomainException("The commission must be more than zero.");
        }

        if (kind == AgentRateKind.Fixed ? currency is null : value > 100)
        {
            throw new DomainException(kind == AgentRateKind.Fixed ? "A set amount needs its currency." : "A percentage can't be more than 100.");
        }

        if (endsOn < startsOn)
        {
            throw new DomainException("The last day can't be before the first.");
        }

        UniversityId = universityId;
        ProgramId = programId;
        Kind = kind;
        Value = value;
        Currency = kind == AgentRateKind.Fixed ? currency : null;
        StartsOn = startsOn;
        EndsOn = endsOn;
        Note = Guard.Optional(note);
    }

    public bool Covers(DateOnly day) => StartsOn <= day && (EndsOn is null || day <= EndsOn);
}
