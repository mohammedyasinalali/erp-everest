using System.Security.Claims;
using Everest.Api.Auth;
using Everest.Domain.Agents;
using Everest.Domain.Applications;
using Everest.Domain.Students;
using Everest.Infrastructure.Identity;
using Everest.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Agents;

/// <summary>
/// Which agents and students an employee sees (R03-02, R11-04): those of their own markets and those they are
/// responsible for themselves. Of the other markets they see the agents' names and owners only, and the founder's
/// agents not at all. A student without an agent belongs to sales (<see cref="Permissions.SeeDirectStudents"/>).
/// The CEO and the deputy see everything.
/// </summary>
internal sealed class MarketScope
{
    private readonly Guid _me;
    private readonly List<Guid> _markets;
    private readonly bool _seesDirect;

    private MarketScope(ClaimsPrincipal user)
    {
        // By the role, not by being the management: a deputy's handover keeps the reach of what was named for it,
        // and seeing changes nothing.
        IsLimited = !user.IsInRole(Roles.Admin);
        _me = user.UserId();
        _markets = user.FindAll(EverestClaims.Market).Select(c => Guid.Parse(c.Value)).ToList();
        _seesDirect = user.Can(Permissions.SeeDirectStudents);
    }

    public static MarketScope For(ClaimsPrincipal user) => new(user);

    /// <summary>False for the CEO and the deputy.</summary>
    public bool IsLimited { get; }

    public bool SeesDirectStudents => !IsLimited || _seesDirect;

    public bool WorksIn(Guid marketId) => !IsLimited || _markets.Contains(marketId);

    /// <summary>Whether the agent is shown in full, or (another market's) by name and owner only.</summary>
    public bool SeesFully(Guid? marketId, Guid? ownerId) =>
        !IsLimited || ownerId == _me || (marketId is { } m && _markets.Contains(m));

    /// <summary>Agents shown in full.</summary>
    public IQueryable<Agent> Agents(IQueryable<Agent> agents) =>
        !IsLimited ? agents : agents.Where(a => a.OwnerId == _me || (a.MarketId != null && _markets.Contains(a.MarketId.Value)));

    /// <summary>Agents listed at all: in full, or (the other markets') by name and owner only.</summary>
    public IQueryable<Agent> Listed(IQueryable<Agent> agents) =>
        !IsLimited
            ? agents
            : agents.Where(a => a.OwnerId == _me
                || (a.MarketId != null && (!a.Market!.IsFounder || _markets.Contains(a.MarketId.Value))));

    public IQueryable<Student> Students(IQueryable<Student> students) =>
        !IsLimited
            ? students
            : students.Where(s => s.ResponsibleId == _me
                || (s.AgentId == null
                    ? _seesDirect
                    : s.Agent!.OwnerId == _me || (s.Agent.MarketId != null && _markets.Contains(s.Agent.MarketId.Value))));

    /// <summary>
    /// The applications of the students they see, and those that came through an agent they see (a source dispute can
    /// give an application to another agent than the student's).
    /// </summary>
    public IQueryable<StudentApplication> Applications(IQueryable<StudentApplication> applications, EverestDbContext db)
    {
        if (!IsLimited)
        {
            return applications;
        }

        var students = Students(db.Students).Select(s => s.Id);
        var agents = Agents(db.Agents).Select(a => (Guid?)a.Id);
        return applications.Where(a => students.Contains(a.StudentId) || agents.Contains(a.AgentId));
    }

    public IQueryable<Installment> Installments(IQueryable<Installment> installments, EverestDbContext db)
    {
        if (!IsLimited)
        {
            return installments;
        }

        var students = Students(db.Students).Select(s => s.Id);
        return installments.Where(i => students.Contains(i.Enrollment.StudentId));
    }

    public IQueryable<PaymentReceipt> Receipts(IQueryable<PaymentReceipt> receipts, EverestDbContext db)
    {
        if (!IsLimited)
        {
            return receipts;
        }

        var students = Students(db.Students).Select(s => s.Id);
        return receipts.Where(r => students.Contains(r.Installment.Enrollment.StudentId));
    }

    public IQueryable<Commission> Commissions(IQueryable<Commission> commissions, EverestDbContext db)
    {
        if (!IsLimited)
        {
            return commissions;
        }

        var agents = Agents(db.Agents).Select(a => a.Id);
        return commissions.Where(c => agents.Contains(c.AgentId));
    }

    /// <summary>
    /// Whether a stored file may be opened: a file that belongs to a student, an application, an agent's paper, a payment
    /// receipt or an advance goes with that record, as the record itself does (R11-02). Files of nothing in a market
    /// (treasury proofs, company documents) are left to their own rules.
    /// </summary>
    public async Task<bool> MayOpenFileAsync(EverestDbContext db, Guid fileId)
    {
        if (!IsLimited)
        {
            return true;
        }

        var students = Students(db.Students).Select(s => s.Id);
        var applications = Applications(db.Applications, db).Select(a => a.Id);
        var agents = Agents(db.Agents).Select(a => a.Id);

        // Each query finds a record holding the file that they don't see; one is enough to refuse.
        return !await db.StudentFiles.AnyAsync(f => f.FileId == fileId && !students.Contains(f.StudentId))
               && !await db.ApplicationFiles.AnyAsync(f => f.FileId == fileId && !applications.Contains(f.ApplicationId))
               && !await db.AgentDocuments.AnyAsync(d => d.FileId == fileId && !agents.Contains(d.AgentId))
               && !await db.PaymentReceipts.AnyAsync(r => r.FileId == fileId && !students.Contains(r.Installment.Enrollment.StudentId))
               && !await db.InstallmentFundings.AnyAsync(f => f.AgreementFileId == fileId && !students.Contains(f.StudentId));
    }

    /// <summary>
    /// Refuses a request about a record the user doesn't see as if it didn't exist. Added to a route group;
    /// <paramref name="sees"/> looks for the record behind the route's <c>id</c> among those they see.
    /// </summary>
    public static Func<EndpointFilterInvocationContext, EndpointFilterDelegate, ValueTask<object?>> Filter(
        Func<EverestDbContext, MarketScope, Guid, Task<bool>> sees) =>
        async (context, next) =>
        {
            var scope = For(context.HttpContext.User);
            return scope.IsLimited
                   && context.HttpContext.Request.RouteValues.TryGetValue("id", out var raw)
                   && Guid.TryParse(raw?.ToString(), out var id)
                   && !await sees(context.HttpContext.RequestServices.GetRequiredService<EverestDbContext>(), scope, id)
                ? TypedResults.NotFound()
                : await next(context);
        };

    // ---- What the route groups are about ----

    public static Task<bool> OfAgent(EverestDbContext db, MarketScope scope, Guid id) =>
        scope.Agents(db.Agents).AnyAsync(a => a.Id == id);

    public static Task<bool> OfStudent(EverestDbContext db, MarketScope scope, Guid id) =>
        scope.Students(db.Students).AnyAsync(s => s.Id == id);

    public static Task<bool> OfEnrollment(EverestDbContext db, MarketScope scope, Guid id) =>
        scope.Students(db.Students).AnyAsync(s => db.Enrollments.Any(e => e.Id == id && e.StudentId == s.Id));

    public static Task<bool> OfInstallment(EverestDbContext db, MarketScope scope, Guid id) =>
        scope.Installments(db.Installments, db).AnyAsync(i => i.Id == id);

    public static Task<bool> OfReceipt(EverestDbContext db, MarketScope scope, Guid id) =>
        scope.Receipts(db.PaymentReceipts, db).AnyAsync(r => r.Id == id);

    public static Task<bool> OfApplication(EverestDbContext db, MarketScope scope, Guid id) =>
        scope.Applications(db.Applications, db).AnyAsync(a => a.Id == id);

    /// <summary>Those of <paramref name="users"/> who see the student, by the same rules: for telling them about something.</summary>
    public static async Task<IQueryable<ApplicationUser>> WhoSeeAsync(EverestDbContext db, IQueryable<ApplicationUser> users, Guid studentId)
    {
        var student = await db.Students.Where(s => s.Id == studentId)
            .Select(s => new
            {
                s.AgentId,
                s.ResponsibleId,
                Owner = s.Agent == null ? null : s.Agent.OwnerId,
                Market = s.Agent == null ? null : s.Agent.MarketId,
            })
            .SingleAsync();
        var management = Positions.All.Where(p => p.Role == Roles.Admin).Select(p => p.Name).ToArray();
        var isDirect = student.AgentId is null;
        var direct = db.HoldersOf(Permissions.SeeDirectStudents);
        return users.Where(u => management.Contains(u.Position)
            || u.Id == student.ResponsibleId || u.Id == student.Owner
            || (isDirect && direct.Any(d => d.Id == u.Id))
            || db.UserMarkets.Any(m => m.UserId == u.Id && m.MarketId == student.Market));
    }
}
