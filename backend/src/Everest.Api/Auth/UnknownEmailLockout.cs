using Everest.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace Everest.Api.Auth;

/// <summary>
/// Makes sign-in attempts for emails without an account behave like attempts for real ones, so neither the
/// answer nor the time it takes reveals which emails have accounts: after the same number of failures they
/// get "locked out" for the same time, and every attempt checks a password hash like a real one would.
/// </summary>
public sealed class UnknownEmailLockout(IMemoryCache cache, IOptions<IdentityOptions> identity, TimeProvider clock)
{
    private static readonly ApplicationUser Nobody = new();
    private static readonly PasswordHasher<ApplicationUser> Hasher = new();
    private static readonly Lazy<string> DummyHash = new(() => Hasher.HashPassword(Nobody, Guid.NewGuid().ToString()));

    private sealed class Attempts
    {
        public int Failures;
        public DateTimeOffset? LockedUntil;
    }

    /// <summary>Records a failed attempt for an unknown email; true when it is (now) locked out.</summary>
    public bool Fail(string email, string password)
    {
        // Same work as checking a real account's password.
        Hasher.VerifyHashedPassword(Nobody, DummyHash.Value, password);

        var lockout = identity.Value.Lockout;
        var now = clock.GetUtcNow();
        var key = "unknown-login:" + email.Trim().ToUpperInvariant();
        var attempts = cache.GetOrCreate(key, entry =>
        {
            entry.SlidingExpiration = lockout.DefaultLockoutTimeSpan * 2;
            return new Attempts();
        })!;

        lock (attempts)
        {
            if (attempts.LockedUntil > now)
            {
                return true;
            }

            // Like Identity: the lock starts once the limit is reached, and the count starts over after it.
            if (attempts.LockedUntil is not null)
            {
                attempts.LockedUntil = null;
                attempts.Failures = 0;
            }

            attempts.Failures++;
            if (attempts.Failures >= lockout.MaxFailedAccessAttempts)
            {
                attempts.LockedUntil = now + lockout.DefaultLockoutTimeSpan;
            }

            return false;
        }
    }
}
