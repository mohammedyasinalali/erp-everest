namespace Everest.Api.Common;

/// <summary>"Today" as the company sees it (Istanbul time by default), for due dates and overdue counts.</summary>
public sealed class CompanyClock(TimeProvider time, IConfiguration configuration)
{
    private readonly TimeZoneInfo _zone =
        TimeZoneInfo.FindSystemTimeZoneById(configuration["Company:TimeZone"] ?? "Europe/Istanbul");

    public DateTimeOffset Now => time.GetUtcNow();

    public DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.GetUtcNow(), _zone).DateTime);
}
