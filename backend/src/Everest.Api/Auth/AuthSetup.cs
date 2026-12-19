using System.Threading.RateLimiting;
using Everest.Infrastructure.Identity;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;

namespace Everest.Api.Auth;

internal static class AuthSetup
{
    public const string LoginRateLimit = "login";

    /// <summary>How long a "remember me" sign-in lasts (renewed while in use, like a normal session).</summary>
    public static readonly TimeSpan RememberMeFor = TimeSpan.FromDays(14);

    public static IServiceCollection AddEverestAuth(
        this IServiceCollection services, IHostEnvironment environment, IConfiguration configuration)
    {
        services
            .AddIdentityCore<ApplicationUser>(options =>
            {
                options.User.RequireUniqueEmail = true;
                options.Password.RequiredLength = 10;
                options.Password.RequireNonAlphanumeric = false;
                options.Password.RequireUppercase = false;
                options.Password.RequireLowercase = true;
                options.Password.RequireDigit = true;
                options.Lockout.MaxFailedAccessAttempts = 5;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
                options.Lockout.AllowedForNewUsers = true;
            })
            .AddRoles<IdentityRole<Guid>>()
            .AddEntityFrameworkStores<EverestDbContext>()
            .AddClaimsPrincipalFactory<EverestClaimsFactory>()
            .AddTokenProvider<AuthenticatorTokenProvider<ApplicationUser>>(TokenOptions.DefaultAuthenticatorProvider)
            .AddSignInManager();

        services.AddAuthentication(IdentityConstants.ApplicationScheme).AddIdentityCookies();

        services.ConfigureApplicationCookie(options =>
        {
            options.Cookie.Name = "everest.auth";
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Strict;
            options.Cookie.SecurePolicy = environment.IsDevelopment()
                ? CookieSecurePolicy.SameAsRequest
                : CookieSecurePolicy.Always;
            // A normal session; "remember me" sets its own, longer expiry at sign-in (RememberMeFor).
            options.ExpireTimeSpan = TimeSpan.FromHours(8);
            options.SlidingExpiration = true;

            // A leaving employee whose account was stopped, or whose handover time ran out, isn't signed in any more
            // (R09-04). Checked on every request, so it holds for a session, a page or a link that was already open.
            options.Events.OnValidatePrincipal = async ctx =>
            {
                await SecurityStampValidator.ValidatePrincipalAsync(ctx);
                if (ctx.Principal is { } principal && principal.IsStaff()
                    && Guid.TryParse(principal.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value, out var userId)
                    && (await AccessNow.ForRequestAsync(ctx.HttpContext, userId)).Blocked)
                {
                    ctx.RejectPrincipal();
                }
            };

            // This is an API: answer with status codes instead of redirecting to a login page.
            options.Events.OnRedirectToLogin = ctx =>
            {
                ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return Task.CompletedTask;
            };
            options.Events.OnRedirectToAccessDenied = ctx =>
            {
                ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                return Task.CompletedTask;
            };
        });

        // Between the password and the authenticator code: who passed the first step, for 5 minutes.
        services.Configure<CookieAuthenticationOptions>(IdentityConstants.TwoFactorUserIdScheme, options =>
        {
            options.Cookie.Name = "everest.2fa";
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Strict;
            options.Cookie.SecurePolicy = environment.IsDevelopment()
                ? CookieSecurePolicy.SameAsRequest
                : CookieSecurePolicy.Always;
            options.ExpireTimeSpan = TimeSpan.FromMinutes(5);
            options.SlidingExpiration = false;
        });
        services.AddSingleton<TwoFactorRules>();

        // Deactivating a user (or suspending an agent) rotates their security stamp;
        // existing cookies stop working within this interval.
        services.Configure<SecurityStampValidatorOptions>(o => o.ValidationInterval = TimeSpan.FromMinutes(1));

        services.AddAuthorizationBuilder()
            .AddPolicy(Policies.Admin, p => p.RequireRole(Roles.Admin))
            .AddPolicy(Policies.Staff, p => p.RequireRole(Roles.Admin, Roles.Staff))
            .AddPolicy(Policies.Agent, p => p.RequireRole(Roles.Agent).RequireClaim(EverestClaims.AgentId))
            .AddPolicy(Policies.StaffOrAgent, p => p.RequireAssertion(c =>
                c.User.IsInRole(Roles.Admin) || c.User.IsInRole(Roles.Staff)
                || (c.User.IsInRole(Roles.Agent) && c.User.HasClaim(x => x.Type == EverestClaims.AgentId))))
            .AddPolicy(Policies.Hr, p => p.AddRequirements(new HrRequirement()))
            // Every endpoint needs a signed-in user unless it opts out with AllowAnonymous.
            .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

        var authorization = services.AddAuthorizationBuilder();
        foreach (var permission in Policies.AllPermissions)
        {
            authorization.AddPolicy(Policies.For(permission), p => p.RequireAssertion(c => c.User.Can(permission)));
        }

        var loginsPerMinute = configuration.GetValue("Auth:LoginAttemptsPerMinutePerIp", 10);
        services.AddScoped<IAuthorizationHandler, HrHandler>();
        services.AddMemoryCache();
        services.AddSingleton<UnknownEmailLockout>();

        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy(LoginRateLimit, ctx => RateLimitPartition.GetFixedWindowLimiter(
                ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = loginsPerMinute, Window = TimeSpan.FromMinutes(1) }));
        });

        return services;
    }
}
