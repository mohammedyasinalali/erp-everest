using Everest.Domain.Common;
using Everest.Domain.Files;

namespace Everest.Domain.Agents;

/// <summary>An official paper exchanged between the company and an agent (contract, ID, bank details…).</summary>
public class AgentDocument : Entity
{
    public Guid AgentId { get; private set; }

    public Agent Agent { get; private set; } = null!;

    public AgentDocumentType Type { get; private set; }

    public string Title { get; private set; } = null!;

    public Guid FileId { get; private set; }

    public StoredFile File { get; private set; } = null!;

    /// <summary>Unknown for papers uploaded before this was recorded.</summary>
    public Guid? UploadedById { get; private set; }

    private AgentDocument()
    {
    }

    public AgentDocument(Agent agent, AgentDocumentType type, string title, StoredFile file, Guid? uploadedById = null)
    {
        Agent = agent;
        AgentId = agent.Id;
        Type = type;
        Title = Guard.Required(title, nameof(Title));
        File = file;
        FileId = file.Id;
        UploadedById = uploadedById;
    }
}
