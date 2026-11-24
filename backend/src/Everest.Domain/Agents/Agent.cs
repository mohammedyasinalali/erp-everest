using Everest.Domain.Common;
using Everest.Domain.Files;

namespace Everest.Domain.Agents;

/// <summary>An external agent who brings students to the company and pays their installments.</summary>
public class Agent : Entity
{
    public string FullName { get; private set; } = null!;

    public string Country { get; private set; } = null!;

    public string City { get; private set; } = null!;

    public string Phone { get; private set; } = null!;

    public string? Email { get; private set; }

    public AgentStatus Status { get; private set; } = AgentStatus.Active;

    public DateOnly? ContractStartsOn { get; private set; }

    public DateOnly? ContractEndsOn { get; private set; }

    public string? Notes { get; set; }

    /// <summary>The agent's logo on the fee PDFs they download (Everest's when null); null for none.</summary>
    public Guid? LogoFileId { get; private set; }

    public void SetLogo(StoredFile? file) => LogoFileId = file?.Id;

    private Agent()
    {
    }

    public Agent(string fullName, string country, string city, string phone, string? email = null)
    {
        UpdateContact(fullName, country, city, phone, email);
    }

    public void UpdateContact(string fullName, string country, string city, string phone, string? email)
    {
        FullName = Guard.Required(fullName, nameof(FullName));
        Country = Guard.Required(country, nameof(Country));
        City = Guard.Required(city, nameof(City));
        Phone = Guard.Required(phone, nameof(Phone));
        Email = Guard.Optional(email);
    }

    public void SetContract(DateOnly? startsOn, DateOnly? endsOn)
    {
        if (startsOn is not null && endsOn is not null && endsOn < startsOn)
        {
            throw new DomainException("Contract end date must be on or after its start date.");
        }

        ContractStartsOn = startsOn;
        ContractEndsOn = endsOn;
    }

    public void Suspend() => Status = AgentStatus.Suspended;

    public void Activate() => Status = AgentStatus.Active;
}
