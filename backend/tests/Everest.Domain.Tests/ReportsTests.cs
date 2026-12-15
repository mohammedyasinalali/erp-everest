using Everest.Domain.Common;
using Everest.Domain.Reports;

namespace Everest.Domain.Tests;

/// <summary>Seasons, the target's daily pace, alert thresholds and the daily report (owner spec R12-02, R12-03).</summary>
public class ReportsTests
{
    [Fact]
    public void The_daily_pace_rounds_up_and_never_divides_by_zero()
    {
        // The spec's own examples: 1600 left over 80 days is 20 a day; 1601 is 21.
        Assert.Equal(20, new TargetPace(4000, 2400, 80).RequiredDaily);
        Assert.Equal(21, new TargetPace(4000, 2399, 80).RequiredDaily);

        // Reached: zero, even past the target.
        var reached = new TargetPace(4000, 4100, 30);
        Assert.Equal((0, 0, true), (reached.RequiredDaily, reached.Remaining, reached.Reached));

        // Season over: no daily rate (no division by zero), the shortfall instead.
        var over = new TargetPace(4000, 3500, 0);
        Assert.Equal((null, 500), (over.RequiredDaily, over.Shortfall));
        Assert.Equal(0, new TargetPace(4000, 4000, 0).Shortfall);
    }

    [Fact]
    public void A_season_counts_its_days_from_start_to_end()
    {
        var season = new Season("2026-2027", new DateOnly(2026, 9, 1), new DateOnly(2026, 9, 30), 100);
        Assert.Equal((0, 30), (season.DaysElapsed(new DateOnly(2026, 8, 20)), season.DaysLeft(new DateOnly(2026, 8, 20))));
        Assert.Equal((1, 29), (season.DaysElapsed(new DateOnly(2026, 9, 1)), season.DaysLeft(new DateOnly(2026, 9, 1))));
        Assert.Equal((30, 0), (season.DaysElapsed(new DateOnly(2026, 9, 30)), season.DaysLeft(new DateOnly(2026, 9, 30))));
        Assert.Equal((30, 0), (season.DaysElapsed(new DateOnly(2026, 12, 1)), season.DaysLeft(new DateOnly(2026, 12, 1))));

        Assert.True(season.Overlaps(new DateOnly(2026, 9, 30), new DateOnly(2026, 12, 1)));
        Assert.False(season.Overlaps(new DateOnly(2026, 10, 1), new DateOnly(2027, 9, 30)));
        Assert.Throws<DomainException>(() => season.Update("x", new DateOnly(2026, 9, 1), new DateOnly(2026, 9, 1), 100));
        Assert.Throws<DomainException>(() => season.Update("x", new DateOnly(2026, 9, 1), new DateOnly(2026, 10, 1), 0));
    }

    [Fact]
    public void A_threshold_alerts_at_or_above_it_and_only_in_its_currency()
    {
        var policy = new AlertPolicy(1, new() { [Currency.USD] = 5000 }, Guid.NewGuid(), DateTimeOffset.UtcNow);
        Assert.True(policy.IsLarge(Currency.USD, 5000));
        Assert.False(policy.IsLarge(Currency.USD, 4999.99m));
        Assert.False(policy.IsLarge(Currency.TRY, 1_000_000));
        Assert.Throws<DomainException>(() => new AlertPolicy(2, new() { [Currency.EUR] = 0 }, Guid.NewGuid(), DateTimeOffset.UtcNow));
    }

    [Fact]
    public void A_report_keeps_a_failed_delivery_visible_and_is_never_delivered_twice()
    {
        var at = DateTimeOffset.UtcNow;
        var report = new DailyReport(new DateOnly(2026, 11, 16), ReportTrigger.Scheduled, "{}", at, null);
        report.MarkFailed("no recipients", at);
        Assert.Equal((false, 1, "no recipients"), (report.Delivered, report.DeliveryAttempts, report.DeliveryError));

        report.MarkDelivered(at.AddMinutes(1));
        Assert.Equal((true, 2, null), (report.Delivered, report.DeliveryAttempts, report.DeliveryError));
        Assert.Throws<DomainException>(() => report.MarkDelivered(at.AddMinutes(2)));
    }
}
