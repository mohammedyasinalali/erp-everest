using System.Security.Claims;
using Everest.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace Everest.Api.Auth;

/// <summary>Adds the user's name and linked agent to the auth cookie so endpoints don't need a DB lookup.</summary>
internal sealed class EverestClaimsFactory(
    UserManager<ApplicationUser> userManager,
    RoleManager<IdentityRole<Guid>> roleManager,
    IOptions<IdentityOptions> options,
    TwoFactorRules twoFactor)
    : UserClaimsPrincipalFactory<ApplicationUser, IdentityRole<Guid>>(userManager, roleManager, options)
{
    protected override async Task<ClaimsIdentity> GenerateClaimsAsync(ApplicationUser user)
    {
        var identity = await base.GenerateClaimsAsync(user);
        identity.AddClaim(new Claim(EverestClaims.FullName, user.FullName));
        if (user.AgentId is { } agentId)
        {
            identity.AddClaim(new Claim(EverestClaims.AgentId, agentId.ToString()));
        }

        if (user.Position is { } position)
        {
            identity.AddClaim(new Claim(EverestClaims.Position, position));
        }

        if (user.MustChangePassword)
        {
            identity.AddClaim(new Claim(EverestClaims.MustChangePassword, "true"));
        }

        if (twoFactor.MustSetUp(user))
        {
            identity.AddClaim(new Claim(EverestClaims.MustSetUpTwoFactor, "true"));
        }

        return identity;
    }
}
