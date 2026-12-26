using Everest.Domain.Agents;
using Microsoft.AspNetCore.Identity;

namespace Everest.Infrastructure.Identity;

/// <summary>A login account. Agent accounts are linked to exactly one <see cref="Agent"/>, which can have one for each of its staff.</summary>
public class ApplicationUser : IdentityUser<Guid>
{
    public ApplicationUser()
    {
        Id = Guid.CreateVersion7();
        SecurityStamp = Guid.NewGuid().ToString();
    }

    public string FullName { get; set; } = null!;

    /// <summary>Set only for users in the Agent role.</summary>
    public Guid? AgentId { get; set; }

    public Agent? Agent { get; set; }

    /// <summary>One of <see cref="Positions"/> for company accounts; null for agent accounts.</summary>
    public string? Position { get; set; }

    /// <summary>Deactivated users cannot sign in. Accounts are never deleted, to keep history intact.</summary>
    public bool IsActive { get; set; } = true;

    /// <summary>
    /// Set when an admin chose the password (new account or reset). The user must pick their own
    /// before doing anything else; the API refuses other requests until they do.
    /// </summary>
    public bool MustChangePassword { get; set; }

    /// <summary>ar, en or tr.</summary>
    public string PreferredLanguage { get; set; } = "ar";

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? LastSignInAt { get; set; }
}
