using Everest.Domain.Employees;
using Everest.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Calendar;

/// <summary>Loads the company's work calendar (weekly days off + public holidays) once per request.</summary>
public sealed class CalendarService(EverestDbContext db)
{
    private WorkCalendar? _calendar;

    public async Task<WorkCalendar> GetAsync()
    {
        if (_calendar is not null)
        {
            return _calendar;
        }

        var week = await db.WorkWeeks.AsNoTracking().FirstOrDefaultAsync();
        var holidays = await db.PublicHolidays.AsNoTracking().ToListAsync();
        _calendar = new WorkCalendar(
            week?.WeekendDays ?? [.. WorkCalendar.Default.WeekendDays],
            holidays.SelectMany(h => h.Days()));
        return _calendar;
    }
}
