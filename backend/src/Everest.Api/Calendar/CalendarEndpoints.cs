using System.ComponentModel.DataAnnotations;
using Everest.Api.Auth;
using Everest.Api.Common;
using Everest.Domain.Common;
using Everest.Domain.Employees;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Calendar;

public record HolidayDto(Guid Id, string Name, DateOnly StartsOn, DateOnly EndsOn);

public record CalendarDto(List<DayOfWeek> WeekendDays, List<HolidayDto> Holidays, bool CanEdit);

public record SetWeekendRequest(List<DayOfWeek> WeekendDays);

public record AddHolidayRequest([Required, MaxLength(120)] string Name, DateOnly StartsOn, DateOnly EndsOn);

/// <summary>Weekly days off and public holidays. Everyone at the company can see them; Admin and HR change them.</summary>
internal static class CalendarEndpoints
{
    public static void MapCalendarEndpoints(this IEndpointRouteBuilder api)
    {
        var calendar = api.MapGroup("/calendar").WithTags("Calendar").RequireAuthorization(Policies.Staff);
        calendar.MapGet("/", GetAsync);
        calendar.MapPut("/weekend", SetWeekendAsync).RequireAuthorization(Policies.Hr);
        calendar.MapPost("/holidays", AddHolidayAsync).RequireAuthorization(Policies.Hr);
        calendar.MapDelete("/holidays/{id:guid}", DeleteHolidayAsync).RequireAuthorization(Policies.Hr);
    }

    private static async Task<Ok<CalendarDto>> GetAsync(HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        var week = await db.WorkWeeks.AsNoTracking().FirstOrDefaultAsync();
        // Last year onwards: enough to check past leave without an ever-growing list.
        var since = new DateOnly(clock.Today.Year - 1, 1, 1);
        var holidays = await db.PublicHolidays.AsNoTracking()
            .Where(h => h.EndsOn >= since)
            .OrderBy(h => h.StartsOn)
            .Select(h => new HolidayDto(h.Id, h.Name, h.StartsOn, h.EndsOn))
            .ToListAsync();
        return TypedResults.Ok(new CalendarDto(
            week?.WeekendDays ?? [.. WorkCalendar.Default.WeekendDays.OrderBy(d => d)],
            holidays,
            await HrHandler.IsHrAsync(db, http.User)));
    }

    /// <summary>Applies to leave asked for from now on; leave already recorded keeps its day count.</summary>
    private static async Task<Results<NoContent, ValidationProblem>> SetWeekendAsync(SetWeekendRequest request, EverestDbContext db)
    {
        var week = await db.WorkWeeks.FirstOrDefaultAsync();
        if (week is null)
        {
            week = new WorkWeek();
            db.WorkWeeks.Add(week);
        }

        try
        {
            week.SetWeekend(request.WeekendDays);
        }
        catch (DomainException ex)
        {
            return Problems.Validation("weekendDays", ex);
        }

        await db.SaveChangesAsync();
        return TypedResults.NoContent();
    }

    private static async Task<Results<Created<HolidayDto>, ValidationProblem>> AddHolidayAsync(AddHolidayRequest request, EverestDbContext db)
    {
        PublicHoliday holiday;
        try
        {
            holiday = new PublicHoliday(request.Name, request.StartsOn, request.EndsOn);
        }
        catch (DomainException ex)
        {
            return Problems.Validation("holiday", ex);
        }

        db.PublicHolidays.Add(holiday);
        await db.SaveChangesAsync();
        return TypedResults.Created("/api/calendar", new HolidayDto(holiday.Id, holiday.Name, holiday.StartsOn, holiday.EndsOn));
    }

    private static async Task<Results<NoContent, NotFound>> DeleteHolidayAsync(Guid id, EverestDbContext db)
    {
        if (await db.PublicHolidays.SingleOrDefaultAsync(h => h.Id == id) is not { } holiday)
        {
            return TypedResults.NotFound();
        }

        // Through EF, so the activity log keeps what was deleted (R10-03).
        db.PublicHolidays.Remove(holiday);
        await db.SaveChangesAsync();
        return TypedResults.NoContent();
    }
}
