using Everest.Api.Common;
using Everest.Domain.Employees;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Everest.Api.Employees;

/// <summary>Builds the employee/leave views shared by the admin screens and "my leave".</summary>
internal static class EmployeeViews
{
    public static IQueryable<Employee> WithLeave(this IQueryable<Employee> query) =>
        query.Include(e => e.LeaveRequests);

    public static AwayInfo? Away(Employee employee, DateOnly today) =>
        employee.Status == EmployeeStatus.Active && employee.LeaveOn(today) is { } leave
            ? new AwayInfo(leave.Type, leave.EndsOn)
            : null;

    public static LeaveBalance Balance(Employee employee, int year, WorkCalendar calendar) => new(
        year,
        employee.AnnualLeaveDays,
        employee.AnnualLeaveTaken(year, calendar),
        employee.AnnualLeavePending(year, calendar),
        employee.AnnualLeaveRemaining(year, calendar));

    public static EmployeeListItem ToListItem(Employee e, DateOnly today, WorkCalendar calendar) => new(
        e.Id,
        e.FullName,
        e.JobTitle,
        e.Department,
        e.Phone,
        e.Status,
        Away(e, today),
        e.AnnualLeaveRemaining(today.Year, calendar),
        e.LeaveRequests.Count(r => r.Status == LeaveStatus.Pending),
        e.UserId is not null);

    /// <summary>Newest first, with the reviewer's name.</summary>
    public static async Task<List<LeaveRow>> LeaveRowsAsync(EverestDbContext db, IEnumerable<LeaveRequest> requests)
    {
        var list = requests.OrderByDescending(r => r.StartsOn).ToList();
        var names = await ReviewerNamesAsync(db, list);

        return list.Select(r => new LeaveRow(
            r.Id,
            r.Type,
            r.StartsOn,
            r.EndsOn,
            r.WorkingDayCount,
            r.Reason,
            r.Status,
            r.RequestedAt,
            r.ReviewedAt,
            r.ReviewedById is { } id ? names.GetValueOrDefault(id) : null,
            r.ReviewNote,
            r.Step,
            r.ManagerApprovedById is { } m ? names.GetValueOrDefault(m) : null,
            r.DeputyApprovedById is { } d ? names.GetValueOrDefault(d) : null)).ToList();
    }

    /// <summary>Names of everyone who reviewed a step of these requests.</summary>
    public static Task<Dictionary<Guid, string>> ReviewerNamesAsync(EverestDbContext db, IEnumerable<LeaveRequest> requests)
    {
        var ids = requests
            .SelectMany(r => new[] { r.ReviewedById, r.ManagerApprovedById, r.DeputyApprovedById })
            .OfType<Guid>()
            .Distinct()
            .ToList();
        return db.Users.Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName);
    }

    /// <summary>Saves a leave change, turning database-level conflicts into 409 answers.</summary>
    public static async Task<ProblemHttpResult?> SaveLeaveAsync(EverestDbContext db)
    {
        try
        {
            await db.SaveChangesAsync();
            return null;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { ConstraintName: "ex_leave_requests_no_overlap" })
        {
            return Problems.Conflict("leave_overlap", "These dates overlap another leave request.");
        }
        catch (DbUpdateConcurrencyException)
        {
            return Problems.Conflict("already_reviewed", "This request was changed by someone else.");
        }
    }
}
