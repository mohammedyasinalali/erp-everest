using System.Security.Claims;
using Everest.Api.Agents;
using Everest.Api.Auth;
using Everest.Api.Common;
using Everest.Api.Notifications;
using Everest.Api.Students;
using Everest.Api.Tasks;
using Everest.Domain.Applications;
using Everest.Domain.Common;
using Everest.Domain.Notifications;
using Everest.Domain.Students;
using Everest.Infrastructure.Identity;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Everest.Api.Disputes;

/// <summary>
/// Two sources claiming one application (owner spec R03-03). Every claim is kept and the dispute goes to whoever may
/// settle it; meanwhile the agent's commission on the registration is neither approved nor paid. Only the winner can
/// benefit from the registration.
/// </summary>
internal static class DisputeEndpoints
{
    /// <summary>Who may put a dispute on record: admissions, finance, the sales manager, the market managers, the management.</summary>
    private static readonly string[] MayOpen =
    [
        Permissions.ProcessAdmissions, Permissions.ManageCommissions, Permissions.SeeAllLeads, Permissions.TransferAgents,
        Permissions.ApproveAgentTransfers,
    ];

    public static void MapDisputeEndpoints(this IEndpointRouteBuilder api)
    {
        var applications = api.MapGroup("/applications").WithTags("Disputes").RequireAuthorization(Policies.Staff)
            .AddEndpointFilter(MarketScope.Filter(MarketScope.OfApplication));
        applications.MapGet("/{id:guid}/disputes", OfApplicationAsync);
        applications.MapPost("/{id:guid}/disputes", OpenAsync).InHandover(MayOpen);

        var disputes = api.MapGroup("/disputes").WithTags("Disputes").RequireAuthorization(Policies.Staff);
        disputes.MapGet("/", OpenListAsync);
        disputes.MapPost("/{id:guid}/resolve", ResolveAsync).InHandover(Permissions.ApproveAgentTransfers);
    }

    private static bool CanOpen(ClaimsPrincipal user) => MayOpen.Any(user.Can);

    /// <summary>The deputy or the CEO settle any dispute; the sales manager one inside the sales team.</summary>
    private static bool CanResolve(ClaimsPrincipal user, DisputeAuthority authority) =>
        user.Can(Permissions.ApproveAgentTransfers)
        || (authority == DisputeAuthority.SalesManager && user.Position() == Positions.SalesManager && !user.InHandover());

    /// <summary>An application with an open source dispute: its agent commission waits (R03-03).</summary>
    public static IQueryable<Guid> DisputedEnrollments(EverestDbContext db) =>
        from d in db.SourceDisputes
        join a in db.Applications on d.ApplicationId equals a.Id
        where d.Status == DisputeStatus.Open && a.EnrollmentId != null
        select a.EnrollmentId!.Value;

    private static async Task<Results<Ok<List<DisputeView>>, NotFound>> OfApplicationAsync(Guid id, HttpContext http, EverestDbContext db)
    {
        if (!await db.Applications.AnyAsync(a => a.Id == id))
        {
            return TypedResults.NotFound();
        }

        var disputes = await db.SourceDisputes.AsNoTracking().Include(d => d.Claims)
            .Where(d => d.ApplicationId == id).OrderByDescending(d => d.OpenedAt).ToListAsync();
        return TypedResults.Ok(await ViewsAsync(db, http.User, disputes));
    }

    /// <summary>Open disputes the signed-in user may settle, oldest first.</summary>
    private static async Task<Ok<List<DisputeView>>> OpenListAsync(HttpContext http, EverestDbContext db)
    {
        var applications = MarketScope.For(http.User).Applications(db.Applications, db).Select(a => a.Id);
        var open = await db.SourceDisputes.AsNoTracking().Include(d => d.Claims)
            .Where(d => d.Status == DisputeStatus.Open && applications.Contains(d.ApplicationId)).OrderBy(d => d.OpenedAt).ToListAsync();
        var views = await ViewsAsync(db, http.User, open);
        return TypedResults.Ok(views.Where(v => v.CanResolve).ToList());
    }

    /// <summary>
    /// Puts a second source's claim on record against the one on the application, or adds a claim to the open dispute.
    /// </summary>
    private static async Task<Results<Created<DisputeView>, NotFound, ValidationProblem, ProblemHttpResult>> OpenAsync(
        Guid id, OpenDisputeRequest request, HttpContext http, EverestDbContext db, CompanyClock clock, Notifier notifier)
    {
        if (!CanOpen(http.User))
        {
            return Problems.Forbidden("forbidden", "You can't put a source dispute on record.");
        }

        var application = await db.Applications.SingleOrDefaultAsync(a => a.Id == id);
        if (application is null)
        {
            return TypedResults.NotFound();
        }

        if (request.SubmittedOn > clock.Today || request.IncumbentSubmittedOn > clock.Today)
        {
            return Problems.Validation(request.SubmittedOn > clock.Today ? "submittedOn" : "incumbentSubmittedOn",
                "Papers can't have been sent in the future.");
        }

        if (!Enum.IsDefined(request.ClaimantKind) || !await ClaimantExistsAsync(db, request.ClaimantKind, request.ClaimantId))
        {
            return Problems.Validation("claimantId", "Choose an agent or an active employee.");
        }

        SourceDispute dispute;
        var opened = false;
        try
        {
            var challenger = new SourceClaim(request.ClaimantKind, request.ClaimantId, request.SubmittedOn, request.Evidence);
            var existing = await db.SourceDisputes.Include(d => d.Claims)
                .SingleOrDefaultAsync(d => d.ApplicationId == id && d.Status == DisputeStatus.Open);
            if (existing is not null)
            {
                existing.AddClaim(challenger);
                db.SourceClaims.Add(challenger);
                dispute = existing;
            }
            else
            {
                if (await IncumbentAsync(db, application, request.IncumbentSubmittedOn ?? clock.DayOf(application.CreatedAt)) is not { } incumbent)
                {
                    return Problems.Conflict("no_source",
                        "The application has no agent or consultant on record to dispute. Set its source instead.");
                }

                dispute = new SourceDispute(id, incumbent, challenger, request.Note, http.User.UserId(), clock.Now);
                db.SourceDisputes.Add(dispute);
                opened = true;
            }
        }
        catch (DomainException ex)
        {
            return Problems.Validation("claimantId", ex);
        }

        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return Problems.Conflict("stale", "A dispute was opened on this application meanwhile. Reload and add the claim to it.");
        }

        var view = (await ViewsAsync(db, http.User, [dispute]))[0];
        if (opened)
        {
            var data = new Dictionary<string, string>
            {
                ["code"] = view.ApplicationCode,
                ["student"] = view.Student.Name,
                ["by"] = http.User.FindFirst(EverestClaims.FullName)?.Value ?? "",
            };
            await (dispute.Authority == DisputeAuthority.Management
                ? notifier.ToHoldersAsync(Permissions.ApproveAgentTransfers, NotificationType.SourceDisputeOpened, data,
                    $"/applications/{id}", http.User.UserId(), application.StudentId)
                : notifier.ToPositionsAsync([Positions.SalesManager], NotificationType.SourceDisputeOpened, data,
                    $"/applications/{id}", http.User.UserId(), application.StudentId));
        }

        return TypedResults.Created($"/api/applications/{id}/disputes", view);
    }

    /// <summary>
    /// Settles it for one claim. When another source wins, the application moves to it and the losing agent's unpaid
    /// share is removed, with the payout asked for it if one was, so that only one source benefits from the
    /// registration. The share is then the winner's to be entered (see <see cref="Commissions.AgentShares.SourcesAsync"/>).
    /// </summary>
    private static async Task<Results<Ok<DisputeView>, NotFound, ValidationProblem, ProblemHttpResult>> ResolveAsync(
        Guid id, ResolveDisputeRequest request, HttpContext http, EverestDbContext db, CompanyClock clock, Notifier notifier)
    {
        var dispute = await db.SourceDisputes.Include(d => d.Claims).SingleOrDefaultAsync(d => d.Id == id);
        if (dispute is null || !await MarketScope.OfApplication(db, MarketScope.For(http.User), dispute.ApplicationId))
        {
            return TypedResults.NotFound();
        }

        if (!CanResolve(http.User, dispute.Authority))
        {
            return Problems.Forbidden("not_your_dispute", dispute.Authority == DisputeAuthority.Management
                ? "An agent is involved: the deputy or the CEO settles it."
                : "The sales manager, the deputy or the CEO settles it.");
        }

        if (!dispute.IsOpen)
        {
            return Problems.Conflict("dispute_settled", "The dispute is already settled.");
        }

        var application = await db.Applications.SingleAsync(a => a.Id == dispute.ApplicationId);
        SourceClaim winner;
        try
        {
            winner = dispute.Resolve(request.WinnerClaimId, request.Decision, http.User.UserId(), clock.Now);
        }
        catch (DomainException ex)
        {
            return Problems.Validation(ex.Message.StartsWith("Choose", StringComparison.Ordinal) ? "winnerClaimId" : "decision", ex);
        }

        // The winner becomes the application's source; a consultant's win makes it a direct one.
        var source = winner.Kind == ClaimantKind.Agent ? winner.AgentId : null;
        if (application.AgentId != source)
        {
            application.SetSource(source);
            if (application.EnrollmentId is { } enrollmentId)
            {
                var enrollment = await db.Enrollments.Include(e => e.Commission).SingleAsync(e => e.Id == enrollmentId);
                if (enrollment.Commission is { } share && share.AgentId != source)
                {
                    // Money that already went to the losing agent comes back first: one registration never pays two.
                    if (share.Status == CommissionStatus.Paid || share.Settled > 0)
                    {
                        return Problems.Conflict("commission_paid",
                            "The losing agent's share was already paid, in full or in part. Reverse that payment in the treasury first, then settle the dispute.");
                    }

                    // A payout only asked for moved nothing: the request goes with the share.
                    if (share.Status == CommissionStatus.PayoutRequested)
                    {
                        share.WithdrawPayoutRequest();
                    }

                    await Commissions.AgentDebts.WithdrawAsync(db, share, http.User.UserId(), clock.Now);
                    enrollment.ClearCommission();
                }
            }
        }

        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            return Problems.Conflict("stale", "The dispute changed meanwhile. Reload and try again.");
        }

        var view = (await ViewsAsync(db, http.User, [dispute]))[0];
        var to = dispute.Claims.Where(c => c.ConsultantId != null).Select(c => c.ConsultantId!.Value)
            .Append(dispute.OpenedById).Where(u => u != http.User.UserId()).Distinct().ToList();
        await notifier.ToUsersAsync(to, NotificationType.SourceDisputeResolved, new Dictionary<string, string>
        {
            ["code"] = view.ApplicationCode,
            ["student"] = view.Student.Name,
            ["winner"] = view.Claims.Single(c => c.Id == winner.Id).Claimant.Name,
        }, $"/applications/{dispute.ApplicationId}");
        return TypedResults.Ok(view);
    }

    private static async Task<bool> ClaimantExistsAsync(EverestDbContext db, ClaimantKind kind, Guid id) =>
        kind == ClaimantKind.Agent
            ? await db.Agents.AnyAsync(a => a.Id == id)
            : await TaskEndpoints.CompanyUsers(db).AnyAsync(u => u.Id == id);

    /// <summary>The source on record: the application's agent, or else the consultant whose inquiry became the student.</summary>
    private static async Task<SourceClaim?> IncumbentAsync(EverestDbContext db, StudentApplication application, DateOnly submittedOn)
    {
        if (application.AgentId is { } agentId)
        {
            return new SourceClaim(ClaimantKind.Agent, agentId, submittedOn, null);
        }

        var consultant = await db.Leads.Where(l => l.StudentId == application.StudentId)
            .OrderBy(l => l.ConvertedAt).Select(l => (Guid?)l.ConsultantId).FirstOrDefaultAsync();
        return consultant is { } c ? new SourceClaim(ClaimantKind.Consultant, c, submittedOn, null) : null;
    }

    private static async Task<List<DisputeView>> ViewsAsync(EverestDbContext db, ClaimsPrincipal user, List<SourceDispute> disputes)
    {
        var applicationIds = disputes.Select(d => d.ApplicationId).Distinct().ToList();
        var applications = await db.Applications.Where(a => applicationIds.Contains(a.Id))
            .Select(a => new { a.Id, a.Code, StudentId = a.Student.Id, Student = a.Student.FullName, University = a.University.Name, a.University.ProtectionDays })
            .ToDictionaryAsync(a => a.Id);
        var claims = disputes.SelectMany(d => d.Claims).ToList();
        var agentIds = claims.Where(c => c.AgentId != null).Select(c => c.AgentId!.Value).Distinct().ToList();
        var agents = await db.Agents.Where(a => agentIds.Contains(a.Id)).Select(a => new { a.Id, a.FullName }).ToDictionaryAsync(a => a.Id, a => a.FullName);
        var userIds = claims.Where(c => c.ConsultantId != null).Select(c => c.ConsultantId!.Value)
            .Concat(disputes.Select(d => d.OpenedById))
            .Concat(disputes.Where(d => d.ResolvedById != null).Select(d => d.ResolvedById!.Value))
            .Distinct().ToList();
        var users = await db.Users.Where(u => userIds.Contains(u.Id)).Select(u => new { u.Id, u.FullName }).ToDictionaryAsync(u => u.Id, u => u.FullName);
        NamedRef Person(Guid id) => new(id, users.GetValueOrDefault(id, ""));

        return disputes.Select(d =>
            {
                var a = applications[d.ApplicationId];
                return new DisputeView(
                    d.Id, d.ApplicationId, a.Code, new NamedRef(a.StudentId, a.Student), a.University, a.ProtectionDays, d.Status, d.Authority,
                    d.Note, Person(d.OpenedById), d.OpenedAt,
                    d.Claims.OrderBy(c => c.SubmittedOn).Select(c => new ClaimRow(
                        c.Id, c.Kind,
                        c.AgentId is { } ag ? new NamedRef(ag, agents.GetValueOrDefault(ag, "")) : Person(c.ConsultantId!.Value),
                        c.SubmittedOn, c.Evidence, c.IsIncumbent)).ToList(),
                    d.Suggested(a.ProtectionDays).Id,
                    d.WinnerClaimId, d.Decision,
                    d.ResolvedById is { } r ? Person(r) : null, d.ResolvedAt,
                    d.IsOpen && CanResolve(user, d.Authority));
            })
            .ToList();
    }
}
