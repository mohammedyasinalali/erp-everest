using Everest.Domain.Agents;
using Everest.Domain.Common;

namespace Everest.Domain.Students;

public class Student : Entity
{
    public string FullName { get; private set; } = null!;

    public string? Nationality { get; private set; }

    public string? PassportNumber { get; private set; }

    public string? Phone { get; private set; }

    public string? Email { get; private set; }

    /// <summary>The agent who brought this student. Null for students who came directly.</summary>
    public Guid? AgentId { get; private set; }

    public Agent? Agent { get; private set; }

    private Student()
    {
    }

    public Student(string fullName, Agent? agent = null)
    {
        FullName = Guard.Required(fullName, nameof(FullName));
        AssignAgent(agent);
    }

    public void UpdateDetails(string fullName, string? nationality, string? passportNumber, string? phone, string? email)
    {
        FullName = Guard.Required(fullName, nameof(FullName));
        Nationality = Guard.Optional(nationality);
        PassportNumber = Guard.Optional(passportNumber);
        Phone = Guard.Optional(phone);
        Email = Guard.Optional(email);
    }

    public void AssignAgent(Agent? agent)
    {
        Agent = agent;
        AgentId = agent?.Id;
    }
}
