using Everest.Api.Audit;
using Everest.Api.Auth;
using Everest.Api.Common;
using Everest.Api.Files;
using Everest.Api.Reports;
using Everest.Domain.Common;
using Everest.Domain.Treasury;
using Everest.Infrastructure.Files;
using Everest.Infrastructure.Identity;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Treasury;

/// <param name="Current">Salary, commission and distributions credited, less what was drawn: negative when more was drawn.</param>
/// <param name="NetAssets">The company's net assets, before the founder's account.</param>
/// <param name="AfterFounder">Less what the company owes the founder: the loans and the running account. Capital stays in.</param>
public record FounderAccountLine(Currency Currency, decimal Capital, decimal Loans, decimal Current, decimal NetAssets, decimal AfterFounder);

/// <param name="Running">What its balance (capital, loans or the running account) came to after it; nothing for one undone.</param>
public record FounderEntryRow(
    Guid Id, FounderEntryKind Kind, bool Out, FounderBalance Balance, decimal Amount, Currency Currency, DateOnly On, string? LegacyRef,
    Guid? MovementId, Guid? LocationId, string? Location, string? Note, bool Undone, string? UndoneReason, decimal? Running);

public record FounderView(DateOnly Today, List<FounderAccountLine> Lines, List<FounderEntryRow> Entries);

/// <summary>
/// The founder's account with the company (owner spec R08-01, R08-03), private to the CEO: capital, loans, salary,
/// commission, distributions and drawings, each with its history. Its cash goes through the treasury like any other.
/// </summary>
internal static class FounderEndpoints
{
    public static void MapFounderEndpoints(this IEndpointRouteBuilder api)
    {
        var founder = api.MapGroup("/treasury/founder").WithTags("Treasury").RequireAuthorization(Policies.For(Permissions.FounderAccount));
        founder.MapGet("/", ViewAsync).AuditView("FounderAccount");
        founder.MapPost("/entries", AddAsync).DisableAntiforgery();
        founder.MapPost("/entries/{id:guid}/cancel", CancelAsync);
    }

    private static async Task<Ok<FounderView>> ViewAsync(EverestDbContext db, ManagementFigures figures, CompanyClock clock) =>
        TypedResults.Ok(await BuildAsync(db, figures, clock));

    private static async Task<FounderView> BuildAsync(EverestDbContext db, ManagementFigures figures, CompanyClock clock)
    {
        var entries = await db.FounderEntries.AsNoTracking().OrderBy(e => e.On).ThenBy(e => e.RecordedAt).ToListAsync();
        var movementIds = entries.Select(e => e.MovementId).OfType<Guid>().ToList();
        var movements = await (
                from m in db.CashMovements.AsNoTracking()
                join l in db.CashLocations on m.FromId ?? m.ToId equals l.Id
                where movementIds.Contains(m.Id)
                select new
                {
                    m.Id,
                    LocationId = l.Id,
                    l.Name,
                    Reversed = m.ReversedById != null,
                    Reason = db.CashMovements.Where(r => r.Id == m.ReversedById).Select(r => r.Description).SingleOrDefault(),
                })
            .ToDictionaryAsync(m => m.Id);

        var running = new Dictionary<(FounderBalance, Currency), decimal>();
        var rows = new List<FounderEntryRow>();
        foreach (var e in entries)
        {
            var movement = e.MovementId is { } id ? movements[id] : null;
            var undone = e.CancelledAt is not null || movement?.Reversed == true;
            if (!undone)
            {
                running[(e.Balance, e.Currency)] = running.GetValueOrDefault((e.Balance, e.Currency)) + e.Effect;
            }

            rows.Add(new FounderEntryRow(
                e.Id, e.Kind, e.Out, e.Balance, e.Amount, e.Currency, e.On, e.LegacyRef, e.MovementId, movement?.LocationId, movement?.Name, e.Note,
                undone, e.CancelReason ?? movement?.Reason, undone ? null : running[(e.Balance, e.Currency)]));
        }

        var net = (await figures.NetAssetsAsync()).ToDictionary(n => n.Currency, n => n.Total);
        var lines = running.Keys.Select(k => k.Item2).Concat(net.Keys).Distinct().Order().Select(c =>
        {
            decimal Of(FounderBalance b) => running.GetValueOrDefault((b, c));
            var assets = net.GetValueOrDefault(c);
            return new FounderAccountLine(
                c, Of(FounderBalance.Capital), Of(FounderBalance.Loans), Of(FounderBalance.Current), assets,
                assets - Of(FounderBalance.Loans) - Of(FounderBalance.Current));
        }).ToList();
        rows.Reverse();
        return new FounderView(clock.Today, lines, rows);
    }

    private static async Task<IResult> AddAsync(
        [FromForm] FounderEntryKind kind,
        [FromForm] bool? toFounder,
        [FromForm] decimal amount,
        [FromForm] Currency currency,
        [FromForm] DateOnly? on,
        [FromForm] string? legacyRef,
        [FromForm] Guid? locationId,
        [FromForm] decimal? usdRate,
        [FromForm] string? note,
        [FromForm] string? exceptionReason,
        IFormFile? file,
        HttpContext http,
        EverestDbContext db,
        TreasuryBooks books,
        ManagementFigures figures,
        IFileStorage storage,
        CompanyClock clock)
    {
        var day = on ?? clock.Today;
        if (day > clock.Today)
        {
            return Problems.Validation("on", "The date can't be in the future.");
        }

        var legacy = string.IsNullOrWhiteSpace(legacyRef) ? null : legacyRef.Trim();
        if (legacy is not null && await db.FounderEntries.AnyAsync(e => e.LegacyRef == legacy && e.CancelledAt == null))
        {
            return Problems.Validation("legacyRef", "This old balance was already brought in.");
        }

        await using var tx = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlAsync($"LOCK TABLE founder_entries IN EXCLUSIVE MODE");
        var pays = kind == FounderEntryKind.Drawing || toFounder == true;
        if (pays && kind is FounderEntryKind.Capital or FounderEntryKind.Loan)
        {
            // Taking out more than was put in would be a drawing, not capital or a loan paid back.
            var line = (await BuildAsync(db, figures, clock)).Lines.SingleOrDefault(l => l.Currency == currency);
            var left = Math.Max(0, (kind == FounderEntryKind.Capital ? line?.Capital : line?.Loans) ?? 0);
            if (amount > left)
            {
                return Problems.Conflict("founder_exceeds", $"Only {left:0.##} {currency} of it is left: the rest is a drawing.",
                    new Dictionary<string, object?> { ["available"] = left });
            }
        }

        CashMovement? movement = null;
        if (locationId is { } location && legacy is null)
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

            var name = await db.Users.Where(u => u.Id == http.User.UserId()).Select(u => u.FullName).SingleAsync();
            // Finance sees the cash move, not what it was for.
            var (posted, problem) = await CashDesk.PostAsync(db, books, http, clock, pays ? CashMovementKind.Payment : CashMovementKind.Receipt,
                location, "locationId", currency, amount, usdRate, day, name, "Founder's account", evidence?.Id, exceptionReason);
            if (problem is not null)
            {
                return problem;
            }

            movement = posted;
        }

        try
        {
            db.FounderEntries.Add(new FounderEntry(
                kind, pays, amount, currency, day, legacy, movement, note, http.User.UserId(), clock.Now));
        }
        catch (DomainException ex)
        {
            return Problems.Validation("entry", ex);
        }

        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return TypedResults.Ok(await BuildAsync(db, figures, clock));
    }

    /// <summary>Undoes a credit or an opening balance entered by mistake. Cash is undone by reversing its movement.</summary>
    private static async Task<Results<Ok<FounderView>, NotFound, ValidationProblem>> CancelAsync(
        Guid id, ReasonRequest request, EverestDbContext db, ManagementFigures figures, CompanyClock clock)
    {
        var entry = await db.FounderEntries.SingleOrDefaultAsync(e => e.Id == id);
        if (entry is null)
        {
            return TypedResults.NotFound();
        }

        if (string.IsNullOrWhiteSpace(request.Reason))
        {
            return Problems.Validation("reason", "Say why it's cancelled.");
        }

        try
        {
            entry.Cancel(clock.Now, request.Reason);
        }
        catch (DomainException ex)
        {
            return Problems.Validation("entry", ex);
        }

        await db.SaveChangesAsync();
        return TypedResults.Ok(await BuildAsync(db, figures, clock));
    }
}
