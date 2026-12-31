using System.Security.Claims;
using Everest.Api.Agents;
using Everest.Api.Auth;
using Everest.Api.Common;
using Everest.Api.Students;
using Everest.Domain.Applications;
using Everest.Domain.Files;
using Everest.Infrastructure.Identity;
using Everest.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Applications;

internal static class ApplicationViews
{
    public const int PageSize = 50;

    /// <summary>Letters from Everest that the student's agent may open; their own uploads they always may.</summary>
    public static readonly ApplicationFileKind[] SharedWithAgent =
    [
        ApplicationFileKind.PreliminaryAcceptance, ApplicationFileKind.FinalAcceptance, ApplicationFileKind.Visa,
    ];

    /// <summary>What tells that an acceptance came out.</summary>
    public static readonly ApplicationFileKind[] AcceptanceLetters =
        [ApplicationFileKind.PreliminaryAcceptance, ApplicationFileKind.FinalAcceptance];

    public static IQueryable<StudentApplication> WithParts(this IQueryable<StudentApplication> query) =>
        query.Include(a => a.Student).Include(a => a.University).Include(a => a.Program);

    public static async Task<List<ApplicationRow>> RowsAsync(EverestDbContext db, IReadOnlyCollection<StudentApplication> applications)
    {
        var agentIds = applications.Where(a => a.AgentId != null).Select(a => a.AgentId!.Value).Distinct().ToList();
        var agents = agentIds.Count == 0
            ? []
            : await db.Agents.Where(g => agentIds.Contains(g.Id)).ToDictionaryAsync(g => g.Id, g => g.FullName);
        return applications.Select(a => ToRow(a, agents)).ToList();
    }

    public static ApplicationRow ToRow(StudentApplication a, IReadOnlyDictionary<Guid, string> agents) =>
        new(
            a.Id,
            a.Code,
            new NamedRef(a.Student.Id, a.Student.FullName),
            a.Student.Code,
            new NamedRef(a.University.Id, a.University.Name),
            new NamedRef(a.Program.Id, a.Program.Name),
            a.Program.Faculty,
            a.Program.Degree,
            a.Program.Language,
            a.IntakeYear,
            a.IntakeTerm,
            MoneyDto.From(a.Fee),
            a.Stage,
            a.StageChangedAt,
            a.StageNote,
            a.VisaStatus,
            a.OfferExpiresOn,
            a.AgentId is { } id && agents.TryGetValue(id, out var name) ? new NamedRef(id, name) : null,
            a.CreatedAt);

    public static FileDto ToDto(StoredFile f) => new(f.Id, f.FileName, f.ContentType, f.SizeBytes);

    public static ApplicationFileRow ToFileRow(ApplicationFile f) => new(f.Id, f.Kind, ToDto(f.File), f.CreatedAt, f.AgentId != null);

    public static Task<StudentApplication?> LoadAsync(EverestDbContext db, Guid id) =>
        db.Applications.WithParts()
            .Include(a => a.Enrollment).ThenInclude(e => e!.Commission)
            .Include(a => a.Agreement).ThenInclude(g => g!.Partner)
            .Include(a => a.History)
            .Include(a => a.Files).ThenInclude(f => f.File)
            .AsSplitQuery()
            .SingleOrDefaultAsync(a => a.Id == id);

    /// <summary>The application as staff see it, or as its agent sees it when <paramref name="agentId"/> is set.</summary>
    public static async Task<ApplicationDetail> DetailAsync(
        EverestDbContext db, StudentApplication a, ClaimsPrincipal user, Guid? agentId = null)
    {
        var row = (await RowsAsync(db, [a]))[0];
        var userIds = a.History.Where(h => h.ById != null).Select(h => h.ById!.Value).Distinct().ToList();
        var users = await db.Users.Where(u => userIds.Contains(u.Id))
            .Select(u => new { u.Id, u.FullName, u.AgentId })
            .ToDictionaryAsync(u => u.Id);

        string? By(Guid? id)
        {
            if (id is null || !users.TryGetValue(id.Value, out var u))
            {
                return null;
            }

            // Agents see their own people by name and "Everest" for the company.
            return agentId is null || u.AgentId == agentId ? u.FullName : null;
        }

        // Two steps can carry the same time, and the database hands rows back in no promised order: the ids, made in
        // the order of the steps, settle it.
        var history = a.History.OrderBy(h => h.At).ThenBy(h => h.Id)
            .Select(h => new ApplicationStepRow(h.From, h.To, h.Note, By(h.ById), h.At, (long)h.Waited.TotalMinutes))
            .ToList();

        var files = a.Files
            .Where(f => agentId is null || f.AgentId == agentId || (f.AgentId == null && SharedWithAgent.Contains(f.Kind)))
            .OrderBy(f => f.CreatedAt)
            .Select(ToFileRow)
            .ToList();

        if (agentId is not null)
        {
            return new ApplicationDetail(row, history, files, null, a.VisaNote, a.CancelReason, [], false, false);
        }

        var process = user.Can(Permissions.ProcessAdmissions);
        var registered = user.Can(Permissions.EditRegistered);
        return new ApplicationDetail(
            row,
            history,
            files,
            a.EnrollmentId,
            a.VisaNote,
            a.CancelReason,
            process ? a.NextStages.ToList() : [],
            !a.IsClosed && (a.IsRegistered ? registered : process),
            !a.IsClosed && (a.IsRegistered ? registered : process),
            process,
            a.Agreement is { } g
                ? new Everest.Api.Partners.ApplicationRoute(
                    g.PartnerId, g.Partner.Name, g.Partner.Kind, g.Id, g.Version, g.Status, a.RouteNote, a.RouteSetAt,
                    user.Can(Permissions.ManageAgreements) && g.Calculate(a.Fee, null, Everest.Domain.Partners.AgreementSubject.Of(a)) is { } expected ? MoneyDto.From(expected) : null)
                : null,
            !a.IsClosed && user.Can(Permissions.ChooseRoute),
            user.Can(Permissions.ManageCommissions) ? await CommissionAsync(db, a.Id) : null,
            row.Agent is { } agent && await MarketScope.OfAgent(db, MarketScope.For(user), agent.Id),
            !a.IsClosed && user.Can(Permissions.ChooseRoute) && a.RouteNeedsReason);
    }

    private static async Task<Everest.Api.Commissions.ApplicationCommission?> CommissionAsync(EverestDbContext db, Guid applicationId)
    {
        var c = await db.PartnerCommissions.AsNoTracking().Include(x => x.Collections).Include(x => x.Claims)
            .AsSplitQuery()
            .SingleOrDefaultAsync(x => x.ApplicationId == applicationId);
        return c is null
            ? null
            : new Everest.Api.Commissions.ApplicationCommission(
                c.Id, c.Status, new MoneyDto(c.Entitlement, c.Currency), new MoneyDto(c.Outstanding, c.Currency));
    }
}
