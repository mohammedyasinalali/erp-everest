using Everest.Domain.Common;

namespace Everest.Domain.Agents;

/// <summary>
/// Someone who works for an agent (R03-01): a name to call, with no account of their own. The students, the commissions
/// and the statement stay the agent's, however many people work there.
/// </summary>
public class AgentContact : Entity
{
    public Guid AgentId { get; private set; }

    public string FullName { get; private set; } = null!;

    /// <summary>What they do there (accountant, admissions…).</summary>
    public string? JobTitle { get; private set; }

    public string Phone { get; private set; } = null!;

    public string? Email { get; private set; }

    private AgentContact()
    {
    }

    public AgentContact(Guid agentId, string fullName, string? jobTitle, string phone, string? email)
    {
        AgentId = agentId;
        Update(fullName, jobTitle, phone, email);
    }

    public void Update(string fullName, string? jobTitle, string phone, string? email)
    {
        FullName = Guard.Required(fullName, nameof(FullName));
        JobTitle = Guard.Optional(jobTitle);
        Phone = Guard.Required(phone, nameof(Phone));
        Email = Guard.Optional(email);
    }
}
