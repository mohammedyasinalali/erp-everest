using Everest.Domain.Common;
using Everest.Domain.Files;

namespace Everest.Domain.Agents;

/// <summary>An external agent who brings students to the company and pays their installments.</summary>
public class Agent : Entity
{
    private readonly List<AgentOwnerPeriod> _owners = [];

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

    /// <summary>The market the agent is in; null only for old agents nobody placed yet (the management and the owner see those).</summary>
    public Guid? MarketId { get; private set; }

    public Market? Market { get; private set; }

    /// <summary>
    /// The agent this one works under (وكيل فرعي), or null. It stays an account of its own: its students, commissions and
    /// statement are never added to the main agent's (R03-01).
    /// </summary>
    public Guid? ParentId { get; private set; }

    public Agent? Parent { get; private set; }

    /// <param name="hasSubAgents">Whether other agents work under this one.</param>
    public void WorkUnder(Agent? parent, bool hasSubAgents)
    {
        if (parent is not null && (parent.Id == Id || parent.ParentId is not null || hasSubAgents))
        {
            throw new DomainException("A sub-agent works under a main agent, one level only.", "parentId");
        }

        Parent = parent;
        ParentId = parent?.Id;
    }

    /// <summary>The employee responsible for the account now (مسؤول الحساب); null if none yet.</summary>
    public Guid? OwnerId { get; private set; }

    /// <summary>Every owner the account has had, oldest first.</summary>
    public IReadOnlyCollection<AgentOwnerPeriod> Owners => _owners;

    public void MoveTo(Market market)
    {
        Market = market;
        MarketId = market.Id;
    }

    /// <summary>The first owner, set when the agent is added. Later changes go through <see cref="RequestTransfer"/>.</summary>
    public void SetFirstOwner(Guid ownerId, Guid setById, DateTimeOffset at)
    {
        if (OwnerId is not null || _owners.Count > 0)
        {
            throw new DomainException("The account already has an owner; transfer it instead.");
        }

        _owners.Add(new AgentOwnerPeriod(Id, ownerId, at, null, at.Year, setById));
        OwnerId = ownerId;
    }

    /// <summary>Asks to move the account to another employee (R03-04). It takes effect once approved.</summary>
    public AgentTransfer RequestTransfer(Guid toOwnerId, string reason, int appliesFromYear, Guid requestedById, DateTimeOffset at)
    {
        if (toOwnerId == OwnerId)
        {
            throw new DomainException("The account already belongs to this employee.", "toOwnerId");
        }

        if (appliesFromYear < at.Year - 1 || appliesFromYear > at.Year + 1)
        {
            throw new DomainException("The year the split applies from must be last year, this year or next year.", "appliesFromYear");
        }

        return new AgentTransfer(this, toOwnerId, reason, appliesFromYear, requestedById, at);
    }

    /// <summary>Approves a transfer: closes the current owner's period and opens the new one.</summary>
    public void ApproveTransfer(AgentTransfer transfer, Guid reviewerId, DateTimeOffset at, string? note = null)
    {
        if (transfer.AgentId != Id)
        {
            throw new DomainException("The transfer is for another agent.");
        }

        if (transfer.FromOwnerId != OwnerId)
        {
            throw new DomainException("The owner changed since this transfer was asked for.");
        }

        transfer.Close(AgentTransferStatus.Approved, reviewerId, at, note);
        foreach (var open in _owners.Where(o => o.EndedAt is null))
        {
            open.End(at);
        }

        _owners.Add(new AgentOwnerPeriod(Id, transfer.ToOwnerId, at, transfer.Reason, transfer.AppliesFromYear, reviewerId));
        OwnerId = transfer.ToOwnerId;
    }

    public static void RejectTransfer(AgentTransfer transfer, Guid reviewerId, DateTimeOffset at, string? note) =>
        transfer.Close(AgentTransferStatus.Rejected, reviewerId, at, note);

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
            throw new DomainException("Contract end date must be on or after its start date.", "contractEndsOn");
        }

        ContractStartsOn = startsOn;
        ContractEndsOn = endsOn;
    }

    public void Suspend() => Status = AgentStatus.Suspended;

    public void Activate() => Status = AgentStatus.Active;
}
