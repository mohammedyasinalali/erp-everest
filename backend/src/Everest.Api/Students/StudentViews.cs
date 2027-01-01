using Everest.Api.Agents;
using Everest.Api.Auth;
using Everest.Api.Common;
using Everest.Domain.Students;
using Everest.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Students;

internal static class StudentViews
{
    /// <summary>Everything the student profile shows about their enrollments.</summary>
    public static IQueryable<Enrollment> WithDetails(this IQueryable<Enrollment> query) =>
        query
            .Include(e => e.University)
            .Include(e => e.Student)
            .Include(e => e.Installments).ThenInclude(i => i.Receipts).ThenInclude(r => r.File)
            .Include(e => e.Commission).ThenInclude(c => c!.Agent)
            .AsSplitQuery();

    public static async Task<StudentProfile> ProfileAsync(
        EverestDbContext db, Student s, DateOnly today, System.Security.Claims.ClaimsPrincipal user)
    {
        var enrollments = await db.Enrollments.AsNoTracking().WithDetails()
            .Where(e => e.StudentId == s.Id)
            .OrderByDescending(e => e.EnrolledOn)
            .ToListAsync();
        var credited = await Agents.AgentEndpoints.OwnerNamesAsync(
            db, enrollments.SelectMany(e => new[] { e.CreditedOwnerId, e.CancelledById }));
        var fromApplications = await FromApplicationsAsync(db, enrollments.Select(e => e.Id));
        // Whose share each registration carries: its own agent's once recorded, otherwise the agent it came through, who
        // isn't always the student's (R03-03). The table's answer goes only to whoever enters the share.
        var sources = await Commissions.AgentShares.SourcesAsync(db, enrollments.Select(e => e.Id).ToList());
        var sourceIds = sources.Values.OfType<Guid>().Distinct().ToList();
        var sourceAgents = await db.Agents.AsNoTracking().Where(a => sourceIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id);
        var owed = enrollments.ToDictionary(
            e => e.Id,
            e => e.Commission?.Agent ?? (sources.GetValueOrDefault(e.Id) is { } source ? sourceAgents.GetValueOrDefault(source) : null));
        var mayEnter = enrollments.Where(e => owed[e.Id] is { } agent && Commissions.AgentShares.CanEnter(user, agent))
            .Select(e => e.Id).ToHashSet();
        var agreed = await Agents.AgentRates.AgreedAsync(db, mayEnter);
        var approves = user.Can(Everest.Infrastructure.Identity.Permissions.ManageCommissions);
        var responsibles = await db.Set<StudentResponsible>().AsNoTracking().Where(r => r.StudentId == s.Id)
            .OrderByDescending(r => r.StartedAt).ThenBy(r => r.EndedAt != null).ToListAsync();
        var people = await Agents.AgentEndpoints.OwnerNamesAsync(
            db, responsibles.SelectMany(r => new[] { (Guid?)r.UserId, r.SetById }));
        var applications = await Applications.StudentRecords.ApplicationsAsync(db, s.Id);
        var history = responsibles
            .Select(r => new ResponsibleRow(
                new NamedRef(r.UserId, people.GetValueOrDefault(r.UserId, "")), r.StartedAt, r.EndedAt,
                r.SetById is { } by ? people.GetValueOrDefault(by) : null))
            .ToList();

        return new StudentProfile(
            s.Id,
            s.FullName,
            s.Nationality,
            s.PassportNumber,
            s.Phone,
            s.Email,
            s.Agent is { } agent ? new NamedRef(agent.Id, agent.FullName) : null,
            s.CreatedAt,
            enrollments.Select(e => ToView(
                e, today, fromApplications.Contains(e.Id), e.CancelledById is { } by ? credited.GetValueOrDefault(by) : null) with
            {
                CreditedTo = e.CreditedOwnerId is { } o ? credited.GetValueOrDefault(o) : null,
                // On a cancelled registration nothing is entered: a share not paid yet can only be taken away.
                CanSetCommission = mayEnter.Contains(e.Id) && !e.IsCancelled,
                CanClearCommission = mayEnter.Contains(e.Id) && e.IsCancelled && e.Commission is { IsOpen: true, Settled: 0m },
                // What the table gave and why the share isn't that are the agent's terms: for whoever enters or approves it.
                Commission = e.Commission is null || approves || mayEnter.Contains(e.Id)
                    ? ToView(e, today).Commission
                    : ToView(e, today).Commission! with { Agreed = null, DifferenceReason = null },
                Agreed = agreed.GetValueOrDefault(e.Id)?.ToDto(),
                ShareAgent = owed[e.Id] is { } shareAgent ? new NamedRef(shareAgent.Id, shareAgent.FullName) : null,
            }).ToList(),
            s.Code,
            s.PassportCountry,
            s.BirthDate,
            await Applications.StudentRecords.FilesAsync(db, s.Id, mayRemove: f => Applications.StudentRecords.StaffMayRemove(f, user)),
            applications,
            user.Can(Everest.Infrastructure.Identity.Permissions.ChangePassport),
            s.LegacyCode,
            Applications.ApplicantDetails.Of(s),
            s.FirstName,
            s.LastName,
            s.Agent is { } owner && Commissions.AgentShares.CanEnter(user, owner),
            history.FirstOrDefault(r => r.EndedAt is null)?.Employee,
            history,
            user.Can(Everest.Infrastructure.Identity.Permissions.AssignStudents),
            s.Agent is { } a && MarketScope.For(user).SeesFully(a.MarketId, a.OwnerId),
            Applications.StudentRecords.StaffMayEdit(user, s),
            Applications.StudentRecords.StaffMayMoveAgent(user, s, hasApplied: applications.Count > 0 || enrollments.Count > 0),
            await HandRegistrations.BeforeAsync(db));
    }

    /// <summary>Registrations made from an application, which only the application cancels (R01-04).</summary>
    public static async Task<HashSet<Guid>> FromApplicationsAsync(EverestDbContext db, IEnumerable<Guid> enrollmentIds)
    {
        var ids = enrollmentIds.ToList();
        return (await db.Applications.Where(a => a.EnrollmentId != null && ids.Contains(a.EnrollmentId.Value))
            .Select(a => a.EnrollmentId!.Value).ToListAsync()).ToHashSet();
    }

    /// <param name="cancelledBy">Who cancelled it, for a cancelled one.</param>
    public static EnrollmentView ToView(Enrollment e, DateOnly today, bool fromApplication = false, string? cancelledBy = null)
    {
        var installments = e.Installments.OrderBy(i => i.Number).ToList();
        return new EnrollmentView(
            e.Id,
            new NamedRef(e.University.Id, e.University.Name),
            e.Program,
            e.EnrolledOn,
            e.Commission is { } c
                ? new EnrollmentCommission(
                    MoneyDto.From(c.Amount), c.Status, c.PaidOn, new NamedRef(c.AgentId, c.Agent.FullName),
                    c.AgreedAmount is { } agreed ? new MoneyDto(agreed, c.AgreedCurrency!.Value) : null, c.DifferenceReason)
                : null,
            installments.Select(i => ToRow(i, today, e.IsCancelled)).ToList(),
            MoneyTotals.Sum(installments.Select(i => i.Amount)),
            MoneyTotals.Sum(installments.Where(i => i.StatusOn(today) == InstallmentStatus.Confirmed).Select(i => i.Amount)),
            e.CanBeDeleted && !fromApplication,
            FromApplication: fromApplication,
            Cancelled: e.CancelledAt is { } at ? new EnrollmentCancellation(at, cancelledBy, e.CancelReason!) : null);
    }

    /// <param name="kept">An installment of a cancelled registration: shown as it was, with nothing late and nothing to do.</param>
    public static StudentInstallmentRow ToRow(Installment i, DateOnly today, bool kept = false)
    {
        var status = i.StatusOn(today);
        var missing = !kept && status is InstallmentStatus.AwaitingReceipt or InstallmentStatus.Rejected;
        return new StudentInstallmentRow(
            i.Id,
            i.Number,
            MoneyDto.From(i.Amount),
            i.DueOn,
            status,
            missing ? Math.Max(0, today.DayNumber - i.DueOn.DayNumber) : 0,
            i.LatestReceipt is { } r ? AgentViews.ToDto(r) : null,
            !kept && !i.HasLiveReceipt,
            !kept && i.Receipts.Count == 0);
    }

    /// <summary>"%text%" for ILIKE, with the wildcard characters in the text escaped.</summary>
    public static string LikePattern(string search) =>
        $"%{search.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_")}%";
}
