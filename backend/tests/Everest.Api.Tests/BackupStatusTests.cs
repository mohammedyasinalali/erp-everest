using System.Net;
using Everest.Api.Operations;
using Everest.Domain.Operations;
using Microsoft.EntityFrameworkCore;
using static Everest.Api.Tests.PartnersTests;

namespace Everest.Api.Tests;

/// <summary>When the backup and its restore test last succeeded (R10-04). The test clock is 16 Nov 2026 09:00 UTC.</summary>
[Collection(ApiCollection.Name)]
public class BackupStatusTests(ApiFactory factory)
{
    private static readonly DateTimeOffset Now = FixedTimeProvider.Now;

    private Task<int> RunsAsync(params BackupRun[] runs) => factory.WithDbAsync(async db =>
    {
        await db.BackupRuns.ExecuteDeleteAsync();
        db.BackupRuns.AddRange(runs);
        return await db.SaveChangesAsync();
    });

    private static BackupRun Run(BackupRunKind kind, int minutesAgo, bool ok, string? detail = null) =>
        new(kind, Now.AddMinutes(-minutesAgo - 1), Now.AddMinutes(-minutesAgo), ok, "db-20261115-233000.dump", detail);

    [Fact]
    public async Task Only_the_management_sees_it()
    {
        var staff = await factory.NewUserAsync("Staff", position: "FinanceOfficer");
        Assert.Equal(HttpStatusCode.Forbidden, (await staff.GetAsync("/api/system/backups")).StatusCode);
    }

    [Fact]
    public async Task It_shows_the_last_success_of_each_and_warns_when_one_is_late()
    {
        var admin = await factory.AdminAsync();

        // Nothing ran yet: both are late.
        await RunsAsync();
        var empty = await ReadAsync<BackupStatus>(await admin.GetAsync("/api/system/backups"), HttpStatusCode.OK);
        Assert.Equal((null, null, true, true), (empty.LastGoodBackupAt, empty.LastGoodRestoreTestAt, empty.BackupLate, empty.RestoreTestLate));

        // Last night's backup is good, but its restore test failed and the last good one is two days old.
        await RunsAsync(
            Run(BackupRunKind.Backup, 570, ok: true),
            Run(BackupRunKind.RestoreTest, 564, ok: false, "3 of 340 uploaded files are missing"),
            Run(BackupRunKind.Backup, 2010, ok: true),
            Run(BackupRunKind.RestoreTest, 3444, ok: true, "accounts=12 files=338/338 document=read"));
        var status = await ReadAsync<BackupStatus>(await admin.GetAsync("/api/system/backups"), HttpStatusCode.OK);

        Assert.Equal(Now.AddMinutes(-570), status.LastGoodBackupAt);
        Assert.Equal(Now.AddMinutes(-3444), status.LastGoodRestoreTestAt);
        Assert.False(status.BackupLate);
        Assert.True(status.RestoreTestLate);
        Assert.Equal(4, status.Recent.Count);
        Assert.Equal((BackupRunKind.RestoreTest, false, "3 of 340 uploaded files are missing"),
            (status.Recent[0].Kind, status.Recent[0].Succeeded, status.Recent[0].Detail));

        // Tonight's test passes: nothing is late.
        await factory.WithDbAsync(async db =>
        {
            db.BackupRuns.Add(Run(BackupRunKind.RestoreTest, 30, ok: true));
            return await db.SaveChangesAsync();
        });
        Assert.False((await ReadAsync<BackupStatus>(await admin.GetAsync("/api/system/backups"), HttpStatusCode.OK)).RestoreTestLate);
    }
}
