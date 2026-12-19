using Everest.Domain.Access;
using Everest.Domain.Common;

namespace Everest.Domain.Tests;

/// <summary>A manager's delegation to an employee (owner spec R11-03).</summary>
public class DelegationTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 16, 9, 0, 0, TimeSpan.Zero);
    private static readonly Guid Manager = Guid.NewGuid();
    private static readonly Guid Employee = Guid.NewGuid();
    private static readonly Guid Deputy = Guid.NewGuid();

    private static Delegation New(int days = 7, DateTimeOffset? startsAt = null) =>
        new(Manager, Employee, ["leads.all", "grants.view", "leads.all"], "Leave", startsAt ?? Now, (startsAt ?? Now).AddDays(days), Now);

    [Fact]
    public void It_works_only_once_approved_and_only_between_its_start_and_its_end()
    {
        var d = New(startsAt: Now.AddDays(1));
        Assert.Equal(["grants.view", "leads.all"], d.Permissions);
        Assert.False(d.IsActive(Now.AddDays(2)));

        d.Approve(Deputy, Now, null);
        Assert.False(d.IsActive(Now));
        Assert.True(d.IsActive(Now.AddDays(1)));
        Assert.True(d.IsActive(Now.AddDays(8).AddSeconds(-1)));
        Assert.False(d.IsActive(Now.AddDays(8)));
    }

    [Fact]
    public void It_needs_a_scope_a_reason_another_person_and_a_bounded_future_end()
    {
        Assert.Throws<DomainException>(() => new Delegation(Manager, Manager, ["a"], "r", Now, Now.AddDays(1), Now));
        Assert.Throws<DomainException>(() => new Delegation(Manager, Employee, [], "r", Now, Now.AddDays(1), Now));
        Assert.Throws<DomainException>(() => new Delegation(Manager, Employee, ["a"], " ", Now, Now.AddDays(1), Now));
        Assert.Throws<DomainException>(() => new Delegation(Manager, Employee, ["a"], "r", Now.AddDays(-2), Now.AddDays(-1), Now));
        Assert.Throws<DomainException>(() => New(days: Delegation.MaxDays + 1));
        Assert.Equal(DelegationStatus.Pending, New(days: Delegation.MaxDays).Status);
    }

    [Fact]
    public void Someone_else_decides_once_and_a_refusal_gives_its_reason()
    {
        var d = New();
        Assert.Throws<DomainException>(() => d.Approve(Manager, Now, null));
        Assert.Throws<DomainException>(() => d.Approve(Employee, Now, null));
        Assert.Throws<DomainException>(() => d.Reject(Deputy, Now, " "));
        Assert.Throws<DomainException>(() => d.Approve(Deputy, Now.AddDays(7), null));
        Assert.Equal(DelegationStatus.Pending, d.Status);

        d.Reject(Deputy, Now, "Not needed");
        Assert.Equal((DelegationStatus.Rejected, "Not needed"), (d.Status, d.DecisionNote));
        Assert.Throws<DomainException>(() => d.Approve(Deputy, Now, null));
        Assert.Throws<DomainException>(() => d.Revoke(Manager, Now));
    }

    [Fact]
    public void Ending_it_early_stops_it_at_once()
    {
        var d = New();
        d.Approve(Deputy, Now, null);
        d.Revoke(Manager, Now.AddDays(1));
        Assert.Equal(DelegationStatus.Revoked, d.Status);
        Assert.False(d.IsActive(Now.AddDays(2)));
        Assert.Throws<DomainException>(() => d.Revoke(Manager, Now.AddDays(2)));
    }
}
