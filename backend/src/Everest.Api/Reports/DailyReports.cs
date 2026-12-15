using System.Text.Json;
using Everest.Api.Common;
using Everest.Domain.Notifications;
using Everest.Domain.Reports;
using Everest.Infrastructure.Identity;
using Everest.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Everest.Api.Reports;

/// <summary>
/// Makes the day's report once (R12-03) and delivers it inside the system. A delivery that fails is kept with its
/// error and tried again later; it never sends twice.
/// </summary>
public sealed class DailyReports(
    EverestDbContext db, ManagementFigures figures, CompanyClock clock, IOptions<Microsoft.AspNetCore.Http.Json.JsonOptions> json,
    ILogger<DailyReports> logger)
{
    /// <summary>Gives up retrying on its own after this many tries; it can still be retried by hand.</summary>
    public const int MaxAutomaticAttempts = 5;

    /// <summary>Today's report: made now if there is none yet (<c>Created</c> true), or the one already made.</summary>
    public async Task<(DailyReport Report, bool Created)> MakeTodayAsync(ReportTrigger trigger, Guid? byUserId)
    {
        var today = clock.Today;
        if (await db.DailyReports.SingleOrDefaultAsync(r => r.Date == today) is { } existing)
        {
            return (existing, false);
        }

        var summary = await figures.SummaryAsync(new PeriodQuery("day", null, null, null));
        var report = new DailyReport(today, trigger, JsonSerializer.Serialize(summary, json.Value.SerializerOptions), clock.Now, byUserId);
        db.DailyReports.Add(report);
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Another instance made it at the same moment: theirs stands.
            db.ChangeTracker.Clear();
            return (await db.DailyReports.SingleAsync(r => r.Date == today), false);
        }

        await DeliverAsync(report);
        return (report, true);
    }

    /// <summary>Tells the management the report is ready. Does nothing for a report already delivered.</summary>
    public async Task DeliverAsync(DailyReport report)
    {
        if (report.Delivered)
        {
            return;
        }

        var positions = Permissions.PositionsWith(Permissions.ViewReports);
        var recipients = await db.Users.AsNoTracking()
            .Where(u => u.IsActive && u.Position != null && positions.Contains(u.Position))
            .Select(u => u.Id)
            .ToListAsync();
        if (recipients.Count == 0)
        {
            report.MarkFailed("Nobody active can receive the report.", clock.Now);
            await db.SaveChangesAsync();
            return;
        }

        var data = new Dictionary<string, string> { ["date"] = $"{report.Date:yyyy-MM-dd}" };
        var notifications = recipients
            .Select(id => new Notification(id, NotificationType.DailyReportReady, new Dictionary<string, string>(data), $"/reports/{report.Date:yyyy-MM-dd}"))
            .ToList();
        db.Notifications.AddRange(notifications);
        report.MarkDelivered(clock.Now);
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException ex)
        {
            // Nothing was sent: undo, keep the failure visible and let the next try send it once.
            logger.LogError(ex, "Could not deliver the daily report of {Date}", report.Date);
            notifications.ForEach(n => db.Entry(n).State = EntityState.Detached);
            await db.Entry(report).ReloadAsync();
            report.MarkFailed(ex.InnerException?.Message ?? ex.Message, clock.Now);
            await db.SaveChangesAsync();
        }
    }
}

/// <summary>
/// Makes the daily report at the set hour, company time (Reports:DailyHour, 7 by default until the CEO decides
/// between morning and evening), and retries an undelivered one. Off when Reports:Scheduler is false.
/// </summary>
public sealed class DailyReportScheduler(IServiceScopeFactory scopes, CompanyClock clock, IConfiguration configuration, ILogger<DailyReportScheduler> logger)
    : BackgroundService
{
    public int Hour => configuration.GetValue("Reports:DailyHour", 7);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!configuration.GetValue("Reports:Scheduler", true))
        {
            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        do
        {
            try
            {
                await RunDueAsync();
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "The daily report run failed");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    /// <summary>One check: makes today's report if its hour has come, or retries delivering it. True when one was made.</summary>
    public async Task<bool> RunDueAsync()
    {
        if (clock.LocalNow.Hour < Hour)
        {
            return false;
        }

        await using var scope = scopes.CreateAsyncScope();
        var reports = scope.ServiceProvider.GetRequiredService<DailyReports>();
        var (report, created) = await reports.MakeTodayAsync(ReportTrigger.Scheduled, null);
        if (!created && !report.Delivered && report.DeliveryAttempts < DailyReports.MaxAutomaticAttempts)
        {
            await reports.DeliverAsync(report);
        }

        return created;
    }
}
