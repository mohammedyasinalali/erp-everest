using Everest.Infrastructure.Identity;

namespace Everest.Api.Auth;

/// <summary>
/// Who must use two-step sign-in (R11: management and accounting). Auth:RequireTwoFactor turns the
/// requirement off, for local development only; it is on unless set to false.
/// </summary>
internal sealed class TwoFactorRules(IConfiguration configuration)
{
    public bool Enforced => configuration.GetValue("Auth:RequireTwoFactor", true);

    public bool IsRequired(ApplicationUser user) => Enforced && Positions.RequiresTwoFactor(user.Position);

    /// <summary>Required for the user's position, and not turned on yet: the API waits until they do.</summary>
    public bool MustSetUp(ApplicationUser user) => IsRequired(user) && !user.TwoFactorEnabled;
}
