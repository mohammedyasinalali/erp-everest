using Everest.Api.Applications;
using Everest.Api.Audit;
using Everest.Api.Auth;
using Everest.Api.Common;
using Everest.Api.Notifications;
using Everest.Api.Students;
using Everest.Domain.Common;
using Everest.Domain.Notifications;
using Everest.Domain.Partners;
using Everest.Infrastructure.Identity;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Everest.Api.Partners;

/// <summary>
/// Partners (universities and intermediary companies) and their agreement versions (R04-02, R04-03), and the route
/// an application goes through (R04-01). Terms are written in a draft and locked once in force.
/// </summary>
internal static class PartnerEndpoints
{
    public static void MapPartnerEndpoints(this IEndpointRouteBuilder api)
    {
        var manage = Policies.For(Permissions.ManageAgreements);
        var partners = api.MapGroup("/partners").WithTags("Partners").RequireAuthorization(manage);
        partners.MapGet("/", ListAsync);
        partners.MapPost("/", CreateAsync);
        partners.MapGet("/faculties", FacultiesAsync);
        partners.MapGet("/{id:guid}", GetAsync).AuditView("Partner");
        partners.MapPut("/{id:guid}", UpdateAsync);
        partners.MapPost("/{id:guid}/agreements", NewDraftAsync);

        var agreements = api.MapGroup("/agreements").WithTags("Partners").RequireAuthorization(manage);
        agreements.MapPut("/{id:guid}", SaveTermsAsync);
        agreements.MapPost("/{id:guid}/activate", ActivateAsync);
        agreements.MapPost("/{id:guid}/end", EndAsync);
        agreements.MapDelete("/{id:guid}", DeleteDraftAsync);
        agreements.MapGet("/{id:guid}/calculate", CalculateAsync);

        var route = Policies.For(Permissions.ChooseRoute);
        var applications = api.MapGroup("/applications/{id:guid}").WithTags("Applications").RequireAuthorization(route);
        applications.MapGet("/routes", RoutesAsync);
        applications.MapPut("/route", SetRouteAsync);
    }

    private static async Task<Ok<List<PartnerRow>>> ListAsync(EverestDbContext db)
    {
        var partners = await db.Partners.AsNoTracking().Include(p => p.Agreements).OrderBy(p => p.Name).ToListAsync();
        return TypedResults.Ok(partners.Select(p =>
        {
            var active = p.ActiveAgreement;
            return new PartnerRow(
                p.Id, p.Name, p.Kind, p.Country, active?.Version, active?.EffectiveFrom,
                p.Agreements.Any(a => a.Status == AgreementStatus.Draft),
                p.Kind == PartnerKind.Company ? active?.UniversityIds.Count ?? 0 : 1);
        }).ToList());
    }

    private static async Task<Results<Created<PartnerDetail>, ValidationProblem, ProblemHttpResult>> CreateAsync(
        CreatePartnerRequest request, EverestDbContext db)
    {
        Partner partner;
        if (request.Kind == PartnerKind.University)
        {
            var university = request.UniversityId is { } uid ? await db.Universities.SingleOrDefaultAsync(u => u.Id == uid) : null;
            if (university is null)
            {
                return Problems.Validation("universityId", "Choose the university.");
            }

            if (await db.Partners.AnyAsync(p => p.UniversityId == university.Id))
            {
                return Problems.Conflict("university_taken", "This university is already a partner.");
            }

            partner = Partner.ForUniversity(university, request.Contact, request.Notes);
        }
        else
        {
            try
            {
                partner = Partner.Company(request.Name!, request.Country, request.Contact, request.Notes);
            }
            catch (DomainException ex)
            {
                return Problems.Validation("name", ex);
            }
        }

        db.Partners.Add(partner);
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return Problems.Conflict("university_taken", "This university is already a partner.");
        }

        return TypedResults.Created($"/api/partners/{partner.Id}", await DetailAsync(db, partner.Id));
    }

    private static async Task<Results<Ok<PartnerDetail>, NotFound>> GetAsync(Guid id, EverestDbContext db) =>
        await db.Partners.AnyAsync(p => p.Id == id) ? TypedResults.Ok(await DetailAsync(db, id)) : TypedResults.NotFound();

    private static async Task<Results<Ok<PartnerDetail>, NotFound, ValidationProblem>> UpdateAsync(
        Guid id, UpdatePartnerRequest request, EverestDbContext db)
    {
        var partner = await db.Partners.SingleOrDefaultAsync(p => p.Id == id);
        if (partner is null)
        {
            return TypedResults.NotFound();
        }

        try
        {
            partner.Update(request.Name, request.Country, request.Contact, request.Notes);
        }
        catch (DomainException ex)
        {
            return Problems.Validation("name", ex);
        }

        await db.SaveChangesAsync();
        return TypedResults.Ok(await DetailAsync(db, id));
    }

    private static async Task<Results<Created<PartnerDetail>, NotFound, ProblemHttpResult>> NewDraftAsync(
        Guid id, NewDraftRequest request, EverestDbContext db)
    {
        var partner = await LoadAsync(db, id);
        if (partner is null)
        {
            return TypedResults.NotFound();
        }

        try
        {
            db.Agreements.Add(partner.NewDraft(request.Currency, request.EffectiveFrom));
        }
        catch (DomainException ex)
        {
            return Problems.Conflict("draft_exists", ex.Message);
        }

        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return Problems.Conflict("draft_exists", "Someone started a draft version at the same time.");
        }

        return TypedResults.Created($"/api/partners/{id}", await DetailAsync(db, id));
    }

    private static async Task<Results<Ok<PartnerDetail>, NotFound, ValidationProblem, ProblemHttpResult>> SaveTermsAsync(
        Guid id, SaveTermsRequest request, EverestDbContext db)
    {
        var agreement = await db.Agreements.Include(a => a.Partner).SingleOrDefaultAsync(a => a.Id == id);
        if (agreement is null)
        {
            return TypedResults.NotFound();
        }

        if (agreement.Status != AgreementStatus.Draft)
        {
            return Problems.Conflict("not_draft", "A version in force can't be changed: make a new version.");
        }

        var universityIds = agreement.Partner.Kind == PartnerKind.Company ? request.UniversityIds ?? [] : [];
        var known = await db.Universities.Where(u => universityIds.Contains(u.Id)).Select(u => u.Id).ToListAsync();
        if (known.Count != universityIds.Distinct().Count())
        {
            return Problems.Validation("universityIds", "One of the universities doesn't exist.");
        }

        try
        {
            agreement.SetTerms(
                request.EffectiveFrom, request.EffectiveBasis, request.EndsOn, request.Currency, request.Base, request.RateKind,
                request.Rate, request.Rules ?? [], request.Exclusive, request.Discounts ?? [], request.Conditions ?? [], request.Collection, universityIds,
                request.Exceptions, request.Notes);
        }
        catch (DomainException ex)
        {
            return Problems.Validation("terms", ex);
        }

        return await SaveAsync(db, agreement.PartnerId);
    }

    private static async Task<Results<Ok<PartnerDetail>, NotFound, ValidationProblem, ProblemHttpResult>> ActivateAsync(
        Guid id, HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        var partnerId = await db.Agreements.Where(a => a.Id == id).Select(a => (Guid?)a.PartnerId).SingleOrDefaultAsync();
        var partner = partnerId is { } pid ? await LoadAsync(db, pid) : null;
        if (partner is null)
        {
            return TypedResults.NotFound();
        }

        try
        {
            partner.Activate(partner.Agreements.Single(a => a.Id == id), http.User.UserId(), clock.Now);
        }
        catch (DomainException ex)
        {
            return Problems.Validation("agreement", ex);
        }

        return await SaveAsync(db, partner.Id);
    }

    private static async Task<Results<Ok<PartnerDetail>, NotFound, ValidationProblem, ProblemHttpResult>> EndAsync(
        Guid id, EndAgreementRequest request, EverestDbContext db)
    {
        var agreement = await db.Agreements.SingleOrDefaultAsync(a => a.Id == id);
        if (agreement is null)
        {
            return TypedResults.NotFound();
        }

        try
        {
            agreement.End(request.LastDay);
        }
        catch (DomainException ex)
        {
            return Problems.Validation("agreement", ex);
        }

        return await SaveAsync(db, agreement.PartnerId);
    }

    private static async Task<Results<NoContent, NotFound, ProblemHttpResult>> DeleteDraftAsync(Guid id, EverestDbContext db)
    {
        var partnerId = await db.Agreements.Where(a => a.Id == id).Select(a => (Guid?)a.PartnerId).SingleOrDefaultAsync();
        var partner = partnerId is { } pid ? await LoadAsync(db, pid) : null;
        if (partner is null)
        {
            return TypedResults.NotFound();
        }

        try
        {
            var draft = partner.Agreements.Single(a => a.Id == id);
            partner.DeleteDraft(draft);
            db.Agreements.Remove(draft);
        }
        catch (DomainException ex)
        {
            return Problems.Conflict("not_draft", ex.Message);
        }

        await db.SaveChangesAsync();
        return TypedResults.NoContent();
    }

    /// <summary>The faculties taught at these universities, to write an agreement's rules with.</summary>
    private static async Task<Ok<List<string>>> FacultiesAsync(Guid[] universityIds, EverestDbContext db) =>
        TypedResults.Ok(await db.Programs.Where(p => universityIds.Contains(p.UniversityId) && p.Faculty != null)
            .Select(p => p.Faculty!).Distinct().OrderBy(f => f).ToListAsync());

    /// <summary>What a version gives on a given fee, by one of its rules when it has any: a worked example next to the terms.</summary>
    private static async Task<Results<Ok<CalculationResult>, NotFound, ValidationProblem>> CalculateAsync(
        Guid id, decimal fee, EverestDbContext db, int rule = 0)
    {
        var agreement = await db.Agreements.AsNoTracking().SingleOrDefaultAsync(a => a.Id == id);
        if (agreement is null)
        {
            return TypedResults.NotFound();
        }

        if (fee <= 0 || decimal.Round(fee, 2) != fee)
        {
            return Problems.Validation("fee", "Enter a fee greater than zero.");
        }

        var result = agreement.Example(new Money(fee, agreement.Currency), rule);
        return TypedResults.Ok(new CalculationResult(result is null ? null : MoneyDto.From(result)));
    }

    /// <summary>The versions in force that cover the application's university, each with what it would give.</summary>
    private static async Task<Results<Ok<List<RouteOption>>, NotFound>> RoutesAsync(Guid id, EverestDbContext db)
    {
        var application = await db.Applications.AsNoTracking().Include(a => a.Student).Include(a => a.Program)
            .SingleOrDefaultAsync(a => a.Id == id);
        if (application is null)
        {
            return TypedResults.NotFound();
        }

        var subject = AgreementSubject.Of(application);
        return TypedResults.Ok((await CoveringAsync(db, application.UniversityId))
            .OrderBy(a => a.Partner.Kind).ThenBy(a => a.Partner.Name)
            .Select(a => new RouteOption(
                a.Id, a.PartnerId, a.Partner.Name, a.Partner.Kind, a.Version,
                a.Calculate(application.Fee, null, subject) is { } m ? MoneyDto.From(m) : null,
                a.Fits(subject), a.Exclusive && a.Fits(subject)))
            .ToList());
    }

    private static async Task<List<Agreement>> CoveringAsync(EverestDbContext db, Guid universityId) =>
        (await db.Agreements.AsNoTracking().Include(a => a.Partner).Where(a => a.Status == AgreementStatus.Active).ToListAsync())
        .Where(a => a.Partner.Covers(a, universityId)).ToList();

    private static async Task<Results<Ok<ApplicationDetail>, NotFound, ValidationProblem, ProblemHttpResult>> SetRouteAsync(
        Guid id, RouteRequest request, HttpContext http, EverestDbContext db, CompanyClock clock, Notifier notifier)
    {
        var application = await ApplicationViews.LoadAsync(db, id);
        var agreement = await db.Agreements.Include(a => a.Partner).SingleOrDefaultAsync(a => a.Id == request.AgreementId);
        if (application is null)
        {
            return TypedResults.NotFound();
        }

        if (agreement is null)
        {
            return Problems.Validation("agreementId", "Choose an agreement.");
        }

        // Someone else alone brings such students to this university (R04-02): going around them is an exception, with its reason.
        var subject = AgreementSubject.Of(application);
        if (application.AgreementId != agreement.Id && string.IsNullOrWhiteSpace(request.Note) && !(agreement.Exclusive && agreement.Fits(subject))
            && (await CoveringAsync(db, application.UniversityId)).Find(a => a.Exclusive && a.Fits(subject)) is { } exclusive)
        {
            return Problems.Validation("note", $"{exclusive.Partner.Name} has these students exclusively. Write why this one goes another way.");
        }

        // The student has paid: another route now is the documented exception of R04-01.
        var exception = application.RouteNeedsReason && application.AgreementId != agreement.Id;
        try
        {
            application.SetRoute(agreement, request.Note, http.User.UserId(), clock.Now);
            await Commissions.CommissionHooks.RouteChosenAsync(db, application, agreement, clock.Today);
        }
        catch (RouteExceptionRequired ex)
        {
            return Problems.Validation("note", ex);
        }
        catch (DomainException ex)
        {
            return Problems.Validation("agreementId", ex);
        }

        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            return Problems.Conflict("stale", "The application changed meanwhile. Reload and try again.");
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return Problems.Conflict("stale", "The application changed meanwhile. Reload and try again.");
        }

        if (exception)
        {
            await RouteChangedAsync(db, notifier, application, agreement, http);
        }

        return TypedResults.Ok(await ApplicationViews.DetailAsync(db, application, http.User));
    }

    /// <summary>
    /// Tells those concerned that a route moved after payment, with its reason (R04-01). They are told, not asked: the
    /// deputy, whoever runs admissions, and the employee who answers for the student. Each of them sees the route on
    /// the application already.
    /// </summary>
    private static async Task RouteChangedAsync(
        EverestDbContext db, Notifier notifier, Domain.Applications.StudentApplication application, Agreement agreement, HttpContext http)
    {
        var me = http.User.UserId();
        var data = ApplicationEndpoints.Data(application);
        data["partner"] = agreement.Partner.Name;
        data["reason"] = application.RouteNote ?? "";
        data["by"] = http.User.FindFirst(EverestClaims.FullName)?.Value ?? "";
        var link = ApplicationEndpoints.Link(application);
        string[] positions = [Positions.Deputy, Positions.AdmissionsManager];
        await notifier.ToPositionsAsync(positions, NotificationType.ApplicationRouteChanged, data, link, me, application.StudentId);
        if (application.Student.ResponsibleId is { } responsible && responsible != me
            && !await db.Users.AnyAsync(u => u.Id == responsible && positions.Contains(u.Position)))
        {
            await notifier.ToUsersAsync([responsible], NotificationType.ApplicationRouteChanged, data, link);
        }
    }

    private static Task<Partner?> LoadAsync(EverestDbContext db, Guid id) =>
        db.Partners.Include(p => p.Agreements).SingleOrDefaultAsync(p => p.Id == id);

    private static async Task<Results<Ok<PartnerDetail>, NotFound, ValidationProblem, ProblemHttpResult>> SaveAsync(
        EverestDbContext db, Guid partnerId)
    {
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            return Problems.Conflict("stale", "This version changed meanwhile. Reload and try again.");
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return Problems.Conflict("stale", "Another version was put in force at the same time. Reload and try again.");
        }

        return TypedResults.Ok(await DetailAsync(db, partnerId));
    }

    private static async Task<PartnerDetail> DetailAsync(EverestDbContext db, Guid id)
    {
        var partner = await db.Partners.AsNoTracking()
            .Include(p => p.University)
            .Include(p => p.Agreements)
            .SingleAsync(p => p.Id == id);

        var universityIds = partner.Agreements.SelectMany(a => a.UniversityIds).Distinct().ToList();
        var universities = await db.Universities.Where(u => universityIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.Name);
        var activators = partner.Agreements.Select(a => a.ActivatedById).OfType<Guid>().Distinct().ToList();
        var names = await db.Users.Where(u => activators.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName);
        var agreementIds = partner.Agreements.Select(a => a.Id).ToList();
        var used = await db.Applications.Where(a => a.AgreementId != null && agreementIds.Contains(a.AgreementId.Value))
            .GroupBy(a => a.AgreementId!.Value)
            .ToDictionaryAsync(g => g.Key, g => g.Count());

        return new PartnerDetail(
            partner.Id,
            partner.Name,
            partner.Kind,
            partner.University is { } u ? new NamedRef(u.Id, u.Name) : null,
            partner.Country,
            partner.Contact,
            partner.Notes,
            partner.Agreements.OrderByDescending(a => a.Version).Select(a => new AgreementView(
                a.Id, a.Version, a.Status, a.EffectiveFrom, a.EffectiveBasis, a.EndsOn, a.Currency, a.Base, a.RateKind, a.Rate, a.Rules, a.Exclusive,
                a.Discounts, a.Conditions, a.Collection,
                a.UniversityIds.Where(universities.ContainsKey).Select(x => new NamedRef(x, universities[x])).ToList(),
                a.Exceptions, a.Notes,
                a.ActivatedById is { } by ? names.GetValueOrDefault(by) : null,
                a.ActivatedAt,
                used.GetValueOrDefault(a.Id))).ToList());
    }
}
