using Everest.Api.Auth;
using Everest.Api.Common;
using Everest.Api.Files;
using Everest.Api.Students;
using Everest.Api.Treasury;
using Everest.Domain.Applications;
using Everest.Domain.Common;
using Everest.Domain.Partners;
using Everest.Domain.Students;
using Everest.Domain.Treasury;
using Everest.Infrastructure.Files;
using Everest.Infrastructure.Identity;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Everest.Api.Commissions;

/// <summary>
/// Everest's commission from partners (R05-01, R05-03, R05-04): finance enters amounts, conditions, invoices and
/// collections; the deputy or the CEO confirms the amount and decides review claims.
/// </summary>
internal static class CommissionEndpoints
{
    private const int PageSize = 50;

    private static readonly PartnerCommissionStatus[] Settled = [PartnerCommissionStatus.Collected, PartnerCommissionStatus.Closed];

    public static void MapCommissionEndpoints(this IEndpointRouteBuilder api)
    {
        var review = Policies.For(Permissions.ReviewCommissions);
        var commissions = api.MapGroup("/commissions").WithTags("Commissions")
            .RequireAuthorization(Policies.For(Permissions.ManageCommissions));
        commissions.MapGet("/", ListAsync);
        commissions.MapGet("/cash", CashAsync);
        commissions.MapGet("/{id:guid}", GetAsync);
        commissions.MapPut("/{id:guid}", SaveAmountsAsync);
        commissions.MapPut("/{id:guid}/conditions", SetConditionsAsync);
        commissions.MapPost("/{id:guid}/confirm", ConfirmAsync).RequireAuthorization(review);
        commissions.MapPost("/{id:guid}/invoice", InvoiceAsync);
        commissions.MapPost("/{id:guid}/collections", CollectAsync).DisableAntiforgery();
        commissions.MapPost("/{id:guid}/claims", OpenClaimAsync);
        commissions.MapPost("/claims/{id:guid}/decide", DecideAsync).RequireAuthorization(review);
    }

    /// <summary>
    /// What waits for the deputy (R05-01): conditions met, or confirmed on the amount paid before the student paid more.
    /// The second is <see cref="PartnerCommission.NeedsReconfirmation"/>.
    /// </summary>
    internal static readonly System.Linq.Expressions.Expression<Func<PartnerCommission, bool>> WaitsForReview = c =>
        c.Status == PartnerCommissionStatus.Met
        || (c.ConfirmedAmount != null && c.Agreement.Base == CommissionBase.AmountPaid && c.ExceptionReason == null
            && c.Calculated != null && c.Calculated != c.Gross
            && c.Status != PartnerCommissionStatus.UnderReview && c.Status != PartnerCommissionStatus.Closed);

    private static async Task<Ok<CommissionsPage>> ListAsync(
        EverestDbContext db, PartnerCommissionStatus? status = null, bool all = false, string? search = null, int page = 1)
    {
        page = Math.Clamp(page, 1, 10_000);
        var query = db.PartnerCommissions.AsNoTracking();
        if (status == PartnerCommissionStatus.Met)
        {
            query = query.Where(WaitsForReview);
        }
        else if (status is { } s)
        {
            query = query.Where(c => c.Status == s);
        }
        else if (!all)
        {
            query = query.Where(c => !Settled.Contains(c.Status));
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = StudentViews.LikePattern(search);
            query = query.Where(c => EF.Functions.ILike(c.Application.Code, pattern)
                                     || EF.Functions.ILike(c.Application.Student.FullName, pattern));
        }

        var items = await query
            .Include(c => c.Application).ThenInclude(a => a.Student)
            .Include(c => c.Application).ThenInclude(a => a.University)
            .Include(c => c.Agreement).ThenInclude(a => a.Partner)
            .Include(c => c.Collections)
            .Include(c => c.Claims)
            .AsSplitQuery()
            .OrderBy(c => c.ExpectedOn == null).ThenBy(c => c.ExpectedOn).ThenByDescending(c => c.CreatedAt)
            .Skip((page - 1) * PageSize)
            .Take(PageSize + 1)
            .ToListAsync();

        var totals = await db.PartnerCommissions
            .GroupBy(c => new { c.Status, c.Currency })
            .Select(g => new CommissionTotal(g.Key.Status, g.Key.Currency, g.Count(),
                g.Sum(c => c.ConfirmedAmount ?? c.Gross - c.Tax + c.Bonus)))
            .ToListAsync();

        return TypedResults.Ok(new CommissionsPage(
            items.Take(PageSize).Select(c => new CommissionRow(
                c.Id,
                c.ApplicationId,
                c.Application.Code,
                new NamedRef(c.Application.StudentId, c.Application.Student.FullName),
                c.Application.University.Name,
                c.Agreement.Partner.Name,
                c.Agreement.Version,
                c.Status,
                new MoneyDto(c.Entitlement, c.Currency),
                new MoneyDto(c.CollectedTotal, c.Currency),
                new MoneyDto(c.Outstanding, c.Currency),
                c.ExpectedOn,
                c.ReducedOn)).ToList(),
            items.Count > PageSize,
            totals.OrderBy(t => t.Status).ThenBy(t => t.Currency).ToList()));
    }

    private static async Task<Results<Ok<CommissionDetail>, NotFound>> GetAsync(Guid id, HttpContext http, EverestDbContext db)
    {
        var commission = await LoadAsync(db, id);
        return commission is null ? TypedResults.NotFound() : TypedResults.Ok(await DetailAsync(db, commission, http));
    }

    private static Task<Results<Ok<CommissionDetail>, NotFound, ValidationProblem, ProblemHttpResult>> SaveAmountsAsync(
        Guid id, SaveAmountsRequest request, HttpContext http, EverestDbContext db, CompanyClock clock) =>
        ChangeAsync(db, http, id, "gross", c => c.SetAmounts(
            request.Gross, request.Tax, request.Bonus, request.ExpectedOn, request.Reason, http.User.UserId(), clock.Now, clock.Today));

    private static Task<Results<Ok<CommissionDetail>, NotFound, ValidationProblem, ProblemHttpResult>> SetConditionsAsync(
        Guid id, SetConditionsRequest request, HttpContext http, EverestDbContext db) =>
        ChangeAsync(db, http, id, "met", c => c.SetConditions(request.Met ?? []));

    private static Task<Results<Ok<CommissionDetail>, NotFound, ValidationProblem, ProblemHttpResult>> ConfirmAsync(
        Guid id, ConfirmRequest request, HttpContext http, EverestDbContext db, CompanyClock clock) =>
        ChangeAsync(db, http, id, "amount", c => c.Confirm(request.Amount, request.Note, http.User.UserId(), clock.Now, clock.Today));

    private static Task<Results<Ok<CommissionDetail>, NotFound, ValidationProblem, ProblemHttpResult>> InvoiceAsync(
        Guid id, InvoiceRequest request, HttpContext http, EverestDbContext db, CompanyClock clock) =>
        ChangeAsync(db, http, id, "number", c => c.Invoice(request.Number, request.InvoicedOn ?? clock.Today));

    /// <summary>Where a cash collection can go: the open locations in its currency, and receipts already entered and not used.</summary>
    private static async Task<Ok<CollectionCash>> CashAsync(Currency currency, EverestDbContext db, TreasuryBooks books) =>
        TypedResults.Ok(new CollectionCash(
            await db.CashLocations.AsNoTracking().Where(l => l.ClosedOn == null && l.Currency == currency)
                .OrderBy(l => l.Name).Select(l => new NamedRef(l.Id, l.Name)).ToListAsync(),
            await CashDesk.FreeAsync(db, books, CashMovementKind.Receipt, currency)));

    /// <summary>
    /// Records what the partner paid (R05-03). Cash enters the treasury in the same step, as a new receipt or one already
    /// entered, so liquidity goes up by the cash alone and the money is never entered twice.
    /// </summary>
    private static async Task<IResult> CollectAsync(
        Guid id,
        [FromForm] CollectionType kind,
        [FromForm] decimal amount,
        [FromForm] DateOnly? receivedOn,
        [FromForm] string? note,
        [FromForm] decimal? grantNominalValue,
        [FromForm] DateOnly? grantValidUntil,
        [FromForm] Guid? locationId,
        [FromForm] Guid? movementId,
        [FromForm] decimal? usdRate,
        [FromForm] string? exceptionReason,
        IFormFile? file,
        HttpContext http,
        EverestDbContext db,
        TreasuryBooks books,
        IFileStorage storage,
        CompanyClock clock)
    {
        var request = new CollectRequest(
            kind, amount, receivedOn, note, grantNominalValue, grantValidUntil, locationId, movementId, usdRate, exceptionReason);
        if (note?.Length > 1000)
        {
            return Problems.Validation("note", "The note is too long.");
        }

        var on = request.ReceivedOn ?? clock.Today;
        if (on > clock.Today)
        {
            return Problems.Validation("receivedOn", "The date can't be in the future.");
        }

        var isCash = request.Kind == CollectionType.Cash;
        if (isCash ? (request.LocationId is null) == (request.MovementId is null) : (request.LocationId ?? request.MovementId) is not null)
        {
            return Problems.Validation("locationId", isCash
                ? "Say where the cash went: a safe or an account, or a receipt already entered."
                : "Only cash goes into the treasury.");
        }

        await using var tx = await db.Database.BeginTransactionAsync();
        Guid? receiptId = null;
        if (isCash)
        {
            if (!http.User.Can(Permissions.RecordCash))
            {
                return Problems.Forbidden("finance_only", "Cash is entered by finance.");
            }

            var about = await db.PartnerCommissions.Where(c => c.Id == id)
                .Select(c => new { c.Currency, Partner = c.Agreement.Partner.Name, c.Application.Code }).SingleOrDefaultAsync();
            if (about is null)
            {
                return TypedResults.NotFound();
            }

            if (request.Amount <= 0)
            {
                return Problems.Validation("amount", "Enter the amount received.");
            }

            if (request.MovementId is { } existing)
            {
                var (picked, _, problem) = await CashDesk.PickAsync(db, books, CashMovementKind.Receipt, existing, "movementId", about.Currency, request.Amount);
                if (problem is not null)
                {
                    return problem;
                }

                receiptId = picked!.Id;
                on = picked.OperationOn;
            }
            else
            {
                Domain.Files.StoredFile? evidence = null;
                if (file is not null)
                {
                    var stored = await FileUploads.SaveAsync(file, "treasury", storage);
                    if (stored.Error is { } error)
                    {
                        return Problems.Validation("file", error);
                    }

                    evidence = stored.File!;
                    db.StoredFiles.Add(evidence);
                }

                var (posted, problem) = await CashDesk.PostAsync(db, books, http, clock, CashMovementKind.Receipt, request.LocationId!.Value,
                    "locationId", about.Currency, request.Amount, request.UsdRate, on, about.Partner, $"Commission {about.Code}", evidence?.Id,
                    request.ExceptionReason);
                if (problem is not null)
                {
                    return problem;
                }

                receiptId = posted!.Id;
            }
        }

        // Paid in grants: the grant enters the stock at what was collected, so selling it later shows only its own result (R06).
        var grantNumber = request.Kind == CollectionType.Scholarships ? (await db.Grants.MaxAsync(g => (int?)g.Number) ?? 0) + 1 : 0;
        var result = await ChangeAsync(db, http, id, "amount", c =>
        {
            var collection = c.Collect(request.Kind, request.Amount, on, request.Note, http.User.UserId(), clock.Now, receiptId);
            db.Add(collection);
            if (request.Kind == CollectionType.Scholarships)
            {
                db.Add(Domain.Grants.Grant.FromCommission(grantNumber, collection.Id, c.Agreement.PartnerId, c.AgreementId,
                    c.Application.UniversityId, c.Currency, request.Amount, request.GrantNominalValue ?? request.Amount, on,
                    http.User.UserId(), clock.Now, request.GrantValidUntil, request.Note));
            }
        });
        if (result.Result is Ok<CommissionDetail>)
        {
            await tx.CommitAsync();
        }

        return result;
    }

    private static Task<Results<Ok<CommissionDetail>, NotFound, ValidationProblem, ProblemHttpResult>> OpenClaimAsync(
        Guid id, OpenClaimRequest request, HttpContext http, EverestDbContext db, CompanyClock clock) =>
        ChangeAsync(db, http, id, "details", c =>
        {
            var claim = c.OpenReview(request.Reason, request.Details, http.User.UserId(), clock.Now);
            db.Add(claim);
        });

    private static async Task<Results<Ok<CommissionDetail>, NotFound, ValidationProblem, ProblemHttpResult>> DecideAsync(
        Guid id, DecideClaimRequest request, HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        var commissionId = await db.CommissionClaims.Where(c => c.Id == id).Select(c => (Guid?)c.CommissionId).SingleOrDefaultAsync();
        if (commissionId is null)
        {
            return TypedResults.NotFound();
        }

        return await ChangeAsync(db, http, commissionId.Value, "note", c => c.Decide(
            c.Claims.Single(claim => claim.Id == id), request.Decision, request.ApprovedLoss, request.RecoverFromAgent,
            request.Note, http.User.UserId(), clock.Now));
    }

    private static async Task<Results<Ok<CommissionDetail>, NotFound, ValidationProblem, ProblemHttpResult>> ChangeAsync(
        EverestDbContext db, HttpContext http, Guid id, string field, Action<PartnerCommission> change)
    {
        var commission = await LoadAsync(db, id);
        if (commission is null)
        {
            return TypedResults.NotFound();
        }

        try
        {
            change(commission);
        }
        catch (CommissionReasonRequired ex)
        {
            return Problems.Validation(field is "amount" ? "note" : "reason", ex.Message);
        }
        catch (DomainException ex)
        {
            return Problems.Validation(field, ex.Message);
        }

        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            return Problems.Conflict("stale", "This commission changed meanwhile. Reload and try again.");
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return Problems.Conflict("stale", "This commission changed meanwhile. Reload and try again.");
        }

        return TypedResults.Ok(await DetailAsync(db, commission, http));
    }

    private static Task<PartnerCommission?> LoadAsync(EverestDbContext db, Guid id) =>
        db.PartnerCommissions
            .Include(c => c.Application).ThenInclude(a => a.Student)
            .Include(c => c.Application).ThenInclude(a => a.University)
            .Include(c => c.Agreement).ThenInclude(a => a.Partner)
            .Include(c => c.Collections)
            .Include(c => c.Claims)
            .AsSplitQuery()
            .SingleOrDefaultAsync(c => c.Id == id);

    private static async Task<CommissionDetail> DetailAsync(EverestDbContext db, PartnerCommission c, HttpContext http)
    {
        var userIds = new[] { c.EnteredById, c.ConfirmedById }
            .Concat(c.Collections.Select(x => (Guid?)x.RecordedById))
            .Concat(c.Claims.SelectMany(x => new[] { x.OpenedById, x.DecidedById }))
            .OfType<Guid>().Distinct().ToList();
        var names = await db.Users.Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName);
        string? Name(Guid? id) => id is { } g && names.TryGetValue(g, out var n) ? n : null;

        return new CommissionDetail(
            c.Id,
            c.ApplicationId,
            c.Application.Code,
            c.Application.Stage,
            new NamedRef(c.Application.StudentId, c.Application.Student.FullName),
            c.Application.University.Name,
            MoneyDto.From(c.Application.Fee),
            c.Agreement.PartnerId,
            c.Agreement.Partner.Name,
            c.AgreementId,
            c.Agreement.Version,
            c.Status,
            c.Currency,
            c.Calculated,
            c.Gross,
            c.Tax,
            c.Bonus,
            c.Total,
            c.ExceptionReason,
            Name(c.EnteredById),
            c.EnteredAt,
            c.ExpectedOn,
            c.Required,
            c.MetConditions,
            c.ConfirmedAmount,
            c.ConfirmNote,
            Name(c.ConfirmedById),
            c.ConfirmedAt,
            c.InvoiceNumber,
            c.InvoicedOn,
            c.Entitlement,
            c.CollectedTotal,
            c.Collections.Where(x => x.ReversedAt is null).GroupBy(x => x.Kind).OrderBy(g => g.Key).Select(g => new CollectedByKind(g.Key, g.Sum(x => x.Amount))).ToList(),
            c.Losses,
            c.Outstanding,
            c.ReducedFrom,
            c.ReducedOn,
            c.Collections.OrderBy(x => x.ReceivedOn).ThenBy(x => x.RecordedAt)
                .Select(x => new CollectionRow(x.Id, x.Kind, x.Amount, x.ReceivedOn, x.Note, Name(x.RecordedById), x.RecordedAt, x.MovementId, x.ReversedAt)).ToList(),
            c.Claims.OrderByDescending(x => x.OpenedAt)
                .Select(x => new ClaimRow(x.Id, x.Reason, x.Details, x.StatusBefore, Name(x.OpenedById), x.OpenedAt, x.Decision,
                    x.ApprovedLoss, x.RecoverFromAgent, x.DecisionNote, Name(x.DecidedById), x.DecidedAt)).ToList(),
            http.User.Can(Permissions.ReviewCommissions),
            c.Agreement.Base,
            c.NeedsReconfirmation);
    }
}

/// <summary>Keeps Everest's commission in step with its application.</summary>
internal static class CommissionHooks
{
    /// <summary>The route was chosen or changed: open the commission, or price it again from the new agreement.</summary>
    public static async Task RouteChosenAsync(EverestDbContext db, StudentApplication application, Agreement agreement, DateOnly today)
    {
        var commission = await db.PartnerCommissions.Include(c => c.Claims).Include(c => c.Collections)
            .SingleOrDefaultAsync(c => c.ApplicationId == application.Id);
        if (commission is null)
        {
            db.PartnerCommissions.Add(PartnerCommission.Open(application, agreement, await PaidAsync(db, application.EnrollmentId)));
        }
        else
        {
            commission.Reroute(agreement, application.Fee, await PaidAsync(db, application.EnrollmentId), today);
        }
    }

    /// <summary>
    /// What the student paid the university so far: the confirmed receipts on the registration's installments, those
    /// just confirmed and not saved yet included. Null when nothing was paid, or in more than one currency, which is
    /// worked out by hand (R04-02).
    /// </summary>
    public static async Task<Money?> PaidAsync(EverestDbContext db, Guid? enrollmentId)
    {
        if (enrollmentId is null)
        {
            return null;
        }

        var installments = await db.Installments.Where(i => i.EnrollmentId == enrollmentId).Select(i => i.Id).ToListAsync();
        await db.PaymentReceipts.Where(r => installments.Contains(r.InstallmentId)).LoadAsync();
        var paid = db.PaymentReceipts.Local
            .Where(r => installments.Contains(r.InstallmentId) && r.Status == ReceiptStatus.Confirmed)
            .Select(r => r.AmountPaid)
            .ToList();
        return paid.Select(m => m.Currency).Distinct().Count() == 1 ? new Money(paid.Sum(m => m.Amount), paid[0].Currency) : null;
    }

    /// <summary>
    /// The student paid the university: a commission on the amount paid follows (R04-02: 3000 paid at 30% gives 900).
    /// One the deputy already confirmed keeps its amount and goes back on the review list.
    /// </summary>
    public static async Task PaymentConfirmedAsync(EverestDbContext db, Guid enrollmentId, DateOnly today)
    {
        var commission = await db.PartnerCommissions
            .Include(c => c.Application).ThenInclude(a => a.Student)
            .Include(c => c.Agreement).Include(c => c.Claims).Include(c => c.Collections)
            .SingleOrDefaultAsync(c => c.Application.EnrollmentId == enrollmentId && c.Agreement.Base == CommissionBase.AmountPaid);
        commission?.Reprice(commission.Application.Fee, await PaidAsync(db, enrollmentId), today);
    }

    /// <summary>The fee changed: an unconfirmed commission follows it.</summary>
    public static async Task FeeChangedAsync(EverestDbContext db, StudentApplication application, DateOnly today)
    {
        var commission = await db.PartnerCommissions.Include(c => c.Agreement).Include(c => c.Claims).Include(c => c.Collections)
            .SingleOrDefaultAsync(c => c.ApplicationId == application.Id);
        commission?.Reprice(application.Fee, await PaidAsync(db, application.EnrollmentId), today);
    }

    /// <summary>
    /// The application was rejected or cancelled. If the student had paid, or the commission was confirmed, a review
    /// claim is opened for the deputy (R05-04: never settled automatically). Otherwise it was only a forecast and goes.
    /// </summary>
    public static async Task ApplicationClosedAsync(EverestDbContext db, StudentApplication application, bool wasPaid, string? why, DateTimeOffset now)
    {
        var commission = await db.PartnerCommissions.Include(c => c.Claims).Include(c => c.Collections)
            .SingleOrDefaultAsync(c => c.ApplicationId == application.Id);
        if (commission is null || commission.OpenClaim is not null || commission.Status is PartnerCommissionStatus.Closed)
        {
            return;
        }

        if (!wasPaid && !commission.IsConfirmed && commission.Collections.Count == 0 && commission.Claims.Count == 0)
        {
            db.PartnerCommissions.Remove(commission);
            return;
        }

        if (commission.Status is PartnerCommissionStatus.Collected)
        {
            return;
        }

        var details = $"{application.Stage}: {why}".Trim().TrimEnd(':');
        db.Add(commission.OpenReview(ClaimReason.ApplicationClosed, details.Length > 2000 ? details[..2000] : details, null, now));
    }
}
