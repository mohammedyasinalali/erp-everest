using Everest.Api.Agents;
using Everest.Api.Attendance;
using Everest.Api.Auth;
using Everest.Api.Common;
using Everest.Api.Students;
using Everest.Domain.Employees;
using Everest.Domain.Students;
using Everest.Domain.Universities;
using Everest.Infrastructure.Identity;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Search;

/// <summary>One quick-search result. <see cref="Degree"/> and <see cref="Language"/> are set for programs.</summary>
public record SearchHit(Guid Id, string Title, string? Subtitle, Degree? Degree = null, StudyLanguage? Language = null);

/// <summary>Up to <see cref="SearchEndpoints.PerGroup"/> hits per kind. <see cref="Employees"/> is null for non-admins.</summary>
public record SearchResults(
    List<SearchHit> Students,
    List<SearchHit> Agents,
    List<SearchHit> Programs,
    List<SearchHit> Universities,
    List<SearchHit>? Employees);

/// <summary>Numbers shown next to the staff menu items. <see cref="LeaveRequests"/> is null for non-admins.</summary>
/// <param name="MyTasks">Open tasks given to me, plus finished ones waiting for my approval.</param>
/// <param name="AttendanceRequests">Attendance requests waiting for me; null for whoever manages no employee.</param>
public record NavCounts(int ReceiptsToReview, int StudentsMissingReceipts, int? LeaveRequests, int MyTasks = 0, int? AttendanceRequests = null);

internal static class SearchEndpoints
{
    public const int PerGroup = 5;

    public static void MapSearchEndpoints(this IEndpointRouteBuilder api)
    {
        api.MapGet("/search", SearchAsync).WithTags("Search").RequireAuthorization(Policies.Staff);
        api.MapGet("/nav/counts", CountsAsync).WithTags("Search").RequireAuthorization(Policies.Staff);
    }

    /// <summary>The quick search (Ctrl/⌘K): students, agents, programs, universities, and employees for admins.</summary>
    private static async Task<Ok<SearchResults>> SearchAsync(string? q, HttpContext http, EverestDbContext db)
    {
        var text = q?.Trim() ?? "";
        if (text.Length < 2)
        {
            return TypedResults.Ok(new SearchResults([], [], [], [], http.User.IsInRole(Roles.Admin) ? [] : null));
        }

        var p = StudentViews.LikePattern(text);
        var scope = MarketScope.For(http.User);
        var students = await scope.Students(db.Students.AsNoTracking())
            .Where(s => EF.Functions.ILike(s.FullName, p) || EF.Functions.ILike(s.PassportNumber!, p)
                        || EF.Functions.ILike(s.LegacyCode!, p)
                        || EF.Functions.ILike(s.Phone!, p) || EF.Functions.ILike(s.Email!, p))
            .OrderBy(s => s.FullName).Take(PerGroup)
            .Select(s => new SearchHit(s.Id, s.FullName, s.Agent == null ? null : s.Agent.FullName, null, null))
            .ToListAsync();
        var agents = await scope.Agents(db.Agents.AsNoTracking())
            .Where(a => EF.Functions.ILike(a.FullName, p) || EF.Functions.ILike(a.Phone, p)
                        || EF.Functions.ILike(a.City, p) || EF.Functions.ILike(a.Email!, p))
            .OrderBy(a => a.FullName).Take(PerGroup)
            .Select(a => new SearchHit(a.Id, a.FullName, a.City, null, null))
            .ToListAsync();
        var programs = await db.Programs.AsNoTracking()
            .Where(x => EF.Functions.ILike(x.Name, p) || EF.Functions.ILike(x.Faculty!, p))
            .OrderBy(x => x.Name).ThenBy(x => x.University.Name).Take(PerGroup)
            .Select(x => new SearchHit(x.Id, x.Name, x.University.Name, x.Degree, x.Language))
            .ToListAsync();
        var universities = await db.Universities.AsNoTracking()
            .Where(u => EF.Functions.ILike(u.Name, p) || EF.Functions.ILike(u.City!, p))
            .OrderBy(u => u.Name).Take(PerGroup)
            .Select(u => new SearchHit(u.Id, u.Name, u.City == null ? u.Country : u.City + ", " + u.Country, null, null))
            .ToListAsync();

        List<SearchHit>? employees = null;
        if (http.User.IsInRole(Roles.Admin))
        {
            employees = await db.Employees.AsNoTracking()
                .Where(e => EF.Functions.ILike(e.FullName, p) || EF.Functions.ILike(e.JobTitle, p) || EF.Functions.ILike(e.Phone, p))
                .OrderBy(e => e.FullName).Take(PerGroup)
                .Select(e => new SearchHit(e.Id, e.FullName, e.JobTitle, null, null))
                .ToListAsync();
        }

        return TypedResults.Ok(new SearchResults(students, agents, programs, universities, employees));
    }

    private static async Task<Ok<NavCounts>> CountsAsync(HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        var missing = AgentQueries.MissingReceipt(clock.Today);
        var me = http.User.UserId();
        var myTasks = await db.Tasks.CountAsync(t =>
            (t.AssigneeId == me && t.Status == Domain.Tasks.WorkTaskStatus.Open)
            || (t.CreatedById == me && t.Status == Domain.Tasks.WorkTaskStatus.AwaitingApproval));
        var installments = MarketScope.For(http.User).Installments(db.Installments, db);
        var team = db.TeamOf(http.User).Where(e => e.Status == EmployeeStatus.Active);
        return TypedResults.Ok(new NavCounts(
            // For whoever reviews them (R11-02).
            http.User.Can(Permissions.ManageEnrollments)
                ? await installments.SelectMany(i => i.Receipts).CountAsync(r => r.Status == ReceiptStatus.Pending)
                : 0,
            await installments.Where(missing).Select(i => i.Enrollment.StudentId).Distinct().CountAsync(),
            http.User.IsInRole(Roles.Admin) ? await db.LeaveRequests.CountAsync(r => r.Status == LeaveStatus.Pending) : null,
            myTasks,
            await team.AnyAsync()
                ? await db.AttendanceRequests.CountAsync(r => r.Status == AttendanceDecision.Pending && team.Any(e => e.Id == r.EmployeeId))
                : null));
    }
}
