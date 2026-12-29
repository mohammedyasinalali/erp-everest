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
/// <param name="LastGoodOffsiteAt">When an encrypted copy last reached the storage off the server; null when none did.</param>
/// <param name="OffsiteLate">No copy off the server within the same time: a lost server would take the backups with it.</param>
public record BackupStatus(
    DateTimeOffset? LastGoodBackupAt,
    DateTimeOffset? LastGoodRestoreTestAt,
    bool BackupLate,
    bool RestoreTestLate,
    DateTimeOffset? LastGoodOffsiteAt,
    bool OffsiteLate,
    List<BackupRunRow> Recent);

/// <summary>The state of the daily backup, its restore test and its copy off the server (R10-04), for the management.</summary>
internal static class BackupEndpoints
{
    /// <summary>A day and a half: one missed night shows the morning after.</summary>
    public const int LateAfterHours = 36;

    /// <summary>A week of nights, three runs each.</summary>
    private const int RecentRuns = 21;

    public static void MapBackupEndpoints(this IEndpointRouteBuilder api)
    {
        api.MapGet("/system/backups", StatusAsync).WithTags("System").RequireAuthorization(Policies.Admin);
    }

    private static async Task<Ok<BackupStatus>> StatusAsync(EverestDbContext db, CompanyClock clock)
    {
        var limit = clock.Now.AddHours(-LateAfterHours);
        var lastBackup = await LastGoodAsync(db, BackupRunKind.Backup);
        var lastTest = await LastGoodAsync(db, BackupRunKind.RestoreTest);
        var lastOffsite = await LastGoodAsync(db, BackupRunKind.OffsiteCopy);
        var recent = await db.BackupRuns.AsNoTracking()
            .OrderByDescending(r => r.FinishedAt).ThenByDescending(r => r.Id)
            .Take(RecentRuns)
            .Select(r => new BackupRunRow(r.Id, r.Kind, r.StartedAt, r.FinishedAt, r.Succeeded, r.FileName, r.Detail))
            .ToListAsync();
        return TypedResults.Ok(new BackupStatus(
            lastBackup, lastTest, lastBackup is null || lastBackup < limit, lastTest is null || lastTest < limit,
            lastOffsite, lastOffsite is null || lastOffsite < limit, recent));
    }

    private static async Task<DateTimeOffset?> LastGoodAsync(EverestDbContext db, BackupRunKind kind) =>
        await db.BackupRuns.Where(r => r.Kind == kind && r.Succeeded).MaxAsync(r => (DateTimeOffset?)r.FinishedAt);
}
