using Everest.Api.Auth;
using Everest.Api.Common;
using Everest.Domain.Operations;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Operations;

public record BackupRunRow(
    Guid Id, BackupRunKind Kind, DateTimeOffset StartedAt, DateTimeOffset FinishedAt, bool Succeeded, string? FileName, string? Detail);

/// <param name="LastGoodBackupAt">When a backup last succeeded; null when none ever did.</param>
/// <param name="LastGoodRestoreTestAt">When a backup was last restored and checked in a separate database.</param>
/// <param name="BackupLate">No good backup within <see cref="BackupEndpoints.LateAfterHours"/> hours.</param>
/// <param name="RestoreTestLate">No good restore test within the same time.</param>
public record BackupStatus(
    DateTimeOffset? LastGoodBackupAt,
    DateTimeOffset? LastGoodRestoreTestAt,
    bool BackupLate,
    bool RestoreTestLate,
    List<BackupRunRow> Recent);

/// <summary>The state of the daily backup and its restore test (R10-04), for the management.</summary>
internal static class BackupEndpoints
{
    /// <summary>A day and a half: one missed night shows the morning after.</summary>
    public const int LateAfterHours = 36;

    private const int RecentRuns = 14;

    public static void MapBackupEndpoints(this IEndpointRouteBuilder api)
    {
        api.MapGet("/system/backups", StatusAsync).WithTags("System").RequireAuthorization(Policies.Admin);
    }

    private static async Task<Ok<BackupStatus>> StatusAsync(EverestDbContext db, CompanyClock clock)
    {
        var limit = clock.Now.AddHours(-LateAfterHours);
        var lastBackup = await LastGoodAsync(db, BackupRunKind.Backup);
        var lastTest = await LastGoodAsync(db, BackupRunKind.RestoreTest);
        var recent = await db.BackupRuns.AsNoTracking()
            .OrderByDescending(r => r.FinishedAt).ThenByDescending(r => r.Id)
            .Take(RecentRuns)
            .Select(r => new BackupRunRow(r.Id, r.Kind, r.StartedAt, r.FinishedAt, r.Succeeded, r.FileName, r.Detail))
            .ToListAsync();
        return TypedResults.Ok(new BackupStatus(
            lastBackup, lastTest, lastBackup is null || lastBackup < limit, lastTest is null || lastTest < limit, recent));
    }

    private static async Task<DateTimeOffset?> LastGoodAsync(EverestDbContext db, BackupRunKind kind) =>
        await db.BackupRuns.Where(r => r.Kind == kind && r.Succeeded).MaxAsync(r => (DateTimeOffset?)r.FinishedAt);
}
