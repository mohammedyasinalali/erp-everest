using Everest.Domain.Common;

namespace Everest.Domain.Applications;

/// <summary>Who claims to have brought an application.</summary>
public enum ClaimantKind
{
    Agent,

    /// <summary>A sales consultant, through the inquiry they worked.</summary>
    Consultant,
}

public enum DisputeStatus
{
    Open,
    Resolved,
}

/// <summary>Who may settle a dispute (R03-03).</summary>
public enum DisputeAuthority
{
    /// <summary>Only the sales team's consultants claim it: the sales manager settles it.</summary>
    SalesManager,

    /// <summary>An agent is among the claimants: the deputy or the CEO settles it.</summary>
    Management,
}

/// <summary>
/// Conflicting claims to have brought one application (owner spec R03-03, and "agent ownership" in the core rules).
/// Every claim is kept. While the dispute is open the commission on it is not approved or paid. Priority goes to the
/// first eligible submission of the papers while the university protects it; the sales manager settles a dispute
/// inside the team, the deputy or the CEO one that involves an agent. Only the winner can benefit from the registration.
/// </summary>
public class SourceDispute : Entity
{
    public const int MaxTextLength = 1000;

    private readonly List<SourceClaim> _claims = [];

    public Guid ApplicationId { get; private set; }

    public DisputeStatus Status { get; private set; }

    public string? Note { get; private set; }

    public Guid OpenedById { get; private set; }

    public DateTimeOffset OpenedAt { get; private set; }

    public Guid? WinnerClaimId { get; private set; }

    public string? Decision { get; private set; }

    public Guid? ResolvedById { get; private set; }

    public DateTimeOffset? ResolvedAt { get; private set; }

    public IReadOnlyCollection<SourceClaim> Claims => _claims;

    private SourceDispute()
    {
    }

    /// <param name="incumbent">The source on record now (its claim dated by when it submitted).</param>
    /// <param name="challenger">The other source's claim.</param>
    public SourceDispute(Guid applicationId, SourceClaim incumbent, SourceClaim challenger, string? note, Guid openedById, DateTimeOffset at)
    {
        ApplicationId = applicationId;
        Status = DisputeStatus.Open;
        Note = Text(note, "The note");
        OpenedById = openedById;
        OpenedAt = at;
        incumbent.Attach(this, isIncumbent: true);
        _claims.Add(incumbent);
        AddClaim(challenger);
    }

    public bool IsOpen => Status == DisputeStatus.Open;

    public SourceClaim Incumbent => _claims.Single(c => c.IsIncumbent);

    public SourceClaim? Winner => _claims.SingleOrDefault(c => c.Id == WinnerClaimId);

    /// <summary>The deputy or the CEO when an agent is among the claimants; the sales manager otherwise.</summary>
    public DisputeAuthority Authority =>
        _claims.Any(c => c.Kind == ClaimantKind.Agent) ? DisputeAuthority.Management : DisputeAuthority.SalesManager;

    /// <summary>Another claim on the same application, while it's open. One claim per claimant.</summary>
    public void AddClaim(SourceClaim claim)
    {
        if (!IsOpen)
        {
            throw new DomainException("The dispute is settled.");
        }

        if (_claims.Any(c => c.SameClaimant(claim)))
        {
            throw new DomainException("This source has already claimed the application.");
        }

        claim.Attach(this, isIncumbent: false);
        _claims.Add(claim);
    }

    /// <summary>
    /// The claim the rule favours: the first eligible submission, unless the university's protection ran out before a
    /// later one came in, in which case the later one takes over (and so on). Null days mean no time limit.
    /// </summary>
    public SourceClaim Suggested(int? protectionDays)
    {
        var ordered = _claims.OrderBy(c => c.SubmittedOn).ThenBy(c => c.CreatedAt).ToList();
        var winner = ordered[0];
        foreach (var claim in ordered.Skip(1))
        {
            if (protectionDays is { } days && claim.SubmittedOn > winner.SubmittedOn.AddDays(days))
            {
                winner = claim;
            }
        }

        return winner;
    }

    /// <summary>Settles it for one claim, with the reason; the decision stands, and the others' claims are kept.</summary>
    public SourceClaim Resolve(Guid winnerClaimId, string? decision, Guid byId, DateTimeOffset at)
    {
        if (!IsOpen)
        {
            throw new DomainException("The dispute is already settled.");
        }

        var winner = _claims.SingleOrDefault(c => c.Id == winnerClaimId)
                     ?? throw new DomainException("Choose one of the claims.");
        Decision = Guard.Required(decision, "The reason for the decision");
        if (Decision.Length > MaxTextLength)
        {
            throw new DomainException("The reason is too long.");
        }

        WinnerClaimId = winner.Id;
        ResolvedById = byId;
        ResolvedAt = at;
        Status = DisputeStatus.Resolved;
        return winner;
    }

    internal static string? Text(string? value, string name)
    {
        var text = Guard.Optional(value);
        if (text is { Length: > MaxTextLength })
        {
            throw new DomainException($"{name} is too long.");
        }

        return text;
    }
}

/// <summary>One source's claim: who, when its papers were first eligible, and its evidence.</summary>
public class SourceClaim : Entity
{
    public Guid DisputeId { get; private set; }

    public ClaimantKind Kind { get; private set; }

    public Guid? AgentId { get; private set; }

    /// <summary>The consultant's account, for a consultant's claim.</summary>
    public Guid? ConsultantId { get; private set; }

    /// <summary>The day this source first sent eligible papers.</summary>
    public DateOnly SubmittedOn { get; private set; }

    public string? Evidence { get; private set; }

    public bool IsIncumbent { get; private set; }

    private SourceClaim()
    {
    }

    public SourceClaim(ClaimantKind kind, Guid claimantId, DateOnly submittedOn, string? evidence)
    {
        Kind = kind;
        AgentId = kind == ClaimantKind.Agent ? claimantId : null;
        ConsultantId = kind == ClaimantKind.Consultant ? claimantId : null;
        SubmittedOn = submittedOn;
        Evidence = SourceDispute.Text(evidence, "The evidence");
    }

    public Guid ClaimantId => AgentId ?? ConsultantId!.Value;

    internal bool SameClaimant(SourceClaim other) => other.Kind == Kind && other.ClaimantId == ClaimantId;

    internal void Attach(SourceDispute dispute, bool isIncumbent)
    {
        DisputeId = dispute.Id;
        IsIncumbent = isIncumbent;
    }
}
