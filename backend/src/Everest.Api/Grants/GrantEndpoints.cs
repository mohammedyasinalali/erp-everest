using System.Security.Claims;
using Everest.Api.Agents;
using Everest.Api.Audit;
using Everest.Api.Auth;
using Everest.Api.Common;
using Everest.Api.Notifications;
using Everest.Api.Treasury;
using Everest.Domain.Common;
using Everest.Domain.Grants;
using Everest.Domain.Notifications;
using Everest.Domain.Partners;
using Everest.Domain.Treasury;
using Everest.Infrastructure.Identity;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Everest.Api.Grants;

/// <summary>
/// The grant stock and its sales (owner spec R06). Finance enters grants and tracks them; the CEO alone sets a grant's
/// capital; sellers sell within their authority; a sale at or under the capital needs the CEO's or the deputy's
/// approval ahead of it. What a buyer owes is an obligation in the treasury: settled by a receipt, by an offset
/// against what the company owes the agent, or later on a documented credit sale.
/// </summary>
internal static class GrantEndpoints
{
    /// <summary>A grant this close to its last day is flagged (R06-05).</summary>
    public const int ExpiresSoonDays = 30;

    public static void MapGrantEndpoints(this IEndpointRouteBuilder api)
    {
        var grants = api.MapGroup("/grants").WithTags("Grants").RequireAuthorization(Policies.Staff);
        var view = Policies.For(Permissions.ViewGrants);
        var manage = Policies.For(Permissions.ManageGrants);
        var sell = Policies.For(Permissions.SellGrants);

        grants.MapGet("/", ListAsync).RequireAuthorization(view);
        grants.MapGet("/results", ResultsAsync).RequireAuthorization(view);
        grants.MapGet("/origins", OriginsAsync).RequireAuthorization(manage);
        grants.MapGet("/receipts", ReceiptsAsync).RequireAuthorization(sell);
        grants.MapGet("/offsets", OffsetsAsync).RequireAuthorization(sell);
        grants.MapGet("/{id:guid}", OneAsync).RequireAuthorization(view).AuditView("Grant");
        grants.MapPost("/", CreateAsync).RequireAuthorization(manage);
        grants.MapPut("/{id:guid}/terms", TermsAsync).RequireAuthorization(manage);
        grants.MapPost("/{id:guid}/value", ValueAsync).RequireAuthorization(Policies.For(Permissions.ValueGrants));
        grants.MapPost("/{id:guid}/market-price", MarketAsync).RequireAuthorization(manage);
        grants.MapPost("/{id:guid}/loss-approval", ApproveLossAsync).RequireAuthorization(Policies.For(Permissions.ApproveGrantLoss));
        grants.MapPost("/{id:guid}/loss-request", RequestLossAsync).RequireAuthorization(sell);
        grants.MapPost("/{id:guid}/sell", SellAsync).RequireAuthorization(sell);
        grants.MapPost("/{id:guid}/swap", SwapAsync).RequireAuthorization(manage);
        grants.MapPost("/{id:guid}/withdraw", WithdrawAsync).RequireAuthorization(manage);
        grants.MapPost("/{id:guid}/attempts", AttemptAsync).RequireAuthorization(manage);
        grants.MapPost("/attempts/{id:guid}/answer", AnswerAsync).RequireAuthorization(manage);
        grants.MapDelete("/attempts/{id:guid}", RemoveAttemptAsync).RequireAuthorization(manage);
        grants.MapPost("/sales/{id:guid}/track", TrackAsync).RequireAuthorization(manage);
        grants.MapPost("/sales/{id:guid}/cancel", CancelSaleAsync).RequireAuthorization(manage);
    }

    private static async Task<Ok<GrantsView>> ListAsync(
        HttpContext http, EverestDbContext db, TreasuryBooks books, CompanyClock clock, GrantStatus? status, Guid? universityId)
    {
        var query = db.Grants.AsNoTracking();
        query = status is { } s ? query.Where(g => g.Status == s) : query.Where(g => g.Status != GrantStatus.Replaced);
        if (universityId is { } u)
        {
            query = query.Where(g => g.UniversityId == u);
        }

        var rows = await RowsAsync(db, clock, http.User, query.OrderByDescending(g => g.Number));
        var stock = await StockAsync(db);
        // The form that enters a grant asks for its old reference by this day: nobody else is told it.
        var opened = http.User.Can(Permissions.ManageGrants) ? await books.OpenedOnAsync() : null;
        return TypedResults.Ok(new GrantsView(rows, stock, opened));
    }

    private static async Task<Results<Ok<GrantDetail>, NotFound>> OneAsync(Guid id, HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        var grant = await db.Grants.AsNoTracking().SingleOrDefaultAsync(g => g.Id == id);
        return grant is null ? TypedResults.NotFound() : TypedResults.Ok(await DetailAsync(db, clock, http.User, grant));
    }

    private static async Task<GrantDetail> DetailAsync(EverestDbContext db, CompanyClock clock, ClaimsPrincipal user, Grant grant)
    {
        var row = (await RowsAsync(db, clock, user, db.Grants.AsNoTracking().Where(g => g.Id == grant.Id))).Single();
        // Every sale it carried, including those it took over from the grant it replaced.
        var sales = await SaleRowsAsync(db, user,
            db.GrantSales.AsNoTracking().Where(s => s.GrantId == grant.Id || s.OriginalGrantId == grant.Id).OrderByDescending(s => s.RecordedAt));
        var attempts = await db.GrantAttempts.AsNoTracking().Where(a => a.GrantId == grant.Id)
            .OrderByDescending(a => a.RecordedAt).ThenByDescending(a => a.Id).ToListAsync();
        var applicationIds = attempts.Select(a => a.ApplicationId).Distinct().ToList();
        var applications = await MarketScope.For(user).Applications(db.Applications, db).Where(a => applicationIds.Contains(a.Id))
            .Select(a => new { a.Id, a.Code, Student = a.Student.FullName }).ToDictionaryAsync(a => a.Id);
        var agreement = await db.Set<Agreement>().Where(a => a.Id == grant.AgreementId)
            .Select(a => new GrantAgreement(a.Id, a.Version, a.EffectiveFrom, a.EndsOn)).SingleOrDefaultAsync();
        var userIds = new[] { grant.ValuedById, grant.LossApprovedById }.OfType<Guid>().Concat(attempts.Select(a => a.RecordedById)).ToList();
        var users = await db.Users.Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName);
        return new GrantDetail(row, agreement, grant.AllowedAttempts, Grant.Used(attempts),
            attempts.Select(a =>
            {
                var application = applications.GetValueOrDefault(a.ApplicationId);
                return new GrantAttemptRow(a.Id, a.On, application?.Code, application?.Student, a.Outcome, a.AnsweredOn, a.Note,
                    users.GetValueOrDefault(a.RecordedById));
            }).ToList(),
            grant.SourceReference, grant.Exceptions, grant.Note,
            grant.ValuedById is { } v ? users.GetValueOrDefault(v) : null, grant.ValuedAt,
            grant.LossApprovedById is { } l ? users.GetValueOrDefault(l) : null, grant.LossNote, grant.SwapDifference,
            grant.ReplacesId, grant.ReplacedById, grant.WithdrawnFor, grant.WithdrawnOn, grant.CommissionCollectionId, sales, grant.LegacyRef);
    }

    internal static async Task<List<GrantRow>> RowsAsync(EverestDbContext db, CompanyClock clock, ClaimsPrincipal user, IQueryable<Grant> query)
    {
        var grants = await query.ToListAsync();
        var ids = grants.Select(g => g.Id).ToList();
        var universityIds = grants.Select(g => g.UniversityId).Distinct().ToList();
        var universities = await db.Universities.Where(u => universityIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name);
        var partnerIds = grants.Select(g => g.PartnerId).OfType<Guid>().Distinct().ToList();
        var partners = await db.Partners.Where(p => partnerIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name);
        var linked = grants.SelectMany(g => new[] { g.ReplacesId, g.ReplacedById }).OfType<Guid>().Distinct().ToList();
        var numbers = await db.Grants.Where(g => linked.Contains(g.Id)).ToDictionaryAsync(g => g.Id, g => g.Number);
        var sales = (await SaleRowsAsync(db, user, db.GrantSales.AsNoTracking().Where(s => ids.Contains(s.GrantId) && s.Status == GrantSaleStatus.Active)))
            .ToDictionary(s => s.GrantId);
        var today = clock.Today;
        return grants.Select(g =>
        {
            var open = g.Status == GrantStatus.InStock;
            return new GrantRow(g.Id, g.Number, g.Source, g.Status, g.UniversityId, universities.GetValueOrDefault(g.UniversityId, ""),
                g.PartnerId, g.PartnerId is { } p ? partners.GetValueOrDefault(p) : null, g.Currency, g.NominalValue, g.CashCost, g.Valuation,
                g.MarketPrice, g.MarketPriceOn, g.ExpectedDifference, g.LossFloor, g.ReceivedOn, g.ValidUntil, g.AgeDays(today),
                open && g.ValidUntil is { } until && until >= today && until.DayNumber - today.DayNumber <= ExpiresSoonDays,
                open && g.IsExpired(today), g.Faculties, g.Language,
                g.ReplacesId is { } r ? numbers.GetValueOrDefault(r) : null, g.ReplacedById is { } b ? numbers.GetValueOrDefault(b) : null,
                sales.GetValueOrDefault(g.Id));
        }).ToList();
    }

    private static async Task<List<GrantSaleRow>> SaleRowsAsync(EverestDbContext db, ClaimsPrincipal user, IQueryable<GrantSale> query)
    {
        var sales = await query.ToListAsync();
        var sellerIds = sales.Select(s => s.SellerId).Distinct().ToList();
        var sellers = await db.Users.Where(u => sellerIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName);
        var applicationIds = sales.Select(s => s.ApplicationId).OfType<Guid>().Distinct().ToList();
        var applications = await db.Applications.Where(a => applicationIds.Contains(a.Id))
            .Select(a => new { a.Id, a.Code, a.StudentId, Student = a.Student.FullName })
            .ToDictionaryAsync(a => a.Id);
        // The stock is the company's; whose student or which agent bought from it shows to those who see them (R03-02).
        var scope = MarketScope.For(user);
        var buyers = sales.Where(s => s.Buyer == GrantBuyer.Student).Select(s => s.BuyerId).OfType<Guid>()
            .Concat(applications.Values.Select(a => a.StudentId)).Distinct().ToList();
        var seen = (await scope.Students(db.Students).Where(s => buyers.Contains(s.Id)).Select(s => s.Id).ToListAsync()).ToHashSet();
        var agentBuyers = sales.Where(s => s.Buyer == GrantBuyer.Agent).Select(s => s.BuyerId).OfType<Guid>().Distinct().ToList();
        var seenAgents = (await scope.Agents(db.Agents).Where(a => agentBuyers.Contains(a.Id)).Select(a => a.Id).ToListAsync()).ToHashSet();
        var obligationIds = sales.Select(s => s.ObligationId).OfType<Guid>().ToList();
        var owed = await db.Obligations.Where(o => obligationIds.Contains(o.Id))
            .ToDictionaryAsync(o => o.Id, o => o.CancelledAt == null ? o.Amount - o.Settled : 0);
        var received = await ReceivedAsync(db, obligationIds);
        return sales.Select(s =>
        {
            var application = s.ApplicationId is { } a && applications.GetValueOrDefault(a) is { } found && seen.Contains(found.StudentId) ? found : null;
            var hidden = s.BuyerId is { } b && s.Buyer switch
            {
                GrantBuyer.Student => !seen.Contains(b),
                GrantBuyer.Agent => !seenAgents.Contains(b),
                _ => false,
            };
            // What a buyer they don't see still owes or has paid is that buyer's account, not the stock's result.
            var debt = hidden ? null : s.ObligationId;
            var income = s.ObligationId is { } paid ? received.GetValueOrDefault(paid) : 0;
            return new GrantSaleRow(s.Id, s.GrantId, s.Kind, s.Buyer, hidden ? null : s.BuyerId, hidden ? "" : s.BuyerName, sellers.GetValueOrDefault(s.SellerId, ""),
                s.Price, s.Capital, s.DirectCosts, s.Result, s.Currency, s.SoldOn, s.DocumentRef, application?.Code, application?.Student,
                s.Issuance, s.DeliveredOn, s.LossApproved, s.Status, s.CancelledFor, s.CancelledOn, s.CancelReason, s.Refund, debt,
                debt is { } o ? owed.GetValueOrDefault(o) : null, hidden ? null : income,
                s.Status == GrantSaleStatus.Cancelled ? income - (s.Refund ?? 0) : null);
        }).ToList();
    }

    /// <summary>
    /// What each sale's debt brought in: the receipts set against it, and what the buyer paid another party for the
    /// company by a two-party settlement. The buyer's own balance set against it is not money in.
    /// </summary>
    private static async Task<Dictionary<Guid, decimal>> ReceivedAsync(EverestDbContext db, List<Guid> obligationIds)
    {
        var live = await db.Allocations
            .Where(a => a.ReversedAt == null && a.Kind != AllocationKind.Offset
                && (obligationIds.Contains(a.TargetId) || (a.SourceId != null && obligationIds.Contains(a.SourceId.Value))))
            .Select(a => new { a.TargetId, a.SourceId, a.Amount })
            .ToListAsync();
        // A settlement entered from the other party's page has the sale's debt as its source.
        return live.GroupBy(a => obligationIds.Contains(a.TargetId) ? a.TargetId : a.SourceId!.Value)
            .ToDictionary(g => g.Key, g => g.Sum(a => a.Amount));
    }

    /// <summary>The unsold stock per currency, at capital and at market price: an estimate, never realised profit (R06-05).</summary>
    private static async Task<List<GrantStockTotal>> StockAsync(EverestDbContext db)
    {
        var stock = await db.Grants.AsNoTracking().Where(g => g.Status == GrantStatus.InStock).ToListAsync();
        return stock.GroupBy(g => g.Currency).OrderBy(g => g.Key).Select(g => new GrantStockTotal(
            g.Key,
            g.Count(),
            g.Sum(x => x.Valuation ?? 0),
            g.Sum(x => x.NominalValue),
            g.Any(x => x.MarketPrice is not null) ? g.Sum(x => x.MarketPrice ?? 0) : null,
            g.Sum(x => x.ExpectedDifference ?? 0))).ToList();
    }

    /// <summary>Who a grant at this university could have come from, for those who enter grants without seeing the agreements' terms.</summary>
    private static async Task<Ok<List<GrantOrigin>>> OriginsAsync(Guid? universityId, EverestDbContext db)
    {
        var partners = await db.Partners.AsNoTracking().Include(p => p.Agreements).OrderBy(p => p.Name).ToListAsync();
        return TypedResults.Ok(partners.Select(p => new GrantOrigin(p.Id, p.Name, p.Agreements
            .Where(a => a.Status != AgreementStatus.Draft && universityId is { } u && p.Covers(a, u))
            .OrderByDescending(a => a.Version)
            .Select(a => new GrantAgreement(a.Id, a.Version, a.EffectiveFrom, a.EndsOn)).ToList())).ToList());
    }

    /// <summary>What is wrong with where a grant is said to come from: the agreement is this partner's, was in force, and covers the university.</summary>
    private static async Task<ValidationProblem?> OriginProblemAsync(EverestDbContext db, Guid? partnerId, Guid? agreementId, Guid universityId)
    {
        if (partnerId is { } p && !await db.Partners.AnyAsync(x => x.Id == p))
        {
            return Problems.Validation("partnerId", "Choose who it came from.");
        }

        if (agreementId is not { } id)
        {
            return null;
        }

        var agreement = await db.Set<Agreement>().AsNoTracking().Include(a => a.Partner).SingleOrDefaultAsync(a => a.Id == id);
        return agreement is null || agreement.PartnerId != partnerId || agreement.Status == AgreementStatus.Draft
            || !agreement.Partner.Covers(agreement, universityId)
            ? Problems.Validation("agreementId", "That agreement isn't with this partner for this university.")
            : null;
    }

    private static async Task<int> NextNumberAsync(EverestDbContext db) => (await db.Grants.MaxAsync(g => (int?)g.Number) ?? 0) + 1;

    private static async Task<Results<Created<GrantDetail>, ValidationProblem, ProblemHttpResult>> CreateAsync(
        SaveGrantRequest request, HttpContext http, EverestDbContext db, TreasuryBooks books, CompanyClock clock)
    {
        var day = request.ReceivedOn ?? clock.Today;
        if (day > clock.Today)
        {
            return Problems.Validation("receivedOn", "The date can't be in the future.");
        }

        if (request.Source == GrantSource.CommissionInKind)
        {
            return Problems.Validation("source", "A grant paid as commission is entered when the commission is collected.");
        }

        if (!await db.Universities.AnyAsync(u => u.Id == request.UniversityId))
        {
            return Problems.Validation("universityId", "Choose the university.");
        }

        if (await OriginProblemAsync(db, request.PartnerId, request.AgreementId, request.UniversityId) is { } origin)
        {
            return origin;
        }

        // R06-01: a grant is bought for cash only against a sale already agreed, never for stock.
        if (request.Source == GrantSource.Purchased && request.Sale is null)
        {
            return Problems.Validation("sale", "A grant is bought only against a sale already agreed. Enter the sale with it.");
        }

        if (request.Source != GrantSource.Purchased && request.Sale is not null)
        {
            return Problems.Validation("sale", "Sell it once its capital is set.");
        }

        if (request.Sale is not null && !http.User.Can(Permissions.SellGrants))
        {
            return Problems.Forbidden("sell_not_allowed", "Selling a grant needs the right to sell.");
        }

        // R08-01: what was in stock before the books opened comes in from the old records, with the reference it has
        // there, and once. Any other grant may carry a reference too; none is used twice.
        var legacy = string.IsNullOrWhiteSpace(request.LegacyRef) ? null : request.LegacyRef.Trim();
        if (legacy is null && Grant.IsOpeningStock(request.Source, day, await books.OpenedOnAsync()))
        {
            return Problems.Validation("legacyRef",
                "Enter its reference in the old records: a grant from before the books opened is opening stock, and comes in once.");
        }

        if (legacy is not null && await db.Grants.AnyAsync(g => g.LegacyRef == legacy))
        {
            return AlreadyEntered();
        }

        // What a bought grant cost becomes a debt opened on the day it was received: an earlier day, like any earlier
        // entry in the books, is the deputy's or the CEO's to make, and never inside a closed period (R07-01).
        if (request.Sale is not null && await TreasuryEndpoints.DateProblemAsync(http, books, clock, day) is { } dateProblem)
        {
            return dateProblem;
        }

        var me = http.User.UserId();
        await using var tx = await db.Database.BeginTransactionAsync();
        Grant grant;
        try
        {
            grant = new Grant(await NextNumberAsync(db), request.Source, request.UniversityId, request.Currency, request.NominalValue, day, me,
                request.PartnerId, request.AgreementId, request.SourceReference, request.CashCost, request.ValidUntil, request.Faculties,
                request.Exceptions, request.Language, request.Note, clock.Now, request.AllowedAttempts, legacy);
        }
        catch (DomainException ex)
        {
            return Problems.Validation("grant", ex);
        }

        db.Grants.Add(grant);
        if (request.Sale is { } sale)
        {
            switch (await SaleAsync(grant, sale, http, db, books, clock))
            {
                case ValidationProblem invalid:
                    return invalid;
                case ProblemHttpResult problem:
                    return problem;
            }

            // What it cost is owed to whoever it's bought from (R06-01), paid from the treasury like any debt.
            var partner = await db.Partners.Where(p => p.Id == grant.PartnerId).Select(p => p.Name).SingleAsync();
            db.Obligations.Add(new Obligation(ObligationKind.Debt, ObligationDirection.OwedByUs, PartyKind.Partner, grant.PartnerId, partner,
                grant.CashCost, grant.Currency, grant.ReceivedOn, null, $"Grant G-{grant.Number} bought", me));
        }

        if (await SaveAsync(db) is { } conflict)
        {
            return conflict;
        }

        await tx.CommitAsync();
        return TypedResults.Created($"/api/grants/{grant.Id}", await DetailAsync(db, clock, http.User, grant));
    }

    private static async Task<Results<Ok<GrantDetail>, NotFound, ValidationProblem, ProblemHttpResult>> TermsAsync(
        Guid id, GrantTermsRequest request, HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        var universityId = await db.Grants.Where(g => g.Id == id).Select(g => (Guid?)g.UniversityId).SingleOrDefaultAsync();
        if (universityId is { } u && await OriginProblemAsync(db, request.PartnerId, request.AgreementId, u) is { } origin)
        {
            return origin;
        }

        return await ChangeAsync(http, db, clock, id, "grant", g => g.UpdateTerms(request.PartnerId, request.AgreementId, request.Faculties,
            request.Exceptions, request.Language, request.ValidUntil, request.AllowedAttempts, request.SourceReference, request.Note));
    }

    private static Task<Results<Ok<GrantDetail>, NotFound, ValidationProblem, ProblemHttpResult>> ValueAsync(
        Guid id, GrantValueRequest request, HttpContext http, EverestDbContext db, CompanyClock clock) =>
        ChangeAsync(http, db, clock, id, "grant", g => g.Value(request.Valuation, http.User.UserId(), clock.Now));

    private static Task<Results<Ok<GrantDetail>, NotFound, ValidationProblem, ProblemHttpResult>> MarketAsync(
        Guid id, GrantMarketRequest request, HttpContext http, EverestDbContext db, CompanyClock clock) =>
        ChangeAsync(http, db, clock, id, "grant", g => g.SetMarketPrice(request.Price, request.On ?? clock.Today));

    private static async Task<Results<Ok<GrantDetail>, NotFound, ValidationProblem, ProblemHttpResult>> ApproveLossAsync(
        Guid id, GrantLossApprovalRequest request, HttpContext http, EverestDbContext db, CompanyClock clock, Notifier notifier)
    {
        var result = await ChangeAsync(http, db, clock, id, "grant", g => g.ApproveLoss(request.Floor, request.Note, http.User.UserId(), clock.Now));
        if (result.Result is Ok<GrantDetail> ok)
        {
            var grant = ok.Value!.Grant;
            await notifier.ToHoldersAsync(Permissions.SellGrants, NotificationType.GrantLossApproved,
                Data(grant.Number, request.Floor, grant.Currency, http), Link(grant.Id), except: http.User.UserId());
        }

        return result;
    }

    /// <summary>A seller asks the CEO and the deputy to allow a sale at or under the capital (R06-02).</summary>
    private static async Task<Results<NoContent, NotFound, ValidationProblem>> RequestLossAsync(
        Guid id, GrantLossRequest request, HttpContext http, EverestDbContext db, Notifier notifier)
    {
        var grant = await db.Grants.AsNoTracking().SingleOrDefaultAsync(g => g.Id == id);
        if (grant is null)
        {
            return TypedResults.NotFound();
        }

        if (grant.Status != GrantStatus.InStock || grant.Valuation is not { } capital)
        {
            return Problems.Validation("grant", "Only a valued grant in stock can be sold.");
        }

        if (request.Price <= 0 || request.Price > capital)
        {
            return Problems.Validation("price", "Ask only for a price at or under the capital.");
        }

        var data = Data(grant.Number, request.Price, grant.Currency, http);
        data["capital"] = Notifier.Amount(capital);
        data["note"] = request.Note?.Trim() ?? "";
        await notifier.ToHoldersAsync(Permissions.ApproveGrantLoss, NotificationType.GrantLossRequested, data,
            Link(grant.Id), except: http.User.UserId());
        return TypedResults.NoContent();
    }

    private static async Task<Results<Ok<GrantDetail>, NotFound, ValidationProblem, ProblemHttpResult>> SellAsync(
        Guid id, SellGrantRequest request, HttpContext http, EverestDbContext db, TreasuryBooks books, CompanyClock clock)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM grants WHERE id = {id} FOR UPDATE");
        var grant = await db.Grants.SingleOrDefaultAsync(g => g.Id == id);
        if (grant is null)
        {
            return TypedResults.NotFound();
        }

        switch (await SaleAsync(grant, request, http, db, books, clock))
        {
            case ValidationProblem invalid:
                return invalid;
            case ProblemHttpResult problem:
                return problem;
        }

        if (await SaveAsync(db) is { } conflict)
        {
            return conflict;
        }

        await tx.CommitAsync();
        return TypedResults.Ok(await DetailAsync(db, clock, http.User, grant));
    }

    /// <summary>
    /// Sells <paramref name="grant"/> and opens what the buyer owes for it. Paid: a posted receipt settles it now.
    /// Offset: it's set against what the company owes the agent, so the agent's balance goes down and no cash comes in.
    /// Deferred: the agent owes it against the document. Nothing is saved here.
    /// </summary>
    private static async Task<IResult?> SaleAsync(
        Grant grant, SellGrantRequest request, HttpContext http, EverestDbContext db, TreasuryBooks books, CompanyClock clock)
    {
        var day = request.SoldOn ?? clock.Today;
        if (await TreasuryEndpoints.DateProblemAsync(http, books, clock, day) is { } dateProblem)
        {
            return (IResult)(dateProblem);
        }

        var scope = MarketScope.For(http.User);
        var buyerId = request.BuyerId;
        Guid? applicationId = null;
        if (!string.IsNullOrWhiteSpace(request.Application))
        {
            var code = request.Application.Trim().ToUpperInvariant();
            var application = await scope.Applications(db.Applications, db).Where(a => a.Code == code && a.UniversityId == grant.UniversityId)
                .Select(a => new { a.Id, a.StudentId }).SingleOrDefaultAsync();
            if (application is null)
            {
                return (IResult)(Problems.Validation("application", "No application with that code at the grant's university."));
            }

            applicationId = application.Id;
            // A student buyer is the application's student.
            buyerId = request.Buyer == GrantBuyer.Student ? application.StudentId : buyerId;
        }


        string? name = request.BuyerName;
        if (request.Buyer != GrantBuyer.Other)
        {
            var kind = request.Buyer == GrantBuyer.Agent ? PartyKind.Agent : PartyKind.Student;
            name = buyerId is { } id && (kind == PartyKind.Agent ? await MarketScope.OfAgent(db, scope, id) : await MarketScope.OfStudent(db, scope, id))
                ? await ObligationEndpoints.PartyNameAsync(db, kind, id) : null;
            if (name is null)
            {
                return (IResult)(Problems.Validation("buyerId", "Choose the buyer."));
            }
        }

        if ((request.Kind == GrantSaleKind.Paid) != (request.MovementId is not null))
        {
            return (IResult)(Problems.Validation("movementId",
                request.Kind == GrantSaleKind.Paid ? "A paid sale needs the receipt that paid it: no reservation without payment." : "Only a paid sale takes a receipt."));
        }

        if ((request.Kind == GrantSaleKind.Offset) != (request.OffsetObligationId is not null))
        {
            return (IResult)(Problems.Validation("offsetObligationId",
                request.Kind == GrantSaleKind.Offset ? "Choose what the company owes the agent to set it against." : "Only an offset takes a balance."));
        }

        var partyKind = request.Buyer switch
        {
            GrantBuyer.Agent => PartyKind.Agent,
            GrantBuyer.Student => PartyKind.Student,
            _ => PartyKind.Other,
        };
        var me = http.User.UserId();
        GrantSale sale;
        Obligation owed;
        try
        {
            sale = grant.Sell(request.Kind, request.Buyer, request.Buyer == GrantBuyer.Other ? null : buyerId, name, request.Price, day,
                me, clock.Now, request.DocumentRef, request.DirectCosts, applicationId, request.Note);
            owed = new Obligation(ObligationKind.Debt, ObligationDirection.OwedToUs, partyKind, sale.BuyerId, sale.BuyerName, sale.Price,
                sale.Currency, day, request.Kind == GrantSaleKind.Deferred ? request.DueOn : null, $"Grant G-{grant.Number} sold", me);
        }
        catch (GrantLossApprovalRequired ex)
        {
            return (IResult)(Problems.Conflict("loss_approval_required", ex.Message, new Dictionary<string, object?>
            {
                ["valuation"] = ex.Valuation,
                ["price"] = ex.Price,
                ["floor"] = grant.LossFloor,
            }));
        }
        catch (DomainException ex)
        {
            return (IResult)(Problems.Validation("sale", ex));
        }

        sale.Owe(owed.Id);
        try
        {
            if (request.MovementId is { } movementId)
            {
                await db.Database.ExecuteSqlAsync($"SELECT 1 FROM cash_movements WHERE id = {movementId} FOR UPDATE");
                var movement = await db.CashMovements.AsNoTracking().SingleOrDefaultAsync(m => m.Id == movementId && m.ReversedById == null);
                if (movement is null)
                {
                    return (IResult)(Problems.Validation("movementId", "That receipt doesn't exist or was reversed."));
                }

                var used = (await books.UsedAsync([movementId])).GetValueOrDefault(movementId);
                db.Allocations.Add(Allocation.FromCash(movement, used, owed, sale.Price, day, me, clock.Now, $"Grant G-{grant.Number}"));
            }
            else if (request.OffsetObligationId is { } offsetId)
            {
                await db.Database.ExecuteSqlAsync($"SELECT 1 FROM obligations WHERE id = {offsetId} FOR UPDATE");
                var source = await db.Obligations.SingleOrDefaultAsync(o =>
                    o.Id == offsetId && o.PartyKind == PartyKind.Agent && o.PartyId == sale.BuyerId);
                if (source is null)
                {
                    return (IResult)(Problems.Validation("offsetObligationId", "That isn't something the company owes this agent."));
                }

                if (await Commissions.AgentDebts.HeldAsync(db, offsetId))
                {
                    return (IResult)(Commissions.AgentDebts.HeldProblem());
                }

                db.Allocations.Add(Allocation.Between(source, owed, sale.Price, day, me, clock.Now, $"Grant G-{grant.Number}", null));
                await Commissions.AgentDebts.FollowAsync(db, day, source);
            }
        }
        catch (AllocationExceedsBalance ex)
        {
            return (IResult)(Problems.Conflict("exceeds_balance",
                $"Only {ex.Available:0.##} {sale.Currency} is left to set against the sale.",
                new Dictionary<string, object?> { ["available"] = ex.Available }));
        }
        catch (DomainException ex)
        {
            // What was picked to pay it with doesn't fit: another currency, or later than the sale.
            return (IResult)(Problems.Validation(request.MovementId is null ? "offsetObligationId" : "movementId", ex.Message));
        }

        db.Obligations.Add(owed);
        db.GrantSales.Add(sale);
        return null;
    }

    private static async Task<Results<Ok<GrantDetail>, NotFound, ValidationProblem, ProblemHttpResult>> SwapAsync(
        Guid id, SwapGrantRequest request, HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        var day = request.On ?? clock.Today;
        if (day > clock.Today)
        {
            return Problems.Validation("on", "The date can't be in the future.");
        }

        if (!await db.Universities.AnyAsync(u => u.Id == request.UniversityId))
        {
            return Problems.Validation("universityId", "Choose the university.");
        }

        await using var tx = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM grants WHERE id = {id} FOR UPDATE");
        var grant = await db.Grants.SingleOrDefaultAsync(g => g.Id == id);
        if (grant is null)
        {
            return TypedResults.NotFound();
        }

        var sale = await db.GrantSales.SingleOrDefaultAsync(s => s.GrantId == id && s.Status == GrantSaleStatus.Active);
        Grant replacement;
        try
        {
            replacement = grant.SwapFor(await NextNumberAsync(db), request.UniversityId, request.NominalValue, day, http.User.UserId(), sale,
                request.ValidUntil, request.Faculties, request.Exceptions, request.Language, request.Note, request.AllowedAttempts);
        }
        catch (DomainException ex)
        {
            return Problems.Validation("grant", ex);
        }

        await DropAttemptAsync(db, id, day);
        db.Grants.Add(replacement);
        if (await SaveAsync(db) is { } conflict)
        {
            return conflict;
        }

        await tx.CommitAsync();
        return TypedResults.Ok(await DetailAsync(db, clock, http.User, replacement));
    }

    private static Task<Results<Ok<GrantDetail>, NotFound, ValidationProblem, ProblemHttpResult>> WithdrawAsync(
        Guid id, WithdrawGrantRequest request, HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        var day = request.On ?? clock.Today;
        return day > clock.Today
            ? Task.FromResult<Results<Ok<GrantDetail>, NotFound, ValidationProblem, ProblemHttpResult>>(
                Problems.Validation("on", "The date can't be in the future."))
            : ChangeAsync(http, db, clock, id, "grant", g => g.Withdraw(request.Reason, day, request.Note));
    }

    private static async Task<Results<Ok<GrantDetail>, NotFound, ValidationProblem, ProblemHttpResult>> TrackAsync(
        Guid id, TrackSaleRequest request, HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        var sale = await db.GrantSales.SingleOrDefaultAsync(s => s.Id == id);
        if (sale is null)
        {
            return TypedResults.NotFound();
        }

        var grant = await db.Grants.AsNoTracking().SingleAsync(g => g.Id == sale.GrantId);
        Guid? applicationId = null;
        if (!string.IsNullOrWhiteSpace(request.Application))
        {
            var code = request.Application.Trim().ToUpperInvariant();
            applicationId = await MarketScope.For(http.User).Applications(db.Applications, db).Where(a => a.Code == code && a.UniversityId == grant.UniversityId)
                .Select(a => (Guid?)a.Id).SingleOrDefaultAsync();
            if (applicationId is null)
            {
                return Problems.Validation("application", "No application with that code at the grant's university.");
            }
        }

        if (request.DeliveredOn > clock.Today)
        {
            return Problems.Validation("deliveredOn", "The date can't be in the future.");
        }

        try
        {
            sale.Track(applicationId, request.Issuance, request.DeliveredOn);
        }
        catch (DomainException ex)
        {
            return Problems.Validation("sale", ex);
        }

        return await SaveAsync(db) is { } conflict ? conflict : TypedResults.Ok(await DetailAsync(db, clock, http.User, grant));
    }

    /// <summary>Tries a sold grant for a student at the university (R06-03). The first student named on the sale is offered.</summary>
    private static async Task<Results<Ok<GrantDetail>, NotFound, ValidationProblem, ProblemHttpResult>> AttemptAsync(
        Guid id, GrantAttemptRequest request, HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        var day = request.On ?? clock.Today;
        if (day > clock.Today)
        {
            return Problems.Validation("on", "The date can't be in the future.");
        }

        await using var tx = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM grants WHERE id = {id} FOR UPDATE");
        var grant = await db.Grants.SingleOrDefaultAsync(g => g.Id == id);
        if (grant is null)
        {
            return TypedResults.NotFound();
        }

        var code = request.Application?.Trim().ToUpperInvariant();
        var applicationId = await MarketScope.For(http.User).Applications(db.Applications, db).Where(a => a.Code == code && a.UniversityId == grant.UniversityId)
            .Select(a => (Guid?)a.Id).SingleOrDefaultAsync();
        if (applicationId is not { } application)
        {
            return Problems.Validation("application", "No application with that code at the grant's university.");
        }

        var sale = await db.GrantSales.SingleOrDefaultAsync(s => s.GrantId == id && s.Status == GrantSaleStatus.Active);
        if (sale is null)
        {
            return Problems.Validation("attempt", "Only a sold grant is used for a student.");
        }

        try
        {
            var before = await db.GrantAttempts.AsNoTracking().Where(a => a.GrantId == id).ToListAsync();
            db.GrantAttempts.Add(grant.Attempt(sale, before, application, day, request.Note, http.User.UserId(), clock.Now));
        }
        catch (DomainException ex)
        {
            return Problems.Validation("attempt", ex);
        }

        if (await SaveAsync(db) is { } conflict)
        {
            return conflict;
        }

        await tx.CommitAsync();
        return TypedResults.Ok(await DetailAsync(db, clock, http.User, grant));
    }

    /// <summary>The university's answer to an attempt: accepted, the grant is issued to that student.</summary>
    private static async Task<Results<Ok<GrantDetail>, NotFound, ValidationProblem, ProblemHttpResult>> AnswerAsync(
        Guid id, GrantAnswerRequest request, HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        var day = request.On ?? clock.Today;
        if (day > clock.Today)
        {
            return Problems.Validation("on", "The date can't be in the future.");
        }

        var attempt = await db.GrantAttempts.SingleOrDefaultAsync(a => a.Id == id);
        if (attempt is null)
        {
            return TypedResults.NotFound();
        }

        try
        {
            attempt.Answer(request.Accepted, await db.GrantSales.SingleAsync(s => s.Id == attempt.SaleId), day, request.Note);
        }
        catch (DomainException ex)
        {
            return Problems.Validation("attempt", ex);
        }

        if (await SaveAsync(db) is { } conflict)
        {
            return conflict;
        }

        return TypedResults.Ok(await DetailAsync(db, clock, http.User, await db.Grants.AsNoTracking().SingleAsync(g => g.Id == attempt.GrantId)));
    }

    /// <summary>Takes back an attempt entered by mistake, before its answer. The activity log keeps it.</summary>
    private static async Task<Results<Ok<GrantDetail>, NotFound, ProblemHttpResult>> RemoveAttemptAsync(
        Guid id, HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        var attempt = await db.GrantAttempts.SingleOrDefaultAsync(a => a.Id == id);
        if (attempt is null)
        {
            return TypedResults.NotFound();
        }

        if (attempt.Outcome != GrantAttemptOutcome.Waiting)
        {
            return Problems.Conflict("stale", "This attempt already has its answer.");
        }

        db.GrantAttempts.Remove(attempt);
        if (await SaveAsync(db) is { } conflict)
        {
            return conflict;
        }

        return TypedResults.Ok(await DetailAsync(db, clock, http.User, await db.Grants.AsNoTracking().SingleAsync(g => g.Id == attempt.GrantId)));
    }

    private static async Task DropAttemptAsync(EverestDbContext db, Guid grantId, DateOnly on) =>
        (await db.GrantAttempts.SingleOrDefaultAsync(a => a.GrantId == grantId && a.Outcome == GrantAttemptOutcome.Waiting))?.Drop(on);

    /// <summary>
    /// Cancels a sale (R06 rules 05, 06) and leaves nothing of it behind: the grant goes back to stock, whatever of the
    /// buyer's own balance was set against the price is undone on both sides, from whichever page it was entered, and
    /// what the buyer still owes is withdrawn. What the sale brought in stays on record, as cash received or as another
    /// party paid for the company: what goes back of it, by the contract, opens as a debt the company owes the buyer,
    /// paid from the treasury like any debt, and the rest is kept in the grant result.
    /// </summary>
    private static async Task<Results<Ok<GrantDetail>, NotFound, ValidationProblem, ProblemHttpResult>> CancelSaleAsync(
        Guid id, CancelSaleRequest request, HttpContext http, EverestDbContext db, TreasuryBooks books, CompanyClock clock)
    {
        var day = request.On ?? clock.Today;
        if (await TreasuryEndpoints.DateProblemAsync(http, books, clock, day) is { } dateProblem)
        {
            return dateProblem;
        }

        await using var tx = await db.Database.BeginTransactionAsync();
        var sale = await db.GrantSales.SingleOrDefaultAsync(s => s.Id == id);
        if (sale is null)
        {
            return TypedResults.NotFound();
        }

        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM grants WHERE id = {sale.GrantId} FOR UPDATE");
        var grant = await db.Grants.SingleAsync(g => g.Id == sale.GrantId);
        var me = http.User.UserId();
        try
        {
            var settling = sale.ObligationId is { } debtId ? await SettlingAsync(db, debtId) : [];
            // What the sale brought in can't be undone from here: a receipt set against its debt, or another party paid
            // by the buyer for the company on a signed authorization. Only the buyer's own balance set against it is.
            var received = settling.Where(a => a.Kind != AllocationKind.Offset).Sum(a => a.Amount);
            sale.Cancel(grant, request.Reason, received, request.Refund, request.Note, day);
            await DropAttemptAsync(db, grant.Id, day);
            if (sale.ObligationId is { } obligationId)
            {
                var owed = await db.Obligations.SingleAsync(o => o.Id == obligationId);
                foreach (var offset in settling.Where(a => a.Kind == AllocationKind.Offset))
                {
                    // Entered from the other debt's page, the sale's debt is the source and that debt the target.
                    var otherId = offset.TargetId == obligationId ? offset.SourceId!.Value : offset.TargetId;
                    var other = await db.Obligations.SingleAsync(o => o.Id == otherId);
                    var (target, source) = offset.TargetId == obligationId ? (owed, other) : (other, owed);
                    offset.Reverse(target, source, me, clock.Now, "Grant sale cancelled");
                    await Commissions.AgentDebts.FollowAsync(db, day, other);
                }

                if (owed.CancelledAt is null && owed.Settled == 0)
                {
                    owed.Cancel(me, clock.Now, $"Grant G-{grant.Number} sale cancelled");
                }
                else if (owed.CancelledAt is null && owed.Balance > 0)
                {
                    // Part of the price came in and stays on record. The rest is credited back and set against the
                    // debt, so the buyer owes nothing more for a grant that is back in stock.
                    var credit = new Obligation(ObligationKind.Debt, ObligationDirection.OwedByUs, owed.PartyKind, owed.PartyId, owed.PartyName,
                        owed.Balance, owed.Currency, day, null, $"Grant G-{grant.Number} sale cancelled: the unpaid part withdrawn", me);
                    db.Obligations.Add(credit);
                    db.Allocations.Add(Allocation.Between(credit, owed, owed.Balance, day, me, clock.Now, "Grant sale cancelled", null));
                }

                if (sale.Refund is > 0)
                {
                    // Owed to the buyer from this day and paid from the treasury like any debt. It is money taken in
                    // and given back, not spending, so no cost centre carries it.
                    db.Obligations.Add(new Obligation(ObligationKind.Debt, ObligationDirection.OwedByUs, owed.PartyKind, owed.PartyId, owed.PartyName,
                        sale.Refund.Value, owed.Currency, day, null, $"Grant G-{grant.Number} sale cancelled: owed back to the buyer", me));
                }
            }
        }
        catch (DomainException ex)
        {
            return Problems.Validation("sale", ex);
        }

        if (await SaveAsync(db) is { } conflict)
        {
            return conflict;
        }

        await tx.CommitAsync();
        return TypedResults.Ok(await DetailAsync(db, clock, http.User, grant));
    }

    /// <summary>
    /// What settles a sale's debt now, on either side of it, with that debt and every debt set against it locked, so
    /// nothing is allocated or undone under the cancel.
    /// </summary>
    private static async Task<List<Allocation>> SettlingAsync(EverestDbContext db, Guid obligationId)
    {
        var live = db.Allocations.Where(a => a.ReversedAt == null && (a.TargetId == obligationId || a.SourceId == obligationId));
        var locked = new HashSet<Guid>();
        while (true)
        {
            // Once the sale's debt is locked nothing new is set against it: a second pass only catches what came in between.
            var ids = (await live.Select(a => new { a.TargetId, a.SourceId }).ToListAsync())
                .SelectMany(a => new[] { a.TargetId, a.SourceId ?? a.TargetId })
                .Append(obligationId).Where(locked.Add).Order().ToArray();
            if (ids.Length == 0)
            {
                return await live.ToListAsync();
            }

            await db.Database.ExecuteSqlAsync($"SELECT 1 FROM obligations WHERE id = ANY({ids}) ORDER BY id FOR UPDATE");
        }
    }

    /// <summary>Posted receipts in a currency with money not yet set against anything, newest first.</summary>
    private static async Task<Ok<List<GrantReceiptOption>>> ReceiptsAsync(Currency currency, EverestDbContext db, TreasuryBooks books)
    {
        var receipts = await db.CashMovements.AsNoTracking()
            .Where(m => m.Kind == CashMovementKind.Receipt && m.Status == CashMovementStatus.Posted && m.ReversedById == null && m.Currency == currency)
            .OrderByDescending(m => m.OperationOn).ThenByDescending(m => m.RecordedAt)
            .Take(100)
            .ToListAsync();
        var used = await books.UsedAsync(receipts.Select(r => r.Id).ToList());
        return TypedResults.Ok(receipts
            .Select(r => new GrantReceiptOption(r.Id, r.OperationOn, r.Amount, r.Amount - used.GetValueOrDefault(r.Id), r.Currency, r.Counterparty, r.Description))
            .Where(r => r.Free > 0)
            .ToList());
    }

    /// <summary>
    /// What the company owes an agent in a currency, open, which a sale can be set against. It is the agent's account:
    /// for a seller who sees the agent in full, as when selling to them (R03-02).
    /// </summary>
    private static async Task<Results<Ok<List<GrantOffsetOption>>, NotFound>> OffsetsAsync(
        Guid agentId, Currency currency, HttpContext http, EverestDbContext db)
    {
        if (!await MarketScope.OfAgent(db, MarketScope.For(http.User), agentId))
        {
            return TypedResults.NotFound();
        }

        var open = await db.Obligations.AsNoTracking()
            .Where(o => o.PartyKind == PartyKind.Agent && o.PartyId == agentId && o.Direction == ObligationDirection.OwedByUs
                && o.Currency == currency && o.CancelledAt == null && o.Amount > o.Settled)
            .OrderBy(o => o.OpenedOn)
            .Select(o => new GrantOffsetOption(o.Id, o.OpenedOn, o.Amount - o.Settled, o.Currency, o.Reason))
            .ToListAsync();
        return TypedResults.Ok(open);
    }

    /// <summary>
    /// The disposal result (R06-04) over sales made between <paramref name="from"/> and <paramref name="to"/>: price
    /// less capital and costs, by source, university and month, less the capital of grants withdrawn in that time.
    /// A sale cancelled since is out of it, its grant being back in stock; what was kept of what it brought in, by the
    /// contract, is added on the day it was cancelled. The stock is apart, at capital and market price, and never
    /// counted as realised (R06-05).
    /// </summary>
    private static async Task<Ok<GrantResultsView>> ResultsAsync(HttpContext http, EverestDbContext db, CompanyClock clock, DateOnly? from, DateOnly? to)
    {
        var end = to ?? clock.Today;
        var start = from ?? new DateOnly(end.Year, 1, 1);
        var sales = await db.GrantSales.AsNoTracking()
            .Where(s => s.Status == GrantSaleStatus.Active && s.SoldOn >= start && s.SoldOn <= end)
            .ToListAsync();
        var withdrawn = await db.Grants.AsNoTracking()
            .Where(g => g.Status == GrantStatus.Withdrawn && g.WithdrawnOn >= start && g.WithdrawnOn <= end)
            .ToListAsync();
        var cancelled = await db.GrantSales.AsNoTracking()
            .Where(s => s.Status == GrantSaleStatus.Cancelled && s.CancelledOn >= start && s.CancelledOn <= end && s.ObligationId != null)
            .ToListAsync();
        var received = await ReceivedAsync(db, cancelled.Select(s => s.ObligationId!.Value).ToList());
        var retained = cancelled.Select(s => (Sale: s, Kept: received.GetValueOrDefault(s.ObligationId!.Value) - (s.Refund ?? 0)))
            .Where(r => r.Kept != 0).ToList();
        var saleGrantIds = sales.Concat(retained.Select(r => r.Sale)).Select(s => s.GrantId).Distinct().ToList();
        var saleGrants = await db.Grants.AsNoTracking().Where(g => saleGrantIds.Contains(g.Id)).ToDictionaryAsync(g => g.Id);
        var universityIds = saleGrants.Values.Concat(withdrawn).Select(g => g.UniversityId).Distinct().ToList();
        var universities = await db.Universities.Where(u => universityIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name);

        List<GrantResultLine> By(Func<Grant, DateOnly, string> key)
        {
            var lines = sales.Select(s => (Key: key(saleGrants[s.GrantId], s.SoldOn), s.Currency, Sale: (GrantSale?)s, Lost: (Grant?)null, Kept: (decimal?)null))
                .Concat(withdrawn.Select(g => (Key: key(g, g.WithdrawnOn!.Value), g.Currency, Sale: (GrantSale?)null, Lost: (Grant?)g, Kept: (decimal?)null)))
                .Concat(retained.Select(r => (Key: key(saleGrants[r.Sale.GrantId], r.Sale.CancelledOn!.Value), r.Sale.Currency, Sale: (GrantSale?)null,
                    Lost: (Grant?)null, Kept: (decimal?)r.Kept)));
            return lines.GroupBy(l => (l.Key, l.Currency)).OrderBy(g => g.Key.Key).ThenBy(g => g.Key.Currency).Select(g =>
            {
                var sold = g.Where(l => l.Sale is not null).Select(l => l.Sale!).ToList();
                var lost = g.Where(l => l.Lost is not null).Select(l => l.Lost!).ToList();
                var kept = g.Where(l => l.Kept is not null).Select(l => l.Kept!.Value).ToList();
                var result = sold.Sum(s => s.Result);
                var loss = lost.Sum(x => x.Valuation ?? 0);
                return new GrantResultLine(g.Key.Key, g.Key.Currency, sold.Count, sold.Sum(s => s.Price), sold.Sum(s => s.Capital),
                    sold.Sum(s => s.DirectCosts), result, lost.Count, loss, kept.Count, kept.Sum(), result - loss + kept.Sum());
            }).ToList();
        }

        var today = clock.Today;
        var stock = await db.Grants.AsNoTracking().Where(g => g.Status == GrantStatus.InStock).ToListAsync();
        var ages = stock.GroupBy(g => (g.Currency, Bucket: Bucket(g.AgeDays(today))))
            .OrderBy(g => g.Key.Currency).ThenBy(g => g.Key.Bucket)
            .Select(g => new GrantAgeLine(g.Key.Currency, g.Key.Bucket, g.Count(), g.Sum(x => x.Valuation ?? 0)))
            .ToList();
        var soon = await RowsAsync(db, clock, http.User, db.Grants.AsNoTracking()
            .Where(g => g.Status == GrantStatus.InStock && g.ValidUntil != null && g.ValidUntil <= today.AddDays(ExpiresSoonDays))
            .OrderBy(g => g.ValidUntil));

        return TypedResults.Ok(new GrantResultsView(start, end,
            By((g, _) => g.Source.ToString()),
            By((g, _) => universities.GetValueOrDefault(g.UniversityId, "")),
            By((_, d) => $"{d.Year:0000}-{d.Month:00}"),
            By((_, _) => "total"),
            await StockAsync(db), ages, soon));
    }

    /// <summary>Age buckets in days, sortable by name.</summary>
    private static string Bucket(int days) => days switch
    {
        <= 30 => "0-30",
        <= 90 => "31-90",
        <= 180 => "91-180",
        _ => "181+",
    };

    private static async Task<Results<Ok<GrantDetail>, NotFound, ValidationProblem, ProblemHttpResult>> ChangeAsync(
        HttpContext http, EverestDbContext db, CompanyClock clock, Guid id, string field, Action<Grant> change)
    {
        var grant = await db.Grants.SingleOrDefaultAsync(g => g.Id == id);
        if (grant is null)
        {
            return TypedResults.NotFound();
        }

        try
        {
            change(grant);
        }
        catch (DomainException ex)
        {
            return Problems.Validation(field, ex);
        }

        return await SaveAsync(db) is { } conflict ? conflict : TypedResults.Ok(await DetailAsync(db, clock, http.User, grant));
    }

    private static ProblemHttpResult AlreadyEntered() =>
        Problems.Conflict("legacy_ref_used", "A grant with this reference in the old records was already brought in.");

    private static async Task<ProblemHttpResult?> SaveAsync(EverestDbContext db)
    {
        try
        {
            await db.SaveChangesAsync();
            return null;
        }
        catch (DbUpdateConcurrencyException)
        {
            return Problems.Conflict("stale", "This grant changed meanwhile. Reload and try again.");
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { ConstraintName: "ix_grants_legacy_ref" })
        {
            // Two people brought the same grant in at the same moment.
            return AlreadyEntered();
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return Problems.Conflict("stale", "This grant changed meanwhile. Reload and try again.");
        }
    }

    private static Dictionary<string, string> Data(int number, decimal amount, Currency currency, HttpContext http) => new()
    {
        ["grant"] = $"G-{number}",
        ["amount"] = Notifier.Amount(amount),
        ["currency"] = currency.ToString(),
        ["by"] = http.User.FindFirst(EverestClaims.FullName)?.Value ?? "",
    };

    private static string Link(Guid id) => $"/grants/{id}";
}
