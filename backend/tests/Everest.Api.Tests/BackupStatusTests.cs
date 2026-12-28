using System.Net;
using Everest.Api.Operations;
using Everest.Domain.Operations;
using Microsoft.EntityFrameworkCore;
using static Everest.Api.Tests.PartnersTests;

namespace Everest.Api.Tests;

/// <summary>When the backup, its restore test and its copy off the server last succeeded (R10-04). The test clock is 16 Nov 2026 09:00 UTC.</summary>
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
        var marketing = await factory.NewUserAsync("Staff", position: "Marketing");
        Assert.Equal(HttpStatusCode.Forbidden, (await marketing.GetAsync("/api/system/backups")).StatusCode);
    }

    [Fact]
    public async Task It_warns_until_a_copy_reaches_storage_off_the_server_and_again_when_one_is_late()
    {
        var admin = await factory.AdminAsync();

        // A good backup and a good restore test on the server itself are not a copy off it.
        await RunsAsync(Run(BackupRunKind.Backup, 570, ok: true), Run(BackupRunKind.RestoreTest, 564, ok: true));
        var none = await ReadAsync<BackupStatus>(await admin.GetAsync("/api/system/backups"), HttpStatusCode.OK);
        Assert.Equal((false, false, null, true), (none.BackupLate, none.RestoreTestLate, none.LastGoodOffsiteAt, none.OffsiteLate));

        // A copy that failed to arrive doesn't count, and its reason shows.
        await factory.WithDbAsync(async db =>
        {
            db.BackupRuns.Add(Run(BackupRunKind.OffsiteCopy, 560, ok: false, "OFFSITE_S3_SECRET_KEY is not set in deploy/.env"));
            return await db.SaveChangesAsync();
        });
        var failed = await ReadAsync<BackupStatus>(await admin.GetAsync("/api/system/backups"), HttpStatusCode.OK);
        Assert.True(failed.OffsiteLate);
        Assert.Contains(failed.Recent, r => r is { Kind: BackupRunKind.OffsiteCopy, Succeeded: false, Detail: "OFFSITE_S3_SECRET_KEY is not set in deploy/.env" });

        // Last night's copy arrived.
        await factory.WithDbAsync(async db =>
        {
            db.BackupRuns.Add(Run(BackupRunKind.OffsiteCopy, 555, ok: true, "sent and checked: db-20261115-233000.dump.age (4.0M)"));
            return await db.SaveChangesAsync();
        });
        var good = await ReadAsync<BackupStatus>(await admin.GetAsync("/api/system/backups"), HttpStatusCode.OK);
        Assert.Equal((Now.AddMinutes(-555), false), (good.LastGoodOffsiteAt, good.OffsiteLate));

        // Two nights without one: late again, while the backup on the server is still fine.
        await RunsAsync(
            Run(BackupRunKind.Backup, 570, ok: true), Run(BackupRunKind.RestoreTest, 564, ok: true),
            Run(BackupRunKind.OffsiteCopy, 2200, ok: true));
        var late = await ReadAsync<BackupStatus>(await admin.GetAsync("/api/system/backups"), HttpStatusCode.OK);
        Assert.Equal((false, false, true), (late.BackupLate, late.RestoreTestLate, late.OffsiteLate));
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
