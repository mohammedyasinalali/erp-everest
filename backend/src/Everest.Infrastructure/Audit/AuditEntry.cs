namespace Everest.Infrastructure.Audit;

/// <summary>
/// One line of the activity log (R10-03): who did what to which record, and when. Append-only: the
/// database refuses to change or delete a row, and the API has no way to.
/// </summary>
public class AuditEntry
{
    public Guid Id { get; private set; } = Guid.CreateVersion7();

    public DateTimeOffset At { get; private set; }

    /// <summary>Null for the system (startup, background work) or someone not signed in yet.</summary>
    public Guid? UserId { get; private set; }

    public string? UserName { get; private set; }

    /// <summary>The actor's position at the time, so the deputy's view can leave out the CEO's own activity.</summary>
    public string? UserPosition { get; private set; }

    /// <summary>One of <see cref="AuditActions"/>.</summary>
    public string Action { get; private set; } = null!;

    /// <summary>The kind of record, e.g. Student, Agent, User. Null for events such as sign-in.</summary>
    public string? EntityType { get; private set; }

    public string? EntityId { get; private set; }

    /// <summary>JSON: for changes, each changed field as [before, after]; for other events, details.</summary>
    public string? Details { get; private set; }

    public string? IpAddress { get; private set; }

    private AuditEntry()
    {
    }

    public AuditEntry(
        DateTimeOffset at, AuditActor actor, string action, string? entityType, string? entityId, string? details)
    {
        At = at;
        UserId = actor.UserId;
        UserName = actor.UserName;
        UserPosition = actor.Position;
        IpAddress = actor.IpAddress;
        Action = action;
        EntityType = entityType;
        EntityId = entityId;
        Details = details;
    }
}

public static class AuditActions
{
    public const string Create = "create";
    public const string Update = "update";
    public const string Delete = "delete";
    public const string View = "view";
    public const string Download = "download";
    public const string Export = "export";
    public const string Print = "print";
    public const string SignIn = "sign_in";
    public const string SignInFailed = "sign_in_failed";
    public const string SignOut = "sign_out";
    public const string TwoFactorEnabled = "two_factor_enabled";
    public const string TwoFactorDisabled = "two_factor_disabled";
    public const string TwoFactorReset = "two_factor_reset";
    public const string RecoveryCodesRenewed = "recovery_codes_renewed";
    public const string PasswordReset = "password_reset";
    public const string AccountUnlocked = "account_unlocked";
}

/// <summary>Who is acting: the signed-in user of the current request, or the system.</summary>
public sealed record AuditActor(Guid? UserId, string? UserName, string? Position, string? IpAddress)
{
    public static readonly AuditActor System = new(null, null, null, null);
}

/// <summary>Supplies the current actor. The API implements it from the HTTP request.</summary>
public interface IAuditActorAccessor
{
    AuditActor Current { get; }
}

internal sealed class SystemActorAccessor : IAuditActorAccessor
{
    public AuditActor Current => AuditActor.System;
}
