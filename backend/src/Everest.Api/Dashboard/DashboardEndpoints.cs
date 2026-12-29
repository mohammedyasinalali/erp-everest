using Everest.Api.Agents;
using Everest.Api.Auth;
using Everest.Api.Common;
using Everest.Api.Documents;
using Everest.Domain.Agents;
using Everest.Domain.Documents;
using Everest.Domain.Employees;
using Everest.Domain.Students;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Dashboard;

public record DashboardAgents(int Active, int MissingReceipts, int AgentsWithMissingReceipts);

public record DashboardEmployees(int Active, int AwayToday);

/// <param name="EndingSoon">Documents and agents' contracts that end within the warning period.</param>
public record DashboardDocuments(int Total, int EndingSoon);

public record DashboardDecisions(int ReceiptsToReview, int LeaveRequests, int DueCommissions, List<MoneyDto> CommissionsDue);

public enum ReminderKind
{
    /// <summary>An employee asked for leave (admins). Can be approved right from the dashboard.</summary>
    LeaveRequest,

    /// <summary>An agent uploaded a receipt that is waiting for review.</summary>
    ReceiptToReview,

    /// <summary>An agent has installments past due without an accepted receipt.</summary>
    OverdueReceipts,

    /// <summary>An agent's contract ends soon.</summary>
    ContractEnding,

    /// <summary>A company document ends soon (agents' contracts have their own reminder).</summary>
    DocumentEnding,
}

/// <summary>One line in "notifications and reminders": what needs attention now, with where to act.</summary>
public record Reminder(ReminderKind Kind, Dictionary<string, string> Data, DateTimeOffset? At, string Link, Guid? ActionId);

/// <summary>The home page. Employee numbers and leave are for admins only (null / 0 for staff).</summary>
public record DashboardResponse(
    DashboardAgents Agents,
    DashboardEmployees? Employees,
    DashboardDocuments Documents,
    DashboardDecisions Decisions,
    List<Reminder> Reminders);

internal static class DashboardEndpoints
{
    /// <summary>How far ahead an agent's contract end counts as "ending soon".</summary>
    public const int ContractWarningDays = DocumentStates.WarningDays;

    private const int MaxReminders = 8;

    /// <summary>Places kept for what ends soon, however much else is waiting.</summary>
    private const int MinDeadlines = 3;

    public static void MapDashboardEndpoints(this IEndpointRouteBuilder api)
    {
        api.MapGet("/dashboard", GetAsync).WithTags("Dashboard").RequireAuthorization(Policies.Staff);
    }

    private static async Task<Ok<DashboardResponse>> GetAsync(
        HttpContext http, EverestDbContext db, CompanyClock clock, Everest.Api.Calendar.CalendarService calendars)
    {
        var today = clock.Today;
        var isAdmin = http.User.IsInRole(Infrastructure.Identity.Roles.Admin);
        var missing = AgentQueries.MissingReceipt(today);
        var contractLimit = today.AddDays(ContractWarningDays);

        // ── Agents ────────────────────────────────────────────────────────────
        // Their own markets, and whoever they are responsible for (R03-02).
        var scope = MarketScope.For(http.User);
        var activeAgents = await scope.Agents(db.Agents).CountAsync(a => a.Status == AgentStatus.Active);
        var overdueByAgent = await scope.Installments(db.Installments, db)
            .Where(i => i.Enrollment.Student.AgentId != null)
            .Where(missing)
            .GroupBy(i => i.Enrollment.Student.AgentId!.Value)
            .Select(g => new { AgentId = g.Key, Count = g.Count(), OldestDue = g.Min(i => i.DueOn) })
            .ToListAsync();

        // ── Receipts and commissions waiting ──────────────────────────────────
        // A receipt waits for whoever records payments (R11-02): nobody else is told they have some to review.
        var mayReview = http.User.Can(Infrastructure.Identity.Permissions.ManageEnrollments);
        var toReview = await scope.Receipts(db.PaymentReceipts, db)
            .Where(r => mayReview && r.Status == ReceiptStatus.Pending && r.Installment.Enrollment.Student.AgentId != null)
            .OrderByDescending(r => r.SubmittedAt)
            .Select(r => new
            {
                AgentId = r.Installment.Enrollment.Student.AgentId!.Value,
                Student = r.Installment.Enrollment.Student.FullName,
                r.SubmittedAt,
            })
            .ToListAsync();
        var due = (await scope.Commissions(db.Commissions, db).Where(c => Commissions.AgentShares.Owed.Contains(c.Status))
                .Select(c => new { c.Amount.Currency, Left = c.Amount.Amount - c.Settled }).ToListAsync())
            .Select(c => new Everest.Domain.Common.Money(c.Left, c.Currency)).ToList();

        // ── Documents / contracts ─────────────────────────────────────────────
        var visible = db.DocumentIndex
            .VisibleTo(db, await DocumentAccess.ForAsync(db, http.User, clock.Now))
            .Where(r => r.ArchivedAt == null);
        var documents = await visible.CountAsync();
        // Agents' contracts come from the agent's record: they count even before the paper is uploaded.
        var endingDocuments = await visible
            .Where(r => r.Source == DocumentIndexRow.DocumentSource)
            .InState(DocumentState.EndingSoon, today)
            .MostUrgentFirst(today)
            .ToListAsync();
        var endingContracts = await scope.Agents(db.Agents)
            .Where(a => a.Status == AgentStatus.Active && a.ContractEndsOn != null
                        && a.ContractEndsOn >= today && a.ContractEndsOn <= contractLimit)
            .OrderBy(a => a.ContractEndsOn)
            .Select(a => new { a.Id, a.FullName, EndsOn = a.ContractEndsOn!.Value })
            .ToListAsync();

        // ── Employees and leave (admins) ──────────────────────────────────────
        DashboardEmployees? employees = null;
        var leaveRequests = new List<(Guid Id, Guid EmployeeId, string Name, int Days, DateOnly From, DateOnly To, DateTimeOffset At, int OverBy, bool CanReview)>();
        if (isAdmin)
        {
            employees = new DashboardEmployees(
                await db.Employees.CountAsync(e => e.Status == EmployeeStatus.Active),
                await db.LeaveRequests.CountAsync(r =>
                    r.Status == LeaveStatus.Approved && r.StartsOn <= today && r.EndsOn >= today
                    && r.Employee.Status == EmployeeStatus.Active));
            // Requests over the annual allowance are allowed; the admin deciding sees by how much.
            var calendar = await calendars.GetAsync();
            var asking = await db.LeaveRequests.Where(r => r.Status == LeaveStatus.Pending).Select(r => r.EmployeeId).Distinct().ToListAsync();
            var employeesAsking = await db.Employees.AsNoTracking().Include(e => e.LeaveRequests)
                .Where(e => asking.Contains(e.Id)).ToListAsync();
            leaveRequests = employeesAsking
                .SelectMany(e => e.LeaveRequests.Where(r => r.Status == LeaveStatus.Pending)
                    .Select(r => (r.Id, e.Id, e.FullName, r.WorkingDayCount, r.StartsOn, r.EndsOn, r.RequestedAt, e.AnnualLeaveOverBy(r, calendar),
                        Employees.LeaveChain.ReviewerFor(http.User, e) is { } role && r.CanBeReviewedBy(role))))
                .OrderByDescending(r => r.RequestedAt)
                .ToList();
        }

        // ── Reminders: things to act on, most actionable first ────────────────
        var agentIds = overdueByAgent.Select(o => o.AgentId).Concat(toReview.Select(r => r.AgentId)).Distinct().ToList();
        var agentNames = await db.Agents.Where(a => agentIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id, a => a.FullName);

        var reminders = new List<Reminder>();
        reminders.AddRange(leaveRequests.Select(r => new Reminder(
            ReminderKind.LeaveRequest,
            LeaveData(r.Name, r.Days, r.From, r.To, r.OverBy),
            r.At,
            $"/employees/{r.EmployeeId}",
            // Approving from here only for whoever's step it is: never one's own request.
            r.CanReview ? r.Id : null)));
        reminders.AddRange(toReview
            .GroupBy(r => r.AgentId)
            .Select(g => new Reminder(
                ReminderKind.ReceiptToReview,
                new() { ["agent"] = agentNames.GetValueOrDefault(g.Key, ""), ["count"] = $"{g.Count()}", ["student"] = g.First().Student },
                g.Max(r => r.SubmittedAt),
                $"/agents/{g.Key}",
                null)));
        reminders.AddRange(overdueByAgent
            .OrderByDescending(o => o.Count)
            .ThenBy(o => o.OldestDue)
            .Select(o => new Reminder(
                ReminderKind.OverdueReceipts,
                new()
                {
                    ["agent"] = agentNames.GetValueOrDefault(o.AgentId, ""),
                    ["count"] = $"{o.Count}",
                    ["oldestDays"] = $"{today.DayNumber - o.OldestDue.DayNumber}",
                },
                null,
                $"/agents/{o.AgentId}",
                null)));
        var deadlines = endingContracts.Select(c => (c.EndsOn, Reminder: new Reminder(
            ReminderKind.ContractEnding,
            new() { ["agent"] = c.FullName, ["date"] = $"{c.EndsOn:yyyy-MM-dd}", ["daysLeft"] = $"{c.EndsOn.DayNumber - today.DayNumber}" },
            null,
            $"/agents/{c.Id}",
            null))).ToList();
        deadlines.AddRange(endingDocuments.Select(d => (d.EndsOn!.Value, new Reminder(
            ReminderKind.DocumentEnding,
            new()
            {
                ["title"] = d.Title,
                ["party"] = d.Party ?? "",
                ["date"] = $"{d.EndsOn:yyyy-MM-dd}",
                ["daysLeft"] = $"{d.EndsOn!.Value.DayNumber - today.DayNumber}",
            },
            null,
            $"/documents/{d.Id}",
            null))));

        var waiting = reminders.Take(MaxReminders - Math.Min(MinDeadlines, deadlines.Count)).ToList();
        var shown = waiting.Concat(deadlines.OrderBy(d => d.EndsOn).Select(d => d.Reminder)).Take(MaxReminders).ToList();

        return TypedResults.Ok(new DashboardResponse(
            new DashboardAgents(activeAgents, overdueByAgent.Sum(o => o.Count), overdueByAgent.Count),
            employees,
            new DashboardDocuments(documents, endingContracts.Count + endingDocuments.Count),
            new DashboardDecisions(toReview.Count, leaveRequests.Count, due.Count, MoneyTotals.Sum(due)),
            shown));
    }

    private static Dictionary<string, string> LeaveData(string name, int days, DateOnly from, DateOnly to, int overBy)
    {
        var data = new Dictionary<string, string>
        {
            ["employee"] = name, ["days"] = $"{days}", ["from"] = $"{from:yyyy-MM-dd}", ["to"] = $"{to:yyyy-MM-dd}",
        };
        if (overBy > 0)
        {
            data["overBy"] = $"{overBy}";
        }

        return data;
    }
}
