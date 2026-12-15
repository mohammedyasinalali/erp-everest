using System.Text.Json;
using System.Text.Json.Serialization;
using Everest.Domain.Notifications;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Everest.Infrastructure.Audit;

/// <summary>
/// Writes an audit line for every record added, changed or deleted through EF, in the same
/// transaction as the change itself: a change is never saved without its log line, or the reverse.
/// Changes made with raw SQL or ExecuteUpdate are not seen here.
/// </summary>
public sealed class AuditInterceptor(IAuditActorAccessor actors, TimeProvider clock) : SaveChangesInterceptor
{
    /// <summary>Never logged: secrets, bookkeeping, and values that change on every sign-in.</summary>
    private static readonly HashSet<string> IgnoredProperties =
    [
        "PasswordHash", "SecurityStamp", "ConcurrencyStamp", "NormalizedEmail", "NormalizedUserName",
        "LastSignInAt", "AccessFailedCount", "LockoutEnd", "CreatedAt", "UpdatedAt", "Version",
    ];

    internal static readonly JsonSerializerOptions Json = new()
    {
        Converters = { new JsonStringEnumConverter() },
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        AddAuditEntries(eventData.Context);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        AddAuditEntries(eventData.Context);
        return ValueTask.FromResult(result);
    }

    private void AddAuditEntries(DbContext? context)
    {
        if (context is null)
        {
            return;
        }

        var actor = actors.Current;
        var now = clock.GetUtcNow();
        var lines = new List<AuditEntry>();
        foreach (var entry in context.ChangeTracker.Entries().ToList())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted) || Skip(entry))
            {
                continue;
            }

            var changes = Changes(entry);
            if (entry.State == EntityState.Modified && changes.Count == 0)
            {
                continue;
            }

            var action = entry.State switch
            {
                EntityState.Added => AuditActions.Create,
                EntityState.Deleted => AuditActions.Delete,
                _ => AuditActions.Update,
            };
            lines.Add(new AuditEntry(now, actor, action, TypeName(entry), Key(entry), JsonSerializer.Serialize(changes, Json)));
        }

        context.AddRange(lines);
    }

    private static bool Skip(EntityEntry entry) =>
        entry.Entity is AuditEntry or Notification or Everest.Domain.Reports.Alert or IdentityUserToken<Guid>
        || entry.Metadata.FindPrimaryKey() is null;

    /// <summary>Added: the new values. Deleted: the old ones. Changed: [before, after] per changed field.</summary>
    private static Dictionary<string, object?> Changes(EntityEntry entry)
    {
        var changes = new Dictionary<string, object?>();
        var properties = entry.Properties.Select(p => (Name: p.Metadata.Name, Entry: p))
            .Concat(entry.ComplexProperties.SelectMany(c =>
                c.Properties.Select(p => (Name: $"{c.Metadata.Name}.{p.Metadata.Name}", Entry: p))));
        foreach (var (name, property) in properties)
        {
            if (IgnoredProperties.Contains(property.Metadata.Name) || property.Metadata.IsPrimaryKey())
            {
                continue;
            }

            switch (entry.State)
            {
                case EntityState.Added when property.CurrentValue is not null:
                    changes[name] = property.CurrentValue;
                    break;
                case EntityState.Deleted when property.OriginalValue is not null:
                    changes[name] = property.OriginalValue;
                    break;
                case EntityState.Modified when property.IsModified && !Equals(property.OriginalValue, property.CurrentValue):
                    changes[name] = new[] { property.OriginalValue, property.CurrentValue };
                    break;
            }
        }

        return changes;
    }

    private static string TypeName(EntityEntry entry)
    {
        var name = entry.Metadata.ClrType.Name;
        var tick = name.IndexOf('`');
        if (tick >= 0)
        {
            // IdentityUserRole`1 → UserRole
            name = name[..tick].Replace("Identity", "");
        }

        return name == "ApplicationUser" ? "User" : name;
    }

    private static string Key(EntityEntry entry) =>
        string.Join("/", entry.Metadata.FindPrimaryKey()!.Properties.Select(p => entry.Property(p.Name).CurrentValue));
}
