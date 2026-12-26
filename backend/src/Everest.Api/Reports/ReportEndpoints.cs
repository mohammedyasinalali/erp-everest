using System.Text.Json;
using Everest.Api.Audit;
using Everest.Api.Auth;
using Everest.Api.Common;
using Everest.Domain.Common;
using Everest.Domain.Reports;
using Everest.Infrastructure.Identity;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Reports;

/// <summary>The management dashboard, seasons, the daily report and the instant alerts (owner spec R12-01..03).</summary>
internal static class ReportEndpoints
{
    public static void MapReportEndpoints(this IEndpointRouteBuilder api)
    {
        var reports = api.MapGroup("/reports").WithTags("Reports").RequireAuthorization(Policies.For(Permissions.ViewReports));
        var manage = Policies.For(Permissions.ManageReports);
        reports.MapGet("/management", SummaryAsync).AuditView("ManagementReport");
        reports.MapGet("/management/{metric}", DetailsAsync).AuditView("ManagementReport", key: "metric");
        reports.MapGet("/seasons", SeasonsAsync);
        reports.MapPost("/seasons", CreateSeasonAsync).RequireAuthorization(manage);
        reports.MapPut("/seasons/{id:guid}", UpdateSeasonAsync).RequireAuthorization(manage);
        reports.MapGet("/daily", DailyListAsync);
        reports.MapPost("/daily", MakeDailyAsync).RequireAuthorization(manage);
        reports.MapGet("/daily/{date}", DailyAsync).AuditView("DailyReport", key: "date");
        reports.MapPost("/daily/{date}/deliver", DeliverAsync).RequireAuthorization(manage);
        reports.MapGet("/alerts", AlertsAsync);
        reports.MapGet("/alert-policy", PolicyAsync);
        reports.MapPut("/alert-policy", SavePolicyAsync).RequireAuthorization(manage);
    }

    // ── Dashboard ────────────────────────────────────────────────────────────

    private static async Task<Results<Ok<ManagementSummary>, ValidationProblem>> SummaryAsync(
        ManagementFigures figures, string? period, Guid? season, DateOnly? from, DateOnly? to, string? market, Currency? currency)
    {
        try
        {
            return TypedResults.Ok(await figures.SummaryAsync(new PeriodQuery(period, season, from, to, market, currency)));
        }
        catch (PeriodException ex)
        {
            return Problems.Validation(ex.Field, ex.Message);
        }
    }

    private static async Task<Results<Ok<DetailsPage>, ValidationProblem>> DetailsAsync(
        string metric, ManagementFigures figures, string? period, Guid? season, DateOnly? from, DateOnly? to, string? market, Currency? currency)
    {
        try
        {
            return TypedResults.Ok(await figures.DetailsAsync(metric, new PeriodQuery(period, season, from, to, market, currency)));
        }
        catch (PeriodException ex)
        {
            return Problems.Validation(ex.Field, ex.Message);
        }
    }

    // ── Seasons ──────────────────────────────────────────────────────────────

    private static async Task<Ok<List<SeasonRow>>> SeasonsAsync(EverestDbContext db) =>
        TypedResults.Ok(await db.Seasons.AsNoTracking().OrderByDescending(s => s.StartsOn)
            .Select(s => new SeasonRow(s.Id, s.Name, s.StartsOn, s.EndsOn, s.Target)).ToListAsync());

    private static async Task<Results<Created<SeasonRow>, ValidationProblem>> CreateSeasonAsync(SaveSeasonRequest request, EverestDbContext db)
    {
        if (await SeasonProblemAsync(db, null, request) is { } problem)
        {
            return problem;
        }

        Season season;
        try
        {
            season = new Season(request.Name!, request.StartsOn, request.EndsOn, request.Target);
        }
        catch (DomainException ex)
        {
            return Problems.Validation("season", ex);
        }

        db.Seasons.Add(season);
        await db.SaveChangesAsync();
        return TypedResults.Created($"/api/reports/seasons/{season.Id}", Row(season));
    }

    private static async Task<Results<Ok<SeasonRow>, NotFound, ValidationProblem>> UpdateSeasonAsync(
        Guid id, SaveSeasonRequest request, EverestDbContext db)
    {
        var season = await db.Seasons.SingleOrDefaultAsync(s => s.Id == id);
        if (season is null)
        {
            return TypedResults.NotFound();
        }

        if (await SeasonProblemAsync(db, id, request) is { } problem)
        {
            return problem;
        }

        try
        {
            season.Update(request.Name!, request.StartsOn, request.EndsOn, request.Target);
        }
        catch (DomainException ex)
        {
            return Problems.Validation("season", ex);
        }

        await db.SaveChangesAsync();
        return TypedResults.Ok(Row(season));
    }

    private static async Task<ValidationProblem?> SeasonProblemAsync(EverestDbContext db, Guid? id, SaveSeasonRequest r)
    {
        if (string.IsNullOrWhiteSpace(r.Name))
        {
            return Problems.Validation("name", "Name the season.");
        }

        var name = r.Name.Trim();
        var others = await db.Seasons.AsNoTracking().Where(s => s.Id != id).ToListAsync();
        if (others.Any(s => s.Name == name))
        {
            return Problems.Validation("name", "Another season has this name.");
        }

        return others.Any(s => s.Overlaps(r.StartsOn, r.EndsOn))
            ? Problems.Validation("startsOn", "Seasons can't overlap.")
            : null;
    }

    private static SeasonRow Row(Season s) => new(s.Id, s.Name, s.StartsOn, s.EndsOn, s.Target);

    // ── Daily report ─────────────────────────────────────────────────────────

    private static async Task<Ok<List<DailyReportRow>>> DailyListAsync(EverestDbContext db) =>
        TypedResults.Ok((await db.DailyReports.AsNoTracking().OrderByDescending(r => r.Date).Take(90).ToListAsync())
            .Select(DailyRow).ToList());

    private static async Task<Results<Created<DailyReportRow>, Ok<DailyReportRow>>> MakeDailyAsync(HttpContext http, DailyReports reports)
    {
        var (report, created) = await reports.MakeTodayAsync(ReportTrigger.Manual, http.User.UserId());
        return created
            ? TypedResults.Created($"/api/reports/daily/{report.Date:yyyy-MM-dd}", DailyRow(report))
            : TypedResults.Ok(DailyRow(report));
    }

    private static async Task<Results<Ok<DailyReportView>, NotFound>> DailyAsync(DateOnly date, EverestDbContext db)
    {
        var report = await db.DailyReports.AsNoTracking().SingleOrDefaultAsync(r => r.Date == date);
        if (report is null)
        {
            return TypedResults.NotFound();
        }

        using var content = JsonDocument.Parse(report.Content);
        return TypedResults.Ok(new DailyReportView(DailyRow(report), content.RootElement.Clone()));
    }

    private static async Task<Results<Ok<DailyReportRow>, NotFound, ProblemHttpResult>> DeliverAsync(
        DateOnly date, EverestDbContext db, DailyReports reports)
    {
        var report = await db.DailyReports.SingleOrDefaultAsync(r => r.Date == date);
        if (report is null)
        {
            return TypedResults.NotFound();
        }

        if (report.Delivered)
        {
            return Problems.Conflict("alreadyDelivered", "This report was already delivered.");
        }

        await reports.DeliverAsync(report);
        return TypedResults.Ok(DailyRow(report));
    }

    private static DailyReportRow DailyRow(DailyReport r) =>
        new(r.Id, r.Date, r.Trigger.ToString(), r.GeneratedAt, r.DeliveredAt, r.DeliveryAttempts, r.DeliveryError);

    // ── Alerts ───────────────────────────────────────────────────────────────

    private static async Task<Ok<List<AlertRow>>> AlertsAsync(EverestDbContext db) =>
        TypedResults.Ok(await (
                from a in db.Alerts.AsNoTracking()
                join u in db.Users on a.ById equals u.Id into actors
                from u in actors.DefaultIfEmpty()
                orderby a.At descending
                select new AlertRow(a.Id, a.Kind.ToString(), a.Data, a.Link, a.At, u == null ? null : u.FullName, a.PolicyVersion))
            .Take(100)
            .ToListAsync());

    private static async Task<Ok<AlertPolicyView>> PolicyAsync(EverestDbContext db) => TypedResults.Ok(await PolicyViewAsync(db));

    private static async Task<AlertPolicyView> PolicyViewAsync(EverestDbContext db)
    {
        var p = await (
                from x in db.AlertPolicies.AsNoTracking()
                join u in db.Users on x.SetById equals u.Id
                orderby x.Version descending
                select new { x.Version, x.LargeAmounts, u.FullName, x.SetAt })
            .FirstOrDefaultAsync();
        return p is null ? new AlertPolicyView(0, [], null, null) : new AlertPolicyView(p.Version, p.LargeAmounts, p.FullName, p.SetAt);
    }

    private static async Task<Results<Ok<AlertPolicyView>, ValidationProblem>> SavePolicyAsync(
        HttpContext http, SaveAlertPolicyRequest request, EverestDbContext db, CompanyClock clock)
    {
        var version = await db.AlertPolicies.MaxAsync(p => (int?)p.Version) ?? 0;
        try
        {
            db.AlertPolicies.Add(new AlertPolicy(version + 1, request.LargeAmounts ?? [], http.User.UserId(), clock.Now));
        }
        catch (DomainException ex)
        {
            return Problems.Validation("largeAmounts", ex);
        }

        await db.SaveChangesAsync();
        return TypedResults.Ok(await PolicyViewAsync(db));
    }
}
