namespace Everest.Domain.Agents;

/// <summary>
/// Whose book an agent is in (R03-02). Each market manager runs their own market; the founder's own
/// agents are hidden from both.
/// </summary>
public enum AgentPortfolio
{
    /// <summary>السوق العربي.</summary>
    Arab,

    /// <summary>السوق الإيراني.</summary>
    Iranian,

    /// <summary>محفظة المدير التنفيذي (المؤسس).</summary>
    Founder,
}
