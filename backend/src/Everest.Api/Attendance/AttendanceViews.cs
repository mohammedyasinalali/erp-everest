using System.Security.Claims;
using Everest.Api.Auth;
using Everest.Api.Calendar;
using Everest.Api.Common;
using Everest.Api.Employees;
using Everest.Domain.Employees;
using Everest.Infrastructure.Identity;
using Everest.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Attendance;

/// <summary>Whose attendance someone decides on, and the views the employee and their manager share.</summary>
internal static class AttendanceViews
{
    /// <summary>
    /// The employees whose schedule and attendance this user looks after: their own team for a manager, everyone for
    /// the CEO and the deputy, except that the deputy doesn't see the CEO's (R10-03). Nobody but the CEO decides on
    /// their own.
    /// </summary>
    public static IQueryable<Employee> TeamOf(this EverestDbContext db, ClaimsPrincipal user)
    {
        var me = user.UserId();
        // Nobody's manager any more while their account is only kept for a handover (R09-04).
        if (user.InHandover())
        {
            return db.Employees.Where(e => false);
        }

        return user.Position() switch
        {
            Positions.Ceo => db.Employees,
            Positions.Deputy => db.Employees.Where(e =>
                e.UserId == null || (e.UserId != me && !db.Users.Any(u => u.Id == e.UserId && u.Position == Positions.Ceo))),
            _ => db.Employees.Where(e => e.ManagerId == me && (e.UserId == null || e.UserId != me)),
        };
    }

    /// <summary>The days of these employees (loaded with their leave), by employee.</summary>
    public static async Task<Dictionary<Guid, List<AttendanceLine>>> SheetsAsync(
        EverestDbContext db, IReadOnlyCollection<Employee> employees, WorkCalendar calendar, DateOnly from, DateOnly to, CompanyClock clock)
    {
        var ids = employees.Select(e => e.Id).ToList();
        var schedules = (await db.WorkSchedules.AsNoTracking().Where(s => ids.Contains(s.EmployeeId)).ToListAsync()).ToLookup(s => s.EmployeeId);
        var records = (await db.AttendanceDays.AsNoTracking()
            .Where(d => ids.Contains(d.EmployeeId) && d.Day >= from && d.Day <= to).ToListAsync()).ToLookup(d => d.EmployeeId);
        var requests = (await db.AttendanceRequests.AsNoTracking()
            .Where(r => ids.Contains(r.EmployeeId) && r.Day >= from && r.Day <= to)
            .OrderBy(r => r.CreatedAt).ToListAsync()).ToLookup(r => r.EmployeeId);
        return employees.ToDictionary(e => e.Id, e => AttendanceSheet.Build(
            e, [.. schedules[e.Id]], [.. records[e.Id]], [.. requests[e.Id]], calendar, from, to, clock.LocalNow));
    }

    public static async Task<List<AttendanceRow>> RowsAsync(EverestDbContext db, IEnumerable<AttendanceLine> lines)
    {
        var list = lines.ToList();
        var ids = list.SelectMany(l => l.Requests.Select(r => r.DecidedById).Append(l.Record?.EnteredById)).OfType<Guid>().Distinct().ToList();
        var names = await db.Users.Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName);
        return list.Select(l => new AttendanceRow(
            l.Day,
            l.State,
            l.Shift is { } s ? new ShiftDto(s.StartsAt, s.EndsAt) : null,
            l.Leave?.Type,
            l.Record?.CheckedInAt,
            l.Record?.CheckedOutAt,
            l.Record?.BreakStartedAt,
            l.Record?.BreakMinutes ?? 0,
            l.Record?.WorkedMinutes,
            l.Record?.LateMinutes ?? 0,
            l.Record?.EarlyMinutes ?? 0,
            l.Record?.OvertimeMinutes ?? 0,
            l.MissingCheckOut,
            l.Record?.EnteredById is { } by ? names.GetValueOrDefault(by) : null,
            l.Record?.Note,
            l.Requests.Select(r => new AttendanceRequestRow(
                r.Id, r.Matter, r.Excuse, r.CheckedInAt, r.CheckedOutAt, r.BreakMinutes, r.Status,
                r.DecidedById is { } d ? names.GetValueOrDefault(d) : null, r.DecisionNote)).ToList(),
            l.Undecided.ToList())).ToList();
    }

    public static async Task<List<ScheduleRow>> SchedulesAsync(EverestDbContext db, Guid employeeId) =>
        await db.WorkSchedules.AsNoTracking()
            .Where(s => s.EmployeeId == employeeId)
            .OrderByDescending(s => s.EffectiveFrom)
            .Select(s => new ScheduleRow(
                s.Id, s.EffectiveFrom, s.Days, s.BreakMinutes, db.Users.Where(u => u.Id == s.SetById).Select(u => u.FullName).SingleOrDefault()))
            .ToListAsync();

    /// <summary>The month asked for ("2026-11"), or this one; null when it isn't a month.</summary>
    public static (DateOnly From, DateOnly To)? Month(string? month, DateOnly today)
    {
        var first = new DateOnly(today.Year, today.Month, 1);
        if (month is not null
            && !DateOnly.TryParseExact(month + "-01", "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out first))
        {
            return null;
        }

        var last = first.AddMonths(1).AddDays(-1);
        return (first, last < today ? last : today);
    }
}
