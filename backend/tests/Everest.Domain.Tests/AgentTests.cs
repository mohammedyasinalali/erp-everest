using Everest.Domain.Agents;
using Everest.Domain.Common;

namespace Everest.Domain.Tests;

public class AgentTests
{
    [Fact]
    public void New_agent_is_active() => Assert.Equal(AgentStatus.Active, TestData.Agent().Status);

    [Fact]
    public void Can_be_suspended_and_reactivated()
    {
        var agent = TestData.Agent();
        agent.Suspend();
        Assert.Equal(AgentStatus.Suspended, agent.Status);
        agent.Activate();
        Assert.Equal(AgentStatus.Active, agent.Status);
    }

    [Fact]
    public void Requires_a_name() =>
        Assert.Throws<DomainException>(() => new Agent("  ", "Turkey", "Istanbul", "+90"));

    [Fact]
    public void Contract_cannot_end_before_it_starts() =>
        Assert.Throws<DomainException>(() =>
            TestData.Agent().SetContract(new DateOnly(2027, 6, 30), new DateOnly(2026, 7, 12)));
}
