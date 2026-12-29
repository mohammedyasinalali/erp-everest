using Everest.Domain.Common;

namespace Everest.Domain.Documents;

/// <summary>
/// The CEO lets one person read one secret document until a time (R10-02). It names the document: nothing else in the
/// secret archive shows, and the access ends by itself.
/// </summary>
public class DocumentGrant : Entity
{
    public const int MaxDays = 90;
    public const int MaxReasonLength = 500;

    public Guid DocumentId { get; private set; }

    public Guid UserId { get; private set; }

    public Guid GrantedById { get; private set; }

    public DateTimeOffset EndsAt { get; private set; }

    public string? Reason { get; private set; }

    public DateTimeOffset? RevokedAt { get; private set; }

    public Guid? RevokedById { get; private set; }

    private DocumentGrant()
    {
    }

    public DocumentGrant(Document document, Guid userId, Guid grantedById, DateTimeOffset now, DateTimeOffset endsAt, string? reason)
    {
        if (!document.IsSecret)
        {
            throw new DomainException("Only a secret document needs a grant.");
        }

        if (userId == grantedById)
        {
            throw new DomainException("A grant is for someone else.", "userId");
        }

        if (endsAt <= now || endsAt > now.AddDays(MaxDays))
        {
            throw new DomainException($"A grant ends in the future, within {MaxDays} days.");
        }

        DocumentId = document.Id;
        UserId = userId;
        GrantedById = grantedById;
        EndsAt = endsAt;
        Reason = Guard.Optional(reason);
    }

    public bool InForce(DateTimeOffset at) => RevokedAt is null && EndsAt > at;

    public void Revoke(Guid byId, DateTimeOffset at)
    {
        if (!InForce(at))
        {
            throw new DomainException("The grant is already over.");
        }

        RevokedAt = at;
        RevokedById = byId;
    }
}
