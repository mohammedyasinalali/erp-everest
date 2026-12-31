using Everest.Api.Audit;
using Everest.Api.Auth;
using Everest.Api.Common;
using Everest.Api.Files;
using Everest.Api.Notifications;
using Everest.Api.Students;
using Everest.Api.Treasury;
using Everest.Domain.Applications;
using Everest.Domain.Common;
using Everest.Domain.Notifications;
using Everest.Domain.Partners;
using Everest.Domain.Sales;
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
        commissions.MapGet("/{id:guid}", GetAsync).AuditView("PartnerCommission");
        commissions.MapPut("/{id:guid}", SaveAmountsAsync);
        commissions.MapPost("/{id:guid}/evidence", ProveAsync).DisableAntiforgery();
        commissions.MapDelete("/{id:guid}/evidence/{condition}", WithdrawAsync);
        commissions.MapPost("/{id:guid}/confirm", ConfirmAsync).RequireAuthorization(review);
        commissions.MapPost("/{id:guid}/invoice", InvoiceAsync);
        commissions.MapPost("/{id:guid}/collections", CollectAsync).DisableAntiforgery();
        commissions.MapGet("/claims", ClaimsAsync).RequireAuthorization(review);
        commissions.MapPost("/{id:guid}/claims", OpenClaimAsync).DisableAntiforgery();
        commissions.MapPost("/claims/{id:guid}/files", AttachAsync).DisableAntiforgery();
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
        ChangeAsync(db, http, id, c => c.SetAmounts(
            request.Gross, request.Tax, request.Bonus, request.ExpectedOn, request.Reason, http.User.UserId(), clock.Now, clock.Today));

    /// <summary>
    /// Records what proves a condition and its date (R04-03): a file sent now, one already on the application, or a written
    /// reference. It moves no money.
    /// </summary>
    private static async Task<Results<Ok<CommissionDetail>, NotFound, ValidationProblem, ProblemHttpResult>> ProveAsync(
        Guid id,
        [FromForm] EligibilityCondition condition,
        [FromForm] DateOnly provenOn,
        [FromForm] string? reference,
        [FromForm] Guid? fileId,
        IFormFile? file,
        HttpContext http,
        EverestDbContext db,
        IFileStorage storage,
        CompanyClock clock)
    {
        if (file is null && fileId is { } picked
            && !await db.PartnerCommissions.AnyAsync(c => c.Id == id
                && (c.Evidence.Any(e => e.FileId == picked) || c.Application.Files.Any(f => f.FileId == picked))))
        {
            return Problems.Validation("fileId", "That paper isn't on this application.");
        }

        return await WithFileAsync(db, storage, file, (c, stored) =>
        {
            var evidence = c.Prove(condition, provenOn, reference, stored?.Id ?? fileId, http.User.UserId(), clock.Now, clock.Today);
            if (db.Entry(evidence).State == EntityState.Detached)
            {
                db.Add(evidence);
            }
        }, change => ChangeAsync(db, http, id, change));
    }

    private static Task<Results<Ok<CommissionDetail>, NotFound, ValidationProblem, ProblemHttpResult>> WithdrawAsync(
        Guid id, EligibilityCondition condition, HttpContext http, EverestDbContext db) =>
        ChangeAsync(db, http, id, c => c.Withdraw(condition));

    /// <summary>Stores the file, if one came, and makes the change with it; when the change is refused, the file goes too.</summary>
    private static async Task<Results<Ok<CommissionDetail>, NotFound, ValidationProblem, ProblemHttpResult>> WithFileAsync(
        EverestDbContext db, IFileStorage storage, IFormFile? file, Action<PartnerCommission, Domain.Files.StoredFile?> change,
        Func<Action<PartnerCommission>, Task<Results<Ok<CommissionDetail>, NotFound, ValidationProblem, ProblemHttpResult>>> make)
    {
        Domain.Files.StoredFile? stored = null;
        if (file is not null)
        {
            var saved = await FileUploads.SaveAsync(file, "commissions", storage);
            if (saved.Error is { } error)
            {
                return Problems.Validation("file", error);
            }

            stored = saved.File!;
            db.StoredFiles.Add(stored);
        }

        var made = false;
        try
        {
            var result = await make(c => change(c, stored));
            made = result.Result is Ok<CommissionDetail>;
            return result;
        }
        finally
        {
            if (!made && stored is not null)
            {
                await storage.DeleteAsync(stored.StorageKey);
            }
        }
    }

    private static Task<Results<Ok<CommissionDetail>, NotFound, ValidationProblem, ProblemHttpResult>> ConfirmAsync(
        Guid id, ConfirmRequest request, HttpContext http, EverestDbContext db, CompanyClock clock) =>
        ChangeAsync(db, http, id, c => c.Confirm(request.Amount, request.Note, http.User.UserId(), clock.Now, clock.Today));

    private static Task<Results<Ok<CommissionDetail>, NotFound, ValidationProblem, ProblemHttpResult>> InvoiceAsync(
        Guid id, InvoiceRequest request, HttpContext http, EverestDbContext db, CompanyClock clock) =>
        ChangeAsync(db, http, id, c => c.Invoice(request.Number, request.InvoicedOn ?? clock.Today));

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
        var result = await ChangeAsync(db, http, id, c =>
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

    private static async Task<Results<Ok<CommissionDetail>, NotFound, ValidationProblem, ProblemHttpResult>> OpenClaimAsync(
        Guid id,
        [FromForm] ClaimReason reason,
        [FromForm] string? details,
        IFormFile? file,
        HttpContext http,
        EverestDbContext db,
        IFileStorage storage,
        CompanyClock clock,
        Notifier notifier)
    {
        PartnerCommission? about = null;
        var result = await WithFileAsync(db, storage, file, (c, stored) =>
        {
            about = c;
            var claim = c.OpenReview(reason, details ?? "", http.User.UserId(), clock.Now);
            db.Add(claim);
            if (stored is not null)
            {
                db.Add(claim.Attach(stored, http.User.UserId(), clock.Now));
            }
        }, change => ChangeAsync(db, http, id, change));
        if (result.Result is Ok<CommissionDetail>)
        {
            await ClaimNotices.OpenedAsync(notifier, about!, http.User.UserId());
        }

        return result;
    }

    /// <summary>Adds a paper to a claim: the partner's letter, their statement. After the decision too.</summary>
    private static async Task<Results<Ok<CommissionDetail>, NotFound, ValidationProblem, ProblemHttpResult>> AttachAsync(
        Guid id, IFormFile? file, HttpContext http, EverestDbContext db, IFileStorage storage, CompanyClock clock)
    {
        if (file is null)
        {
            return Problems.Validation("file", "A file is required.");
        }

        var commissionId = await db.CommissionClaims.Where(c => c.Id == id).Select(c => (Guid?)c.CommissionId).SingleOrDefaultAsync();
        return commissionId is not { } of
            ? TypedResults.NotFound()
            : await WithFileAsync(db, storage, file,
                (c, stored) => db.Add(c.Claims.Single(x => x.Id == id).Attach(stored!, http.User.UserId(), clock.Now)),
                change => ChangeAsync(db, http, of, change));
    }

    /// <summary>
    /// Decides a claim. What the agent gives back of the loss becomes what they owe in the treasury: finance settles it
    /// there, by a receipt or against what the agent is owed. Nothing is taken off by itself.
    /// </summary>
    private static async Task<Results<Ok<CommissionDetail>, NotFound, ValidationProblem, ProblemHttpResult>> DecideAsync(
        Guid id, DecideClaimRequest request, HttpContext http, EverestDbContext db, CompanyClock clock, Notifier notifier)
    {
        var about = await db.PartnerCommissions.Where(c => c.Claims.Any(x => x.Id == id))
            .Select(c => new
            {
                c.Id,
                c.Application.Code,
                Agent = db.Agents.Where(a => a.Id == c.Application.AgentId).Select(a => new NamedRef(a.Id, a.FullName)).FirstOrDefault(),
            })
            .SingleOrDefaultAsync();
        if (about is null)
        {
            return TypedResults.NotFound();
        }

        CommissionClaim? claim = null;
        var result = await ChangeAsync(db, http, about.Id, c =>
        {
            claim = c.Claims.Single(x => x.Id == id);
            c.Decide(claim, request.Decision, request.ApprovedLoss, request.RecoverFromAgent, request.Note, http.User.UserId(), clock.Now, clock.Today);
            if (claim.RecoverFromAgent is { } back)
            {
                var owed = new Obligation(ObligationKind.Debt, ObligationDirection.OwedToUs, PartyKind.Agent, about.Agent!.Id, about.Agent.Name,
                    back, c.Currency, clock.Today, null, $"Commission loss {about.Code}", http.User.UserId());
                db.Obligations.Add(owed);
                claim.RecoverThrough(owed.Id);
            }
        });
        if (result.Result is Ok<CommissionDetail> && claim!.OpenedById is { } opener && opener != http.User.UserId())
        {
            await notifier.ToUsersAsync([opener], NotificationType.CommissionClaimDecided,
                new Dictionary<string, string> { ["code"] = about.Code, ["claimDecision"] = claim.Decision.ToString()! }, $"/commissions/{about.Id}");
        }

        return result;
    }

    /// <summary>The log of every claim (R05-04), open ones first: for those who decide them.</summary>
    private static async Task<Ok<ClaimLog>> ClaimsAsync(EverestDbContext db, bool? open = null, string? search = null, int page = 1)
    {
        page = Math.Clamp(page, 1, 10_000);
        var query = db.PartnerCommissions.AsNoTracking()
            .SelectMany(c => c.Claims, (c, claim) => new { Commission = c, Claim = claim });
        if (open is { } wanted)
        {
            query = query.Where(x => (x.Claim.Decision == null) == wanted);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = StudentViews.LikePattern(search);
            query = query.Where(x => EF.Functions.ILike(x.Commission.Application.Code, pattern)
                                     || EF.Functions.ILike(x.Commission.Application.Student.FullName, pattern)
                                     || EF.Functions.ILike(x.Commission.Agreement.Partner.Name, pattern));
        }

        var found = await query
            .OrderBy(x => x.Claim.Decision != null).ThenByDescending(x => x.Claim.OpenedAt).ThenBy(x => x.Claim.Id)
            .Skip((page - 1) * PageSize)
            .Take(PageSize + 1)
            .Select(x => new
            {
                x.Claim.Id,
                x.Claim.CommissionId,
                x.Commission.Application.Code,
                x.Commission.Application.StudentId,
                Student = x.Commission.Application.Student.FullName,
                Partner = x.Commission.Agreement.Partner.Name,
                x.Commission.Currency,
            })
            .ToListAsync();
        var shown = found.Take(PageSize).ToList();
        var ids = shown.Select(x => x.Id).ToList();
        var claims = await db.CommissionClaims.AsNoTracking().Include(c => c.Files).ThenInclude(f => f.File)
            .Where(c => ids.Contains(c.Id)).ToListAsync();
        var rows = (await ClaimRowsAsync(db, claims, await NamesAsync(db, claims))).ToDictionary(c => c.Id);

        var totals = await (
            from c in db.PartnerCommissions
            from claim in c.Claims
            where claim.ApprovedLoss != null
            join o in db.Obligations on claim.RecoveryId equals o.Id into owed
            from o in owed.DefaultIfEmpty()
            select new { c.Currency, claim.ApprovedLoss, claim.RecoverFromAgent, Recovered = (decimal?)o.Settled, Cancelled = o.CancelledAt != null }).ToListAsync();
        return TypedResults.Ok(new ClaimLog(
            shown.Select(x => new ClaimLogRow(x.CommissionId, x.Code, new NamedRef(x.StudentId, x.Student), x.Partner, x.Currency, rows[x.Id])).ToList(),
            found.Count > PageSize,
            await db.CommissionClaims.CountAsync(c => c.Decision == null),
            totals.GroupBy(x => x.Currency).OrderBy(g => g.Key)
                .Select(g => new ClaimTotal(g.Key, g.Sum(x => x.ApprovedLoss ?? 0),
                    g.Sum(x => x.Cancelled ? x.Recovered ?? 0 : x.RecoverFromAgent ?? 0), g.Sum(x => x.Recovered ?? 0)))
                .ToList()));
    }

    private static async Task<List<ClaimRow>> ClaimRowsAsync(
        EverestDbContext db, IReadOnlyCollection<CommissionClaim> claims, Dictionary<Guid, string> names)
    {
        var owedIds = claims.Select(c => c.RecoveryId).OfType<Guid>().ToList();
        var owed = await db.Obligations.AsNoTracking().Where(o => owedIds.Contains(o.Id))
            .ToDictionaryAsync(o => o.Id, o => new { o.Settled, Cancelled = o.CancelledAt != null });
        string? Name(Guid? id) => id is { } g ? names.GetValueOrDefault(g) : null;
        return claims.OrderByDescending(x => x.OpenedAt).Select(x =>
        {
            var debt = x.RecoveryId is { } r ? owed.GetValueOrDefault(r) : null;
            return new ClaimRow(x.Id, x.Reason, x.Details, x.StatusBefore, Name(x.OpenedById), x.OpenedAt, x.Decision, x.ApprovedLoss,
                x.RecoverFromAgent is { } back ? new ClaimRecovery(back, debt?.Settled ?? 0, x.RecoveryId, debt?.Cancelled ?? false) : null,
                x.DecisionNote, Name(x.DecidedById), x.DecidedAt,
                x.Files.OrderBy(f => f.AddedAt).Select(f => new ClaimPaper(f.FileId, f.File.FileName, Name(f.AddedById), f.AddedAt)).ToList());
        }).ToList();
    }

    private static async Task<Dictionary<Guid, string>> NamesAsync(EverestDbContext db, IEnumerable<CommissionClaim> claims, params IEnumerable<Guid?> others)
    {
        var ids = claims.SelectMany(x => x.Files.Select(f => (Guid?)f.AddedById).Append(x.OpenedById).Append(x.DecidedById))
            .Concat(others).OfType<Guid>().Distinct().ToList();
        return await db.Users.Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName);
    }

    private static async Task<Results<Ok<CommissionDetail>, NotFound, ValidationProblem, ProblemHttpResult>> ChangeAsync(
        EverestDbContext db, HttpContext http, Guid id, Action<PartnerCommission> change)
    {
        var commission = await LoadAsync(db, id);
        if (commission is null)
        {
            return TypedResults.NotFound();
        }

        var before = commission.Net;
        try
        {
            change(commission);
        }
        catch (DomainException ex)
        {
            return Problems.Validation("commission", ex);
        }

        await ShareNotices.LoweredAsync(db, commission, before, http.User.UserId());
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
            .Include(c => c.Application).ThenInclude(a => a.Program)
            .Include(c => c.Agreement).ThenInclude(a => a.Partner)
            .Include(c => c.Collections)
            .Include(c => c.Claims).ThenInclude(x => x.Files).ThenInclude(f => f.File)
            .AsSplitQuery()
            .SingleOrDefaultAsync(c => c.Id == id);

    private static async Task<CommissionDetail> DetailAsync(EverestDbContext db, PartnerCommission c, HttpContext http)
    {
        var names = await NamesAsync(db, c.Claims, [c.EnteredById, c.ConfirmedById,
            .. c.Collections.Select(x => (Guid?)x.RecordedById), .. c.Evidence.Select(e => e.RecordedById)]);
        var papers = await db.ApplicationFiles.AsNoTracking().Where(f => f.ApplicationId == c.ApplicationId).OrderBy(f => f.CreatedAt)
            .Select(f => new ApplicationPaper(f.FileId, f.Kind, f.File.FileName)).ToListAsync();
        var proofIds = c.Evidence.Select(e => e.FileId).OfType<Guid>().ToList();
        var proofs = await db.StoredFiles.Where(f => proofIds.Contains(f.Id)).ToDictionaryAsync(f => f.Id, f => f.FileName);
        var agent = await db.Agents.Where(a => a.Id == c.Application.AgentId).Select(a => a.FullName).SingleOrDefaultAsync();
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
            c.Evidence.Where(e => c.Required.Contains(e.Condition))
                .Select(e => new EvidenceRow(e.Condition, e.ProvenOn, e.Reference,
                    e.FileId is { } f ? new Paper(f, proofs[f]) : null, Name(e.RecordedById), e.RecordedAt)).ToList(),
            papers,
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
            await ClaimRowsAsync(db, c.Claims, names),
            http.User.Can(Permissions.ReviewCommissions),
            c.Agreement.Base,
            c.NeedsReconfirmation,
            !c.IsConfirmed && !c.Agreement.Fits(AgreementSubject.Of(c.Application)),
            agent);
    }
}

/// <summary>Tells those who decide claims that one is waiting (R05-04).</summary>
internal static class ClaimNotices
{
    /// <summary>The commission's partner and application must be loaded, and its claim saved.</summary>
    public static Task OpenedAsync(Notifier notifier, PartnerCommission commission, Guid? by) =>
        commission.OpenClaim is not { } claim
            ? Task.CompletedTask
            : notifier.ToHoldersAsync(Permissions.ReviewCommissions, NotificationType.CommissionClaimOpened, new Dictionary<string, string>
            {
                ["code"] = commission.Application.Code,
                ["partner"] = commission.Agreement.Partner.Name,
                ["claimReason"] = claim.Reason.ToString(),
            }, $"/commissions/{commission.Id}", by);
}

/// <summary>Tells those who review commissions when Everest's own commission is below an agent's share (R05-02).</summary>
internal static class ShareNotices
{
    /// <summary>Everest's commission just went down from <paramref name="netBefore"/>: see <see cref="AboveAsync"/>.</summary>
    public static Task LoweredAsync(EverestDbContext db, PartnerCommission commission, decimal netBefore, Guid? by = null) =>
        commission.Net < netBefore ? AboveAsync(db, commission, by) : Task.CompletedTask;

    /// <summary>
    /// Everest's commission was just opened or went down: when the agent's share on the registration, entered or
    /// already paid, is above what is left of it, those who review commissions are told, except whoever made the change.
    /// A difference to review: nothing is taken back from the agent by itself. Like the alerts of R12-03 it is added to
    /// the change being saved, so one is never kept without the other.
    /// </summary>
    public static async Task AboveAsync(EverestDbContext db, PartnerCommission commission, Guid? by = null)
    {
        var share = await db.Commissions.AsNoTracking()
            .Where(c => db.Applications.Any(a => a.Id == commission.ApplicationId && a.EnrollmentId == c.EnrollmentId))
            .Select(c => new { c.AgentId, Agent = c.Agent.FullName, c.Amount, Student = c.Enrollment.Student.FullName })
            .SingleOrDefaultAsync();
        if (share is null || share.Amount.Currency != commission.Currency)
        {
            return;
        }

        var cashback = await db.Offers.AsNoTracking()
            .Where(o => o.ApplicationId == commission.ApplicationId && o.Status == OfferStatus.Approved && o.Currency == commission.Currency)
            .SumAsync(o => o.Cashback);
        var room = commission.Net - cashback;
        if (share.Amount.Amount <= room)
        {
            return;
        }

        var code = await db.Applications.AsNoTracking().Where(a => a.Id == commission.ApplicationId).Select(a => a.Code).SingleAsync();
        var data = new Dictionary<string, string>
        {
            ["code"] = code,
            ["student"] = share.Student,
            ["agent"] = share.Agent,
            ["share"] = Notifier.Amount(share.Amount.Amount),
            ["everest"] = Notifier.Amount(room),
            ["difference"] = Notifier.Amount(share.Amount.Amount - room),
            ["currency"] = commission.Currency.ToString(),
        };
        var to = await db.HoldersOf(Permissions.ReviewCommissions).Where(u => u.Id != by).Select(u => u.Id).ToListAsync();
        db.Notifications.AddRange(to.Select(id => new Notification(
            id, NotificationType.AgentShareAboveEverest, new Dictionary<string, string>(data), $"/agents/{share.AgentId}#commissions")));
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
            commission = PartnerCommission.Open(application, agreement, await PaidAsync(db, application.EnrollmentId));
            db.PartnerCommissions.Add(commission);
            // A share entered before the route was chosen can be above it from the start.
            await ShareNotices.AboveAsync(db, commission);
        }
        else
        {
            var before = commission.Net;
            commission.Reroute(agreement, application.Fee, await PaidAsync(db, application.EnrollmentId), AgreementSubject.Of(application), today);
            await ShareNotices.LoweredAsync(db, commission, before);
        }
    }

    /// <summary>Prices it again, and says so when that leaves the agent's share above it (R05-02).</summary>
    private static async Task RepriceAsync(EverestDbContext db, PartnerCommission commission, StudentApplication application, DateOnly today)
    {
        var before = commission.Net;
        commission.Reprice(application.Fee, await PaidAsync(db, application.EnrollmentId), AgreementSubject.Of(application), today);
        await ShareNotices.LoweredAsync(db, commission, before);
    }

    /// <summary>
    /// The application leaves its university, and with it the route its commission was priced from (R04-01). A
    /// commission that was only a forecast goes: the route chosen next opens it again from that agreement. One the
    /// deputy confirmed, or with a collection or a claim, is never rewritten by itself.
    /// </summary>
    /// <returns>False when the commission stands, so the application stays where it is.</returns>
    public static async Task<bool> RouteWithdrawnAsync(EverestDbContext db, StudentApplication application)
    {
        var commission = await db.PartnerCommissions.Include(c => c.Claims).Include(c => c.Collections)
            .SingleOrDefaultAsync(c => c.ApplicationId == application.Id);
        if (commission is null)
        {
            return true;
        }

        if (commission.IsConfirmed || commission.Collections.Count > 0 || commission.Claims.Count > 0)
        {
            return false;
        }

        db.PartnerCommissions.Remove(commission);
        return true;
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
            .Include(c => c.Application).ThenInclude(a => a.Program)
            .Include(c => c.Agreement).Include(c => c.Claims).Include(c => c.Collections)
            .SingleOrDefaultAsync(c => c.Application.EnrollmentId == enrollmentId && c.Agreement.Base == CommissionBase.AmountPaid);
        if (commission is not null)
        {
            await RepriceAsync(db, commission, commission.Application, today);
        }
    }

    /// <summary>
    /// The student's passport country was written or corrected: the agreement's rules may fit differently now (R04-02).
    /// </summary>
    public static async Task NationalityChangedAsync(EverestDbContext db, Student student, DateOnly today)
    {
        var country = db.Entry(student).Property(s => s.PassportCountry);
        if (country.CurrentValue == country.OriginalValue)
        {
            return;
        }

        var commissions = await db.PartnerCommissions
            .Include(c => c.Application).ThenInclude(a => a.Student)
            .Include(c => c.Application).ThenInclude(a => a.Program)
            .Include(c => c.Agreement).Include(c => c.Claims).Include(c => c.Collections).AsSplitQuery()
            .Where(c => c.Application.StudentId == student.Id && c.ConfirmedAmount == null)
            .ToListAsync();
        foreach (var c in commissions.Where(c => c.Agreement.Rules.Count > 0))
        {
            await RepriceAsync(db, c, c.Application, today);
        }
    }

    /// <summary>The program, semester or fee changed: an unconfirmed commission follows it.</summary>
    public static async Task ApplicationChangedAsync(EverestDbContext db, StudentApplication application, DateOnly today)
    {
        var commission = await db.PartnerCommissions.Include(c => c.Agreement).Include(c => c.Claims).Include(c => c.Collections)
            .SingleOrDefaultAsync(c => c.ApplicationId == application.Id);
        if (commission is not null)
        {
            await RepriceAsync(db, commission, application, today);
        }
    }

    /// <summary>
    /// The application was rejected or cancelled. If the student had paid, or the commission was confirmed, a review
    /// claim is opened for the deputy (R05-04: never settled automatically), on a commission the partner already paid
    /// too: that is when it asks for the money back. Otherwise it was only a forecast and goes.
    /// </summary>
    /// <returns>The commission a claim was opened on, to tell those who decide once it's saved.</returns>
    public static async Task<PartnerCommission?> ApplicationClosedAsync(
        EverestDbContext db, StudentApplication application, bool wasPaid, string? why, DateTimeOffset now)
    {
        var commission = await db.PartnerCommissions.Include(c => c.Claims).Include(c => c.Collections)
            .Include(c => c.Agreement).ThenInclude(a => a.Partner)
            .SingleOrDefaultAsync(c => c.ApplicationId == application.Id);
        if (commission is null || !commission.CanBeReviewed)
        {
            return null;
        }

        if (!wasPaid && !commission.IsConfirmed && commission.Collections.Count == 0 && commission.Claims.Count == 0)
        {
            db.PartnerCommissions.Remove(commission);
            return null;
        }

        var details = $"{application.Stage}: {why}".Trim().TrimEnd(':');
        db.Add(commission.OpenReview(ClaimReason.ApplicationClosed, details.Length > 2000 ? details[..2000] : details, null, now));
        return commission;
    }
}
