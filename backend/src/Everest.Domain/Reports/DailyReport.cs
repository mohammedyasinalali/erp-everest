using Everest.Domain.Common;

namespace Everest.Domain.Reports;

public enum ReportTrigger
{
    /// <summary>Made by the scheduler at the set hour.</summary>
    Scheduled,

    /// <summary>Made on request (testing it by hand until the hour is decided).</summary>
    Manual,
}

/// <summary>
/// The day's report (R12-03): a frozen copy of the management figures, made once per company day, then delivered
/// inside the system. A failed delivery stays visible and is retried without sending anything twice.
/// </summary>
public class DailyReport : Entity
{
    public DateOnly Date { get; private set; }

    public ReportTrigger Trigger { get; private set; }

    /// <summary>The figures as JSON. Never salaries or passport details.</summary>
    public string Content { get; private set; } = null!;

    public DateTimeOffset GeneratedAt { get; private set; }

    public Guid? GeneratedById { get; private set; }

    public DateTimeOffset? DeliveredAt { get; private set; }

    public int DeliveryAttempts { get; private set; }

    public string? DeliveryError { get; private set; }

    public DateTimeOffset? LastAttemptAt { get; private set; }

    private DailyReport()
    {
    }

    public DailyReport(DateOnly date, ReportTrigger trigger, string content, DateTimeOffset at, Guid? byUserId)
    {
        Date = date;
        Trigger = trigger;
        Content = content;
        GeneratedAt = at;
        GeneratedById = byUserId;
    }

    public bool Delivered => DeliveredAt is not null;

    public void MarkDelivered(DateTimeOffset at)
    {
        if (Delivered)
        {
            throw new DomainException("This report was already delivered.");
        }

        DeliveryAttempts++;
        LastAttemptAt = at;
        DeliveredAt = at;
        DeliveryError = null;
    }

    public void MarkFailed(string error, DateTimeOffset at)
    {
        DeliveryAttempts++;
        LastAttemptAt = at;
        DeliveryError = error.Length > 500 ? error[..500] : error;
    }
}
