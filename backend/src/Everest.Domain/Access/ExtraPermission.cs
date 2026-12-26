using Everest.Domain.Common;

namespace Everest.Domain.Access;

/// <summary>
/// A permission a manager gave an employee on top of what their position holds. It works at once and stays until the
/// manager who gave it, the deputy or the CEO takes it back.
/// </summary>
public class ExtraPermission : Entity
{
    private ExtraPermission()
    {
    }

    public ExtraPermission(Guid userId, string permission, Guid grantedById, DateTimeOffset at)
    {
        if (userId == grantedById)
        {
            throw new DomainException("Nobody gives themselves a permission.", "userId");
        }

        UserId = userId;
        Permission = Guard.Required(permission, "The permission");
        GrantedById = grantedById;
        GrantedAt = at;
    }

    public Guid UserId { get; private set; }

    public string Permission { get; private set; } = null!;

    public Guid GrantedById { get; private set; }

    public DateTimeOffset GrantedAt { get; private set; }

    public Guid? RevokedById { get; private set; }

    public DateTimeOffset? RevokedAt { get; private set; }

    public void Revoke(Guid byId, DateTimeOffset at)
    {
        if (RevokedAt is not null)
        {
            throw new DomainException("This permission was already taken back.");
        }

        RevokedById = byId;
        RevokedAt = at;
    }
}
