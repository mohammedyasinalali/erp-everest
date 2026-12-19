using Everest.Domain.Applications;
using Everest.Domain.Common;

namespace Everest.Domain.Tests;

/// <summary>Two sources claiming one application (owner spec R03-03).</summary>
public class SourceDisputeTests
{
    private static readonly DateOnly Day = new(2026, 10, 1);
    private static readonly DateTimeOffset At = new(2026, 11, 1, 9, 0, 0, TimeSpan.Zero);

    private static SourceClaim Agent(int day, Guid? id = null) => new(ClaimantKind.Agent, id ?? Guid.NewGuid(), Day.AddDays(day), null);

    private static SourceClaim Consultant(int day, Guid? id = null) => new(ClaimantKind.Consultant, id ?? Guid.NewGuid(), Day.AddDays(day), null);

    private static SourceDispute Dispute(SourceClaim incumbent, SourceClaim challenger) =>
        new(Guid.NewGuid(), incumbent, challenger, "Both sent the passport", Guid.NewGuid(), At);

    [Fact]
    public void The_first_papers_win_while_the_university_protects_them()
    {
        var first = Agent(0);
        var later = Agent(20);
        var dispute = Dispute(later, first);
        Assert.Same(first, dispute.Suggested(30));
        Assert.Same(first, dispute.Suggested(null));
        Assert.True(dispute.Incumbent == later && dispute.IsOpen);
    }

    [Fact]
    public void A_later_source_takes_over_once_the_protection_ran_out()
    {
        var first = Agent(0);
        var later = Consultant(45);
        Assert.Same(later, Dispute(first, later).Suggested(30));
        Assert.Same(first, Dispute(first, Consultant(30)).Suggested(30));
    }

    [Fact]
    public void An_agent_among_the_claimants_takes_it_to_the_management()
    {
        Assert.Equal(DisputeAuthority.SalesManager, Dispute(Consultant(0), Consultant(1)).Authority);
        Assert.Equal(DisputeAuthority.Management, Dispute(Consultant(0), Agent(1)).Authority);
    }

    [Fact]
    public void One_claim_per_source_and_none_after_the_decision()
    {
        var id = Guid.NewGuid();
        var dispute = Dispute(Agent(0, id), Consultant(1));
        Assert.Throws<DomainException>(() => dispute.AddClaim(Agent(5, id)));
        Assert.Throws<DomainException>(() => Dispute(Agent(0, id), Agent(1, id)));

        dispute.AddClaim(Agent(2));
        Assert.Equal(3, dispute.Claims.Count);

        dispute.Resolve(dispute.Incumbent.Id, "First papers", Guid.NewGuid(), At);
        Assert.Throws<DomainException>(() => dispute.AddClaim(Agent(3)));
    }

    [Fact]
    public void A_decision_names_one_of_the_claims_and_gives_its_reason()
    {
        var dispute = Dispute(Agent(0), Agent(1));
        Assert.Throws<DomainException>(() => dispute.Resolve(Guid.NewGuid(), "Reason", Guid.NewGuid(), At));
        Assert.Throws<DomainException>(() => dispute.Resolve(dispute.Incumbent.Id, " ", Guid.NewGuid(), At));
        Assert.True(dispute.IsOpen);

        var winner = dispute.Claims.Single(c => !c.IsIncumbent);
        Assert.Same(winner, dispute.Resolve(winner.Id, "Earlier papers", Guid.NewGuid(), At));
        Assert.Equal((DisputeStatus.Resolved, winner.Id), (dispute.Status, dispute.WinnerClaimId));
        Assert.Throws<DomainException>(() => dispute.Resolve(winner.Id, "Again", Guid.NewGuid(), At));
    }
}
