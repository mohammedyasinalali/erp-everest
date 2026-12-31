using System.Security.Claims;
using Everest.Api.Agents;
using Everest.Api.Applications;
using Everest.Api.Audit;
using Everest.Api.Auth;
using Everest.Api.Common;
using Everest.Api.Students;
using Everest.Api.Notifications;
using Everest.Domain.Common;
using Everest.Domain.Notifications;
using Everest.Domain.Sales;
using Everest.Domain.Students;
using Everest.Infrastructure.Identity;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Sales;

/// <summary>Sales inquiries, their follow-ups and price offers (owner spec R02-01, R02-02).</summary>
internal static class LeadEndpoints
{
    private const int PageSize = 50;

    public static void MapLeadEndpoints(this IEndpointRouteBuilder api)
    {
        var leads = api.MapGroup("/leads").WithTags("Sales").RequireAuthorization(Policies.For(Permissions.ManageLeads));
        leads.MapGet("/", ListAsync);
        leads.MapPost("/", CreateAsync);
        leads.MapGet("/consultants", ConsultantsAsync);
        leads.MapGet("/program-price/{programId:guid}", ProgramPriceAsync);
        leads.MapPut("/program-price/{programId:guid}", SetFloorAsync).RequireAuthorization(Policies.For(Permissions.ApproveOffers));
        leads.MapGet("/{id:guid}", GetAsync).AuditView("Lead");
        leads.MapPut("/{id:guid}", UpdateAsync);
        leads.MapPost("/{id:guid}/notes", AddNoteAsync);
        leads.MapPost("/{id:guid}/lost", LostAsync);
        leads.MapPost("/{id:guid}/reopen", ReopenAsync);
        leads.MapPost("/{id:guid}/convert", ConvertAsync);
        leads.MapPut("/{id:guid}/offer", SaveOfferAsync);
        leads.MapPost("/{id:guid}/offer/approve", ApproveOfferAsync).RequireAuthorization(Policies.For(Permissions.ApproveOffers));
        leads.MapPost("/{id:guid}/offer/reject", RejectOfferAsync).RequireAuthorization(Policies.For(Permissions.ApproveOffers));
    }

    /// <summary>A consultant works on their own inquiries only (R11-02); the sales manager and above see all.</summary>
    private static IQueryable<Lead> Visible(EverestDbContext db, ClaimsPrincipal user)
    {
        var leads = db.Leads.AsQueryable();
        if (user.Can(Permissions.SeeAllLeads))
        {
            return leads;
        }

        var me = user.UserId();
        return leads.Where(l => l.ConsultantId == me);
    }

    private static bool IsOpen(LeadStatus status) => status != LeadStatus.Converted && status != LeadStatus.Lost;

    /// <summary>
    /// What a consultant has to get back to today: a follow-up that fell due, or an offer whose date passed while the
    /// inquiry is still open (R02-02 keeps the offer's validity).
    /// </summary>
    private static System.Linq.Expressions.Expression<Func<Lead, bool>> Due(DateOnly today) => l =>
        (l.FollowUpOn != null && l.FollowUpOn <= today)
        || (l.Status != LeadStatus.Converted && l.Status != LeadStatus.Lost
            && l.Offer != null && l.Offer.Status != OfferStatus.Rejected && l.Offer.ValidUntil < today);

    private static async Task<Ok<LeadsPage>> ListAsync(
        HttpContext http, EverestDbContext db, CompanyClock clock, LeadStatus? status, string? view, string? search, int page = 1)
    {
        var all = Visible(db, http.User).AsNoTracking();
        var query = all;
        if (view == "mine")
        {
            var me = http.User.UserId();
            query = query.Where(l => l.ConsultantId == me);
        }
        else if (view == "followups")
        {
            query = query.Where(Due(clock.Today));
        }
        else if (view == "offers")
        {
            query = query.Where(l => l.Offer != null && l.Offer.Status == OfferStatus.PendingApproval);
        }

        if (status is { } s)
        {
            query = query.Where(l => l.Status == s);
        }
        else if (view is null or "mine")
        {
            query = query.Where(l => l.Status != LeadStatus.Converted && l.Status != LeadStatus.Lost);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = $"%{search.Trim()}%";
            query = query.Where(l => EF.Functions.ILike(l.FullName, pattern) || EF.Functions.ILike(l.Phone, pattern));
        }

        page = Math.Max(1, page);
        var total = await query.CountAsync();
        var rows = await query
            .OrderBy(l => l.FollowUpOn == null)
            .ThenBy(l => l.FollowUpOn)
            .ThenByDescending(l => l.CreatedAt)
            .Skip((page - 1) * PageSize)
            .Take(PageSize)
            .Select(l => new
            {
                Lead = l,
                OfferStatus = l.Offer == null ? (OfferStatus?)null : l.Offer.Status,
                OfferUntil = l.Offer == null ? null : l.Offer.ValidUntil,
            })
            .ToListAsync();
        var names = await NamesAsync(db, rows.Select(r => r.Lead.ConsultantId));
        var due = await all.CountAsync(Due(clock.Today));
        var pending = await all.CountAsync(l => l.Offer != null && l.Offer.Status == OfferStatus.PendingApproval);

        return TypedResults.Ok(new LeadsPage(
            rows.Select(r => new LeadRow(
                r.Lead.Id, r.Lead.FullName, r.Lead.Phone, r.Lead.Source, r.Lead.Status, r.Lead.Interest, r.Lead.FollowUpOn,
                new NamedRef(r.Lead.ConsultantId, names.GetValueOrDefault(r.Lead.ConsultantId) ?? "—"),
                r.Lead.IsAttributed, r.OfferStatus, r.Lead.CreatedAt,
                IsOpen(r.Lead.Status) && r.OfferStatus != OfferStatus.Rejected && r.OfferUntil < clock.Today)).ToList(),
            total, page, PageSize, due, pending));
    }

    private static async Task<Ok<List<NamedRef>>> ConsultantsAsync(EverestDbContext db) =>
        TypedResults.Ok(await db.Users.AsNoTracking()
            .Where(u => u.IsActive && (u.Position == Positions.SalesConsultant || u.Position == Positions.SalesManager))
            .OrderBy(u => u.FullName)
            .Select(u => new NamedRef(u.Id, u.FullName))
            .ToListAsync());

    private static async Task<Results<Created<LeadDetail>, ValidationProblem>> CreateAsync(
        SaveLeadRequest request, HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        var me = http.User.UserId();
        var (consultant, problem) = await ConsultantAsync(db, http.User, request.ConsultantId, me);
        if (problem is not null)
        {
            return problem;
        }

        var (referrer, referrerProblem) = await ReferrerAsync(db, http.User, request.ReferrerStudentId);
        if (referrerProblem is not null)
        {
            return referrerProblem;
        }

        Lead lead;
        try
        {
            lead = new Lead(request.FullName, request.Phone, request.Source, consultant, me);
            lead.Update(request.FullName, request.Phone, request.Source, request.Interest, request.FollowUpOn,
                request.BroadcastRef, request.ReferrerName, referrer);
        }
        catch (DomainException ex)
        {
            return Problems.Validation("lead", ex);
        }

        db.Leads.Add(lead);
        await db.SaveChangesAsync();
        return TypedResults.Created($"/api/leads/{lead.Id}", await DetailAsync(db, lead.Id, http.User, clock.Today));
    }

    private static async Task<Results<Ok<LeadDetail>, NotFound>> GetAsync(Guid id, HttpContext http, EverestDbContext db, CompanyClock clock) =>
        await Visible(db, http.User).AnyAsync(l => l.Id == id)
            ? TypedResults.Ok(await DetailAsync(db, id, http.User, clock.Today))
            : TypedResults.NotFound();

    private static async Task<Results<Ok<LeadDetail>, NotFound, ValidationProblem, ProblemHttpResult>> UpdateAsync(
        Guid id, SaveLeadRequest request, HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        var lead = await Visible(db, http.User).SingleOrDefaultAsync(l => l.Id == id);
        if (lead is null)
        {
            return TypedResults.NotFound();
        }

        if (request.ConsultantId is { } consultantId && consultantId != lead.ConsultantId)
        {
            var (consultant, problem) = await ConsultantAsync(db, http.User, consultantId, http.User.UserId());
            if (problem is not null)
            {
                return problem;
            }

            // The student that came of it goes with the inquiry, unless someone else was made responsible since.
            var previous = lead.ConsultantId;
            lead.AssignTo(consultant);
            if (lead.StudentId is { } studentId)
            {
                var student = await db.Students.Include(s => s.Responsibles).SingleAsync(s => s.Id == studentId);
                if (student.ResponsibleId == previous)
                {
                    student.SetResponsible(consultant, http.User.UserId(), clock.Now);
                }
            }
        }

        var (referrer, referrerProblem) = await ReferrerAsync(db, http.User, request.ReferrerStudentId);
        if (referrerProblem is not null)
        {
            return referrerProblem;
        }

        return await SaveAsync(db, http.User, clock.Today, lead, () => lead.Update(request.FullName, request.Phone, request.Source,
            request.Interest, request.FollowUpOn, request.BroadcastRef, request.ReferrerName, referrer));
    }

    private static Task<Results<Ok<LeadDetail>, NotFound, ValidationProblem, ProblemHttpResult>> AddNoteAsync(
        Guid id, AddLeadNoteRequest request, HttpContext http, EverestDbContext db, CompanyClock clock) =>
        ChangeAsync(id, http, db, (lead, me) => db.Add(lead.AddNote(request.Text, request.NextFollowUpOn, me, clock.Now)));

    private static Task<Results<Ok<LeadDetail>, NotFound, ValidationProblem, ProblemHttpResult>> LostAsync(
        Guid id, LostLeadRequest request, HttpContext http, EverestDbContext db) =>
        ChangeAsync(id, http, db, (lead, _) => lead.MarkLost(request.Reason));

    private static Task<Results<Ok<LeadDetail>, NotFound, ValidationProblem, ProblemHttpResult>> ReopenAsync(
        Guid id, HttpContext http, EverestDbContext db) =>
        ChangeAsync(id, http, db, (lead, _) => lead.Reopen());

    /// <summary>
    /// The inquiry becomes a student by passport, without entering anything twice (R02-01). A passport already on file
    /// links that student instead of creating a second one; the referral and its date stay on the inquiry.
    /// </summary>
    private static async Task<Results<Ok<LeadDetail>, NotFound, ValidationProblem, ProblemHttpResult>> ConvertAsync(
        Guid id, ConvertLeadRequest request, HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        var lead = await Visible(db, http.User).SingleOrDefaultAsync(l => l.Id == id);
        if (lead is null)
        {
            return TypedResults.NotFound();
        }

        var student = await FindByPassportAsync(db, request.PassportNumber, request.PassportCountry);
        var created = false;
        try
        {
            if (student is null)
            {
                student = new Student(lead.FullName);
                student.UpdateDetails(request.Nationality, lead.Phone, request.Email, request.BirthDate);
                student.SetPassport(request.PassportNumber, request.PassportCountry);
                db.Students.Add(student);
                created = true;
            }

            lead.ConvertTo(student, clock.Now);
            GiveToConsultant(student, lead, http.User.UserId(), clock.Now);
            await db.SaveChangesAsync();
        }
        catch (DomainException ex)
        {
            return Problems.Validation("lead", ex);
        }
        catch (DbUpdateException ex) when (created && StudentRecords.IsPassportClash(ex))
        {
            // Someone registered the same passport at the same moment: link theirs.
            db.Entry(student!).State = EntityState.Detached;
            student = await FindByPassportAsync(db, request.PassportNumber, request.PassportCountry);
            lead.ConvertTo(student!, clock.Now);
            GiveToConsultant(student!, lead, http.User.UserId(), clock.Now);
            await db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            return Problems.Conflict("stale", "The inquiry just changed. Reload and try again.");
        }

        return TypedResults.Ok(await DetailAsync(db, id, http.User, clock.Today));
    }

    /// <summary>A direct student is their consultant's; an agent's student, or one someone already has, stays where they are.</summary>
    private static void GiveToConsultant(Student student, Lead lead, Guid byId, DateTimeOffset at)
    {
        if (student.AgentId is null && student.ResponsibleId is null)
        {
            student.SetResponsible(lead.ConsultantId, byId, at);
        }
    }

    /// <summary>The offer: base and minimum from the program; below the minimum, cashback or an exception wait for approval.</summary>
    private static async Task<Results<Ok<LeadDetail>, NotFound, ValidationProblem, ProblemHttpResult>> SaveOfferAsync(
        Guid id, SaveOfferRequest request, HttpContext http, EverestDbContext db, CompanyClock clock, Notifier notifier)
    {
        if (request.ValidUntil < clock.Today)
        {
            return Problems.Validation("validUntil", "The offer can't be good until a day that already passed.");
        }

        var lead = await Visible(db, http.User).Include(l => l.Offer).SingleOrDefaultAsync(l => l.Id == id);
        if (lead is null)
        {
            return TypedResults.NotFound();
        }

        var program = await db.Programs.AsNoTracking().SingleOrDefaultAsync(p => p.Id == request.ProgramId);
        if (program is null)
        {
            return Problems.Validation("programId", "Program not found.");
        }

        if (request.ApplicationId is { } applicationId
            && (lead.StudentId is null || !await db.Applications.AnyAsync(a => a.Id == applicationId && a.StudentId == lead.StudentId)))
        {
            return Problems.Validation("applicationId", "Pick one of this student's applications.");
        }

        // R05-02: with the agent's share on that registration, the cashback never passes Everest's own commission.
        if (request.ApplicationId is { } linked
            && await Commissions.AgentShares.CashbackLeftAsync(db, linked, program.Currency, request.Cashback, lead.Offer?.Id) is { } left)
        {
            return Commissions.AgentShares.CashbackProblem(http.User, left, program.Currency);
        }

        var isNew = lead.Offer is null;
        var saved = await SaveAsync(db, http.User, clock.Today, lead, () =>
        {
            var offer = lead.MakeOffer(new Money(program.EffectiveFee, program.Currency), program.MinimumPrice,
                request.Price, request.Cashback, request.ValidUntil, request.Exception, http.User.UserId(), clock.Now);
            offer.ForProgram(program.Id);
            offer.ForApplication(request.ApplicationId);
            if (isNew)
            {
                db.Add(offer);
            }
        });

        // R02-02: whoever approves offers hears of one that waits for them, instead of finding it in a list.
        if (saved.Result is Ok<LeadDetail> && lead.Offer!.Status == OfferStatus.PendingApproval)
        {
            await notifier.ToHoldersAsync(
                Permissions.ApproveOffers, NotificationType.OfferApprovalNeeded, OfferData(lead, program.Name), $"/sales/{lead.Id}", http.User.UserId());
        }

        return saved;
    }

    private static Dictionary<string, string> OfferData(Lead lead, string? program = null)
    {
        var data = new Dictionary<string, string> { ["name"] = lead.FullName, ["status"] = lead.Offer!.Status.ToString() };
        if (program is not null)
        {
            data["program"] = program;
        }

        return data;
    }

    private static async Task<Results<Ok<LeadDetail>, NotFound, ValidationProblem, ProblemHttpResult>> ApproveOfferAsync(
        Guid id, DecideOfferRequest request, HttpContext http, EverestDbContext db, CompanyClock clock, Notifier notifier)
    {
        // A cashback counts from its approval, and by then the agent's share may have taken what was left (R05-02).
        var waiting = await Visible(db, http.User).AsNoTracking().Where(l => l.Id == id).Select(l => l.Offer).SingleOrDefaultAsync();
        if (waiting is { Status: OfferStatus.PendingApproval, ApplicationId: { } applicationId }
            && await Commissions.AgentShares.CashbackLeftAsync(db, applicationId, waiting.Currency, waiting.Cashback, waiting.Id) is { } left)
        {
            return Commissions.AgentShares.CashbackProblem(http.User, left, waiting.Currency);
        }

        return await DecideAsync(id, http, db, notifier, (lead, me) =>
        {
            // What is approved is what the customer was told, and that was only good until its date.
            if (OfferOf(lead).IsPast(clock.Today))
            {
                throw new DomainException($"The offer's validity ended on {lead.Offer!.ValidUntil:yyyy-MM-dd}. Make it again with a new date.");
            }

            lead.Offer!.Approve(me, clock.Now, request.Note);
        });
    }

    private static Task<Results<Ok<LeadDetail>, NotFound, ValidationProblem, ProblemHttpResult>> RejectOfferAsync(
        Guid id, DecideOfferRequest request, HttpContext http, EverestDbContext db, CompanyClock clock, Notifier notifier) =>
        DecideAsync(id, http, db, notifier, (lead, me) => OfferOf(lead).Reject(me, clock.Now, request.Note!));

    /// <summary>The decision, and a word to whoever made the offer.</summary>
    private static async Task<Results<Ok<LeadDetail>, NotFound, ValidationProblem, ProblemHttpResult>> DecideAsync(
        Guid id, HttpContext http, EverestDbContext db, Notifier notifier, Action<Lead, Guid> decide)
    {
        Lead? decided = null;
        var result = await ChangeAsync(id, http, db, (lead, me) =>
        {
            decide(lead, me);
            decided = lead;
        }, includeOffer: true);
        if (result.Result is Ok<LeadDetail> && decided is not null)
        {
            await notifier.ToUsersAsync([decided.Offer!.OfferedById], NotificationType.OfferDecided, OfferData(decided), $"/sales/{decided.Id}");
        }

        return result;
    }

    private static Offer OfferOf(Lead lead) => lead.Offer ?? throw new DomainException("There is no offer yet.");

    private static async Task<Results<Ok<ProgramPrice>, NotFound>> ProgramPriceAsync(Guid programId, EverestDbContext db) =>
        await PriceAsync(db, programId) is { } price ? TypedResults.Ok(price) : TypedResults.NotFound();

    /// <summary>The sales manager sets a program's minimum price (R02-02).</summary>
    private static async Task<Results<Ok<ProgramPrice>, NotFound, ValidationProblem>> SetFloorAsync(
        Guid programId, SalesFloorRequest request, EverestDbContext db)
    {
        var program = await db.Programs.SingleOrDefaultAsync(p => p.Id == programId);
        if (program is null)
        {
            return TypedResults.NotFound();
        }

        try
        {
            program.SetSalesFloor(request.MinimumPrice);
        }
        catch (DomainException ex)
        {
            return Problems.Validation("minimumPrice", ex);
        }

        await db.SaveChangesAsync();
        return TypedResults.Ok((await PriceAsync(db, programId))!);
    }

    private static async Task<ProgramPrice?> PriceAsync(EverestDbContext db, Guid programId)
    {
        var p = await db.Programs.AsNoTracking().Include(x => x.University).SingleOrDefaultAsync(x => x.Id == programId);
        return p is null ? null : new ProgramPrice(p.Id, p.Name, p.University.Name, p.Currency, p.EffectiveFee, p.MinimumPrice, p.SalesFloor);
    }

    // ---- helpers ----

    private static async Task<Results<Ok<LeadDetail>, NotFound, ValidationProblem, ProblemHttpResult>> ChangeAsync(
        Guid id, HttpContext http, EverestDbContext db, Action<Lead, Guid> change, bool includeOffer = false)
    {
        var query = Visible(db, http.User);
        if (includeOffer)
        {
            query = query.Include(l => l.Offer);
        }

        var lead = await query.SingleOrDefaultAsync(l => l.Id == id);
        if (lead is null)
        {
            return TypedResults.NotFound();
        }

        var today = http.RequestServices.GetRequiredService<CompanyClock>().Today;
        return await SaveAsync(db, http.User, today, lead, () => change(lead, http.User.UserId()));
    }

    private static async Task<Results<Ok<LeadDetail>, NotFound, ValidationProblem, ProblemHttpResult>> SaveAsync(
        EverestDbContext db, ClaimsPrincipal user, DateOnly today, Lead lead, Action change)
    {
        try
        {
            change();
            await db.SaveChangesAsync();
        }
        catch (DomainException ex)
        {
            return Problems.Validation("lead", ex);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Problems.Conflict("stale", "The inquiry just changed. Reload and try again.");
        }

        return TypedResults.Ok(await DetailAsync(db, lead.Id, user, today));
    }

    private static async Task<(Guid Id, ValidationProblem? Problem)> ConsultantAsync(
        EverestDbContext db, ClaimsPrincipal user, Guid? requested, Guid me)
    {
        if (requested is null || requested == me)
        {
            return (me, null);
        }

        if (!user.Can(Permissions.SeeAllLeads))
        {
            return (me, Problems.Validation("consultantId", "Only the sales manager gives an inquiry to another consultant."));
        }

        var ok = await db.Users.AnyAsync(u => u.Id == requested && u.IsActive
            && (u.Position == Positions.SalesConsultant || u.Position == Positions.SalesManager));
        return ok ? (requested.Value, null) : (me, Problems.Validation("consultantId", "Pick a sales consultant."));
    }

    private static async Task<(Student? Student, ValidationProblem? Problem)> ReferrerAsync(
        EverestDbContext db, ClaimsPrincipal user, Guid? studentId)
    {
        if (studentId is not { } id)
        {
            return (null, null);
        }

        var student = await MarketScope.For(user).Students(db.Students).SingleOrDefaultAsync(s => s.Id == id);
        return student is null ? (null, Problems.Validation("referrerStudentId", "Student not found.")) : (student, null);
    }

    private static async Task<Student?> FindByPassportAsync(EverestDbContext db, string number, string country)
    {
        if (string.IsNullOrWhiteSpace(number) || string.IsNullOrWhiteSpace(country))
        {
            return null;
        }

        var key = Passports.Key(number);
        var issuer = country.Trim().ToUpperInvariant();
        return await db.Students.SingleOrDefaultAsync(s => s.PassportKey == key && s.PassportCountry == issuer);
    }

    private static async Task<Dictionary<Guid, string>> NamesAsync(EverestDbContext db, IEnumerable<Guid?> ids)
    {
        var list = ids.OfType<Guid>().Distinct().ToList();
        return await db.Users.AsNoTracking().Where(u => list.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName);
    }

    private static Task<Dictionary<Guid, string>> NamesAsync(EverestDbContext db, IEnumerable<Guid> ids) =>
        NamesAsync(db, ids.Select(i => (Guid?)i));

    internal static async Task<LeadDetail> DetailAsync(EverestDbContext db, Guid id, ClaimsPrincipal user, DateOnly today)
    {
        var lead = await db.Leads.AsNoTracking()
            .Include(l => l.Notes).Include(l => l.Offer).Include(l => l.Student).Include(l => l.ReferrerStudent)
            .AsSplitQuery()
            .SingleAsync(l => l.Id == id);
        var offer = lead.Offer;
        // A student the inquiry led to may belong to someone else (an agent's, another consultant's): only the code shows.
        var scope = MarketScope.For(user);
        var linked = new[] { lead.StudentId, lead.ReferrerStudentId }.OfType<Guid>().ToList();
        var seen = await scope.Students(db.Students).Where(s => linked.Contains(s.Id)).Select(s => s.Id).ToListAsync();
        var names = await NamesAsync(db, lead.Notes.Select(n => (Guid?)n.ById)
            .Append(lead.ConsultantId).Append(lead.CreatedById).Append(offer?.OfferedById).Append(offer?.DecidedById));
        var program = offer?.ProgramId is { } programId
            ? await db.Programs.AsNoTracking().Where(p => p.Id == programId)
                .Select(p => new { p.Name, University = p.University.Name }).SingleOrDefaultAsync()
            : null;

        return new LeadDetail(
            lead.Id,
            lead.FullName,
            lead.Phone,
            lead.Source,
            lead.Status,
            lead.Interest,
            lead.FollowUpOn,
            new NamedRef(lead.ConsultantId, names.GetValueOrDefault(lead.ConsultantId) ?? "—"),
            lead.BroadcastRef,
            lead.ReferrerName,
            lead.ReferrerStudent is { } r && seen.Contains(r.Id) ? new NamedRef(r.Id, r.FullName) : null,
            lead.IsAttributed,
            lead.LostReason,
            lead.Student is { } s && seen.Contains(s.Id) ? new NamedRef(s.Id, s.FullName) : null,
            lead.Student?.Code,
            lead.ConvertedAt,
            lead.CreatedAt,
            names.GetValueOrDefault(lead.CreatedById),
            lead.Notes.OrderByDescending(n => n.At).Select(n => new LeadNoteRow(n.Id, n.Text, names.GetValueOrDefault(n.ById), n.At)).ToList(),
            offer is null ? null : new OfferView(
                offer.Id, offer.ProgramId, program?.Name, program?.University, offer.Currency, offer.BasePrice, offer.MinimumPrice,
                offer.FirstPrice, offer.FirstOfferedAt, offer.FinalPrice, offer.Discount, offer.Cashback, offer.ValidUntil,
                offer.Exception, offer.Status, offer.NeedsApproval, names.GetValueOrDefault(offer.OfferedById), offer.OfferedAt,
                offer.DecidedById is { } d ? names.GetValueOrDefault(d) : null, offer.DecidedAt, offer.DecisionNote, offer.ApplicationId,
                IsOpen(lead.Status) && offer.IsPast(today)),
            user.Can(Permissions.SeeAllLeads),
            user.Can(Permissions.ApproveOffers) && offer?.Status == OfferStatus.PendingApproval && offer.OfferedById != user.UserId());
    }
}
