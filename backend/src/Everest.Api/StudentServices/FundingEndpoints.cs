using Everest.Api.Agents;
using Everest.Api.Auth;
using Everest.Api.Common;
using Everest.Api.Files;
using Everest.Api.Notifications;
using Everest.Api.Students;
using Everest.Api.Tasks;
using Everest.Api.Treasury;
using Everest.Domain.Common;
using Everest.Domain.Notifications;
using Everest.Domain.Sales;
using Everest.Domain.Students;
using Everest.Domain.Treasury;
using Everest.Infrastructure.Files;
using Everest.Infrastructure.Identity;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.StudentServices;

/// <summary>
/// How an installment is covered (owner spec R02-04): the student's part, the approved cashback and Everest's advance,
/// kept apart, with what's left for the university. The advance is the student's debt in the treasury; a late one is
/// alerted to the consultant answerable for it, their manager and the deputy.
/// </summary>
internal static class FundingEndpoints
{
    public static void MapFundingEndpoints(this IEndpointRouteBuilder api)
    {
        var manage = Policies.For(Permissions.ManageFunding);

        api.MapGroup("/students").WithTags("Funding").RequireAuthorization(Policies.Staff)
            .AddEndpointFilter(MarketScope.Filter(MarketScope.OfStudent))
            .MapGet("/{id:guid}/funding", OfStudentAsync);

        var installments = api.MapGroup("/installments").WithTags("Funding").RequireAuthorization(manage)
            .AddEndpointFilter(MarketScope.Filter(MarketScope.OfInstallment));
        installments.MapGet("/{id:guid}/funding/cash", CashAsync);
        installments.MapPut("/{id:guid}/funding", SaveAsync).AddEndpointFilter(LiveRegistrations.StandingInstallment);
        installments.MapDelete("/{id:guid}/funding", RemoveAsync);
        installments.MapPost("/{id:guid}/funding/agreement", AttachAsync).DisableAntiforgery();
    }

    private static async Task<Results<Ok<StudentFundingView>, NotFound>> OfStudentAsync(
        Guid id, HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        if (!await db.Students.AnyAsync(s => s.Id == id))
        {
            return TypedResults.NotFound();
        }

        var fundings = await db.InstallmentFundings.AsNoTracking().Where(f => f.StudentId == id).ToListAsync();
        var enrollmentIds = await db.Enrollments.Where(e => e.StudentId == id).Select(e => e.Id).ToListAsync();
        var approved = await ApprovedCashbackAsync(db, enrollmentIds);
        var cashback = approved
            .Select(a => new CashbackLine(a.EnrollmentId, a.Currency, a.Amount,
                fundings.Where(f => f.EnrollmentId == a.EnrollmentId && f.Currency == a.Currency).Sum(f => f.Cashback)))
            .ToList();
        return TypedResults.Ok(new StudentFundingView(await RowsAsync(db, clock, fundings, http.User), cashback));
    }

    private record Approved(Guid EnrollmentId, Currency Currency, decimal Amount);

    /// <summary>The cashback approved on each registration's offers (R02-02), per currency.</summary>
    private static async Task<List<Approved>> ApprovedCashbackAsync(EverestDbContext db, List<Guid> enrollmentIds) =>
        (await (
                from o in db.Offers.AsNoTracking()
                join a in db.Applications on o.ApplicationId equals a.Id
                where o.Status == OfferStatus.Approved && o.Cashback > 0 && a.EnrollmentId != null && enrollmentIds.Contains(a.EnrollmentId!.Value)
                select new { EnrollmentId = a.EnrollmentId!.Value, o.Currency, o.Cashback })
            .ToListAsync())
        .GroupBy(x => (x.EnrollmentId, x.Currency))
        .Select(g => new Approved(g.Key.EnrollmentId, g.Key.Currency, g.Sum(x => x.Cashback)))
        .ToList();

    private static async Task<List<FundingRow>> RowsAsync(
        EverestDbContext db, CompanyClock clock, List<InstallmentFunding> fundings, System.Security.Claims.ClaimsPrincipal user)
    {
        var installmentIds = fundings.Select(f => f.InstallmentId).ToList();
        var installments = await db.Installments.Where(i => installmentIds.Contains(i.Id))
            .Select(i => new { i.Id, i.Number, Amount = i.Amount.Amount, University = i.Enrollment.University.Name })
            .ToDictionaryAsync(i => i.Id);
        var obligationIds = fundings.Where(f => f.AdvanceObligationId != null).Select(f => f.AdvanceObligationId!.Value).ToList();
        var owed = await db.Obligations.Where(o => obligationIds.Contains(o.Id))
            .Select(o => new { o.Id, o.OriginMovementId, Owed = o.CancelledAt == null ? o.Amount - o.Settled : 0, Stands = o.CancelledAt == null })
            .ToDictionaryAsync(o => o.Id);
        var manages = user.Can(Permissions.ManageFunding);
        var cancels = user.Can(Permissions.SuperviseTreasury);
        var userIds = fundings.Where(f => f.ResponsibleId != null).Select(f => f.ResponsibleId!.Value).Distinct().ToList();
        var users = await db.Users.Where(u => userIds.Contains(u.Id)).Select(u => new { u.Id, u.FullName }).ToDictionaryAsync(u => u.Id, u => u.FullName);
        var fileIds = fundings.Where(f => f.AgreementFileId != null).Select(f => f.AgreementFileId!.Value).ToList();
        var files = await db.StoredFiles.Where(f => fileIds.Contains(f.Id)).Select(f => new { f.Id, f.FileName }).ToDictionaryAsync(f => f.Id, f => f.FileName);
        var today = clock.Today;

        return fundings
            .Select(f =>
            {
                var i = installments[f.InstallmentId];
                decimal? left = f.AdvanceObligationId is { } o ? owed.GetValueOrDefault(o)?.Owed ?? 0 : null;
                return new FundingRow(
                    f.Id, f.InstallmentId, f.EnrollmentId, i.Number, i.University, f.Currency, i.Amount,
                    f.StudentShare, f.Cashback, f.Advance, f.UniversityRemaining(i.Amount),
                    f.AdvanceDueOn, f.AdvanceObligationId, left, f.AdvanceLate(today) && left > 0,
                    f.ResponsibleId is { } r ? new NamedRef(r, users.GetValueOrDefault(r, "")) : null,
                    f.Guarantors,
                    f.AgreementFileId is { } a ? new FileRef(a, files.GetValueOrDefault(a, "")) : null,
                    f.Note,
                    f.AdvanceObligationId is { } ob ? owed.GetValueOrDefault(ob)?.OriginMovementId : null,
                    manages && (cancels || f.AdvanceObligationId is not { } standing || owed.GetValueOrDefault(standing)?.Stands != true));
            })
            .OrderBy(r => r.University).ThenBy(r => r.InstallmentNumber)
            .ToList();
    }

    private static async Task<Results<Ok<AdvanceCash>, NotFound>> CashAsync(Guid id, EverestDbContext db, TreasuryBooks books)
    {
        var currency = await db.Installments.Where(i => i.Id == id).Select(i => (Currency?)i.Amount.Currency).SingleOrDefaultAsync();
        return currency is not { } c
            ? TypedResults.NotFound()
            : TypedResults.Ok(new AdvanceCash(
                await db.CashLocations.AsNoTracking().Where(l => l.ClosedOn == null && l.Currency == c)
                    .OrderBy(l => l.Name).Select(l => new NamedRef(l.Id, l.Name)).ToListAsync(),
                await CashDesk.FreeAsync(db, books, CashMovementKind.Payment, c)));
    }

    /// <summary>
    /// Enters or changes an installment's split. A new advance (R02-04, R07-04) goes out with its payment from the
    /// treasury and stays open on the student as an advance, never as spending; once owed, it changes only by removing
    /// the split.
    /// </summary>
    private static async Task<IResult> SaveAsync(
        Guid id, FundingRequest request, HttpContext http, EverestDbContext db, TreasuryBooks books, CompanyClock clock)
    {
        var installment = await db.Installments.Include(i => i.Enrollment).ThenInclude(e => e.Student).SingleOrDefaultAsync(i => i.Id == id);
        if (installment is null)
        {
            return TypedResults.NotFound();
        }

        if (request.ResponsibleId is { } r && !await TaskEndpoints.CompanyUsers(db).AnyAsync(u => u.Id == r))
        {
            return Problems.Validation("responsibleId", "Choose an active employee.");
        }

        // Only cashback the manager approved on the registration's offers, and no more of it than was approved.
        var currency = installment.Amount.Currency;
        var funding = await db.InstallmentFundings.SingleOrDefaultAsync(f => f.InstallmentId == id);
        // An advance the student already owes keeps its day, also once it's late.
        if (funding?.AdvanceObligationId is null && request.Advance > 0 && request.AdvanceDueOn is { } due && due < clock.Today)
        {
            return Problems.Validation("advanceDueOn", "An advance can't fall due in the past.");
        }

        if (request.Cashback > 0)
        {
            var approved = (await ApprovedCashbackAsync(db, [installment.EnrollmentId]))
                .Where(a => a.Currency == currency).Sum(a => a.Amount);
            var usedElsewhere = await db.InstallmentFundings
                .Where(f => f.EnrollmentId == installment.EnrollmentId && f.Currency == currency && f.InstallmentId != id)
                .SumAsync(f => f.Cashback);
            if (request.Cashback + usedElsewhere > approved)
            {
                return Problems.Conflict("cashback_not_approved", "More cashback than the manager approved on this registration.",
                    new Dictionary<string, object?> { ["available"] = Math.Max(0, approved - usedElsewhere) });
            }
        }

        var me = http.User.UserId();
        // With nobody named, an advance is answered for by whoever answers for the student (R02-04).
        var responsible = request.ResponsibleId
            ?? (request.Advance > 0 ? await AdvanceAnswerable.ForAsync(db, installment.Enrollment.StudentId, installment.EnrollmentId) : null);
        await using var tx = await db.Database.BeginTransactionAsync();
        try
        {
            if (funding is null)
            {
                funding = new InstallmentFunding(installment, installment.Enrollment.StudentId, request.StudentShare, request.Cashback,
                    request.Advance, request.AdvanceDueOn, responsible, request.Guarantors, request.Note, me);
                db.InstallmentFundings.Add(funding);
            }
            else
            {
                funding.Update(installment.Amount.Amount, request.StudentShare, request.Cashback, request.Advance, request.AdvanceDueOn,
                    responsible, request.Guarantors, request.Note);
            }

            var takenBy = string.IsNullOrWhiteSpace(request.ActualRecipient) ? null : request.ActualRecipient;
            if (takenBy is not null && (funding.Advance <= 0 || funding.AdvanceObligationId is not null || request.MovementId is not null))
            {
                // R07-03: it is said about the payment this step posts. One already in the treasury says it there.
                return Problems.Validation("actualRecipient", "Who took the money is said with the payment that pays a new advance out.");
            }

            if (funding.Advance > 0 && funding.AdvanceObligationId is null)
            {
                var student = installment.Enrollment.Student;
                var reason = $"Advance for installment {installment.Number}";
                if ((request.LocationId is null) == (request.MovementId is null))
                {
                    return Problems.Validation("locationId", "Say what the advance was paid from: a safe or an account, or a payment already entered.");
                }

                if (!http.User.Can(Permissions.RecordCash))
                {
                    return Problems.Forbidden("finance_only", "Cash is entered by finance.");
                }

                CashMovement payment;
                decimal used = 0;
                if (request.MovementId is { } existing)
                {
                    var (picked, already, problem) = await CashDesk.PickAsync(
                        db, books, CashMovementKind.Payment, existing, "movementId", currency, funding.Advance);
                    if (problem is not null)
                    {
                        return problem;
                    }

                    (payment, used) = (picked!, already);
                }
                else
                {
                    var (posted, problem) = await CashDesk.PostAsync(db, books, http, clock, CashMovementKind.Payment, request.LocationId!.Value,
                        "locationId", currency, funding.Advance, request.UsdRate, clock.Today, student.FullName, reason, null,
                        string.IsNullOrWhiteSpace(request.PaymentNote) ? "Student advance: attach the payment's proof" : request.PaymentNote, takenBy);
                    if (problem is not null)
                    {
                        return problem;
                    }

                    payment = posted!;
                }

                var owed = new Obligation(ObligationKind.Advance, ObligationDirection.OwedToUs, PartyKind.Student, student.Id, student.FullName,
                    funding.Advance, currency, clock.Today, funding.AdvanceDueOn, reason, me, null, payment, used);
                db.Obligations.Add(owed);
                funding.Owe(owed.Id);
            }
        }
        catch (DomainException ex)
        {
            return Problems.Validation("funding", ex);
        }

        try
        {
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }
        catch (DbUpdateException)
        {
            return Problems.Conflict("stale", "This changed meanwhile. Reload and try again.");
        }

        return TypedResults.Ok((await RowsAsync(db, clock, [funding], http.User))[0]);
    }

    /// <summary>
    /// Removes a split entered by mistake, and the advance the student owes on it while nothing was paid back. Cancelling
    /// that advance is the deputy's or the CEO's, as it is in the treasury (R07-04): a split with no advance standing
    /// stays with whoever splits installments. The money did go out: its payment stays in the treasury, shown there as a
    /// payment that no longer says what it's for, to be chosen when the split is entered again, or reversed.
    /// </summary>
    private static async Task<Results<NoContent, NotFound, ProblemHttpResult>> RemoveAsync(
        Guid id, HttpContext http, EverestDbContext db, CompanyClock clock)
    {
        var funding = await db.InstallmentFundings.SingleOrDefaultAsync(f => f.InstallmentId == id);
        if (funding is null)
        {
            return TypedResults.NotFound();
        }

        if (funding.AdvanceObligationId is { } o)
        {
            var obligation = await db.Obligations.SingleAsync(x => x.Id == o);
            if (obligation.CancelledAt is null)
            {
                if (!http.User.Can(Permissions.SuperviseTreasury))
                {
                    return Problems.Forbidden("advance_cancel_not_allowed",
                        "Removing this split cancels the advance the student owes: the deputy or the CEO does that.");
                }

                if (obligation.Settled != 0)
                {
                    return Problems.Conflict("advance_paid", "The student already paid back part of the advance. Reverse it in the treasury first.");
                }

                obligation.Cancel(http.User.UserId(), clock.Now, "Installment split removed");
            }
        }

        db.InstallmentFundings.Remove(funding);
        await db.SaveChangesAsync();
        return TypedResults.NoContent();
    }

    /// <summary>Attaches the signed advance agreement (PDF or a photo).</summary>
    private static async Task<Results<Ok<FundingRow>, NotFound, ValidationProblem>> AttachAsync(
        Guid id, IFormFile? file, HttpContext http, EverestDbContext db, IFileStorage storage, CompanyClock clock)
    {
        var funding = await db.InstallmentFundings.SingleOrDefaultAsync(f => f.InstallmentId == id);
        if (funding is null)
        {
            return TypedResults.NotFound();
        }

        var stored = await FileUploads.SaveAsync(file, $"agreements/student-{funding.StudentId}", storage);
        if (stored.Error is { } error)
        {
            return Problems.Validation("file", error);
        }

        db.StoredFiles.Add(stored.File!);
        funding.AttachAgreement(stored.File!.Id);
        try
        {
            await db.SaveChangesAsync();
        }
        catch
        {
            await storage.DeleteAsync(stored.File.StorageKey);
            throw;
        }

        return TypedResults.Ok((await RowsAsync(db, clock, [funding], http.User))[0]);
    }
}

/// <summary>
/// Who answers for a student's advance (R02-04) when nobody is named on the split, or the one named has left: the
/// employee the registration counts for, else the one responsible for the student (the sales consultant of a student
/// who came directly, or whoever the managers chose), else the owner of the agent's account, else the consultant whose
/// inquiry became the student. An account that is stopped, or whose leaving was decided, answers for nothing any more
/// (R09-04): the next one does.
/// </summary>
internal static class AdvanceAnswerable
{
    /// <summary>Who answers for it now, when anybody does.</summary>
    public static async Task<Guid?> ForAsync(EverestDbContext db, Guid studentId, Guid enrollmentId, Guid? named = null) =>
        (await ChainAsync(db, studentId, enrollmentId, named)).Answers;

    /// <summary>
    /// Who is told of a late advance besides the deputy: whoever answers for it, and their manager. When everyone who
    /// answered for it has left and nobody took the student over, the manager of the first of them still hears of it.
    /// </summary>
    public static async Task<List<Guid>> ToTellAsync(EverestDbContext db, InstallmentFunding funding)
    {
        var (answers, first) = await ChainAsync(db, funding.StudentId, funding.EnrollmentId, funding.ResponsibleId);
        var to = new List<Guid>();
        if (answers is { } consultant)
        {
            to.Add(consultant);
        }

        if ((answers ?? first) is { } managed)
        {
            var manager = await db.Employees.Where(e => e.UserId == managed && e.ManagerId != null).Select(e => e.ManagerId).FirstOrDefaultAsync();
            if (manager is { } m && await db.NotLeaving().AnyAsync(u => u.Id == m))
            {
                to.Add(m);
            }
        }

        return to;
    }

    /// <summary>The first in the order who is still with the company, and the first in the order whoever they are.</summary>
    private static async Task<(Guid? Answers, Guid? First)> ChainAsync(EverestDbContext db, Guid studentId, Guid enrollmentId, Guid? named)
    {
        var student = await db.Students.AsNoTracking().Where(s => s.Id == studentId)
            .Select(s => new { s.ResponsibleId, s.AgentId }).SingleOrDefaultAsync();
        var chain = new List<Guid?>
        {
            named,
            await db.Enrollments.Where(e => e.Id == enrollmentId).Select(e => e.CreditedOwnerId).SingleOrDefaultAsync(),
            student?.ResponsibleId,
            student?.AgentId is { } agent ? await db.Agents.Where(a => a.Id == agent).Select(a => a.OwnerId).SingleOrDefaultAsync() : null,
            await db.Leads.Where(l => l.StudentId == studentId).OrderBy(l => l.ConvertedAt).Select(l => (Guid?)l.ConsultantId).FirstOrDefaultAsync(),
        }.Where(c => c is not null).Distinct().ToList();
        var here = await db.NotLeaving().Where(u => chain.Contains(u.Id)).Select(u => u.Id).ToListAsync();
        return (chain.FirstOrDefault(c => here.Contains(c!.Value)), chain.FirstOrDefault());
    }
}

/// <summary>
/// Alerts a late advance (R02-04) to the consultant answerable for it, their manager and the deputy, once a day while
/// the student still owes it.
/// </summary>
public sealed class AdvanceAlerts(EverestDbContext db, Notifier notifier, CompanyClock clock)
{
    /// <summary>Returns how many advances were alerted.</summary>
    public async Task<int> RunAsync()
    {
        var today = clock.Today;
        var late = await (
                from f in db.InstallmentFundings
                join o in db.Obligations on f.AdvanceObligationId equals o.Id
                where f.Advance > 0 && f.AdvanceDueOn < today && (f.AlertedOn == null || f.AlertedOn != today)
                      && o.CancelledAt == null && o.Amount > o.Settled
                select new { Funding = f, Owed = o.Amount - o.Settled, o.PartyName })
            .ToListAsync();
        if (late.Count == 0)
        {
            return 0;
        }

        var deputies = await db.InPositions(Positions.Deputy).Select(u => u.Id).ToListAsync();
        foreach (var item in late)
        {
            var f = item.Funding;
            f.MarkAlerted(today);
            // The one named on the split, or else whoever answers for the student now, and their manager.
            var to = new List<Guid>(deputies);
            to.AddRange(await AdvanceAnswerable.ToTellAsync(db, f));

            await db.SaveChangesAsync();
            await notifier.ToUsersAsync(to.Distinct().ToList(), NotificationType.AdvanceLate, new Dictionary<string, string>
            {
                ["student"] = item.PartyName ?? "",
                ["amount"] = Notifier.Amount(item.Owed),
                ["currency"] = f.Currency.ToString(),
                ["date"] = f.AdvanceDueOn!.Value.ToString("yyyy-MM-dd"),
            }, $"/students/{f.StudentId}");
        }

        return late.Count;
    }
}

/// <summary>Checks for late advances every hour. Off with the other schedulers (Reports:Scheduler false).</summary>
public sealed class AdvanceAlertScheduler(IServiceScopeFactory scopes, IConfiguration configuration, ILogger<AdvanceAlertScheduler> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!configuration.GetValue("Reports:Scheduler", true))
        {
            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<AdvanceAlerts>().RunAsync();
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "The late advance check failed");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
