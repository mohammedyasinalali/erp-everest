using System.Security.Claims;
using Everest.Api.Agents;
using Everest.Api.Applications;
using Everest.Api.Audit;
using Everest.Api.Auth;
using Everest.Api.Common;
using Everest.Api.Students;
using Everest.Domain.Applications;
using Everest.Infrastructure.Audit;
using Everest.Infrastructure.Identity;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using static Everest.Api.Exports.ExportText;

namespace Everest.Api.Exports;

/// <summary>
/// Tables as Excel files (R11-04): the rows the user sees on screen, never more, for whoever holds
/// <see cref="Permissions.Export"/>. Phones, emails and passports stay in the records; every file says who took it, when
/// and with which filter, and the activity log keeps it (R10-03).
/// </summary>
internal static class ExportEndpoints
{
    public static void MapExportEndpoints(this IEndpointRouteBuilder api)
    {
        var exports = api.MapGroup("/exports").WithTags("Exports").RequireAuthorization(Policies.For(Permissions.Export));
        exports.MapGet("/students.xlsx", StudentsAsync);
        exports.MapGet("/agents.xlsx", AgentsAsync);
        exports.MapGet("/applications.xlsx", ApplicationsAsync);
    }

    private static async Task<FileContentHttpResult> StudentsAsync(
        HttpContext http, EverestDbContext db, CompanyClock clock, AuditLog audit,
        StudentListFilter filter = StudentListFilter.All, string? search = null, string? lang = null)
    {
        var rows = await StudentEndpoints.RowsAsync(db, MarketScope.For(http.User), clock.Today, filter, search);
        return await FileAsync("Student", "students", filter.ToString(), search, lang, http.User, clock, audit, rows,
            [
                new("code", s => s.Code),
                new("student", s => s.FullName),
                new("nationality", s => s.Nationality),
                new("universities", s => string.Join(" / ", s.Universities)),
                new("agent", s => s.Agent?.Name),
                new("installments", s => s.Installments),
                new("missingReceipts", s => s.MissingReceipts),
                new("pendingReview", s => s.PendingReview),
                new("nextDue", s => s.NextDueOn),
                new("missingPapers", s => s.MissingPapers),
            ]);
    }

    private static async Task<FileContentHttpResult> AgentsAsync(
        HttpContext http, EverestDbContext db, CompanyClock clock, AuditLog audit,
        AgentListFilter filter = AgentListFilter.All, string? search = null, string? lang = null)
    {
        // Other markets' agents are only listed by name on screen (R03-02), which is nothing to take away in a file.
        var rows = (await AgentEndpoints.RowsAsync(db, MarketScope.For(http.User), clock.Today, filter, search)).Where(a => !a.Limited).ToList();
        return await FileAsync("Agent", "agents", filter.ToString(), search, lang, http.User, clock, audit, rows,
            [
                new("agent", a => a.FullName),
                new("country", a => a.Country),
                new("city", a => a.City),
                new("market", a => a.Market is not { } m ? null : Lang(lang) switch { "ar" => m.NameAr, "tr" => m.NameTr, _ => m.NameEn }),
                new("owner", a => a.Owner?.Name),
                new("status", a => Word(a.Status.ToString(), lang)),
                new("students", a => a.StudentCount),
                new("missingReceipts", a => a.MissingReceipts),
                new("pendingReview", a => a.PendingReview),
            ]);
    }

    private static async Task<FileContentHttpResult> ApplicationsAsync(
        HttpContext http, EverestDbContext db, CompanyClock clock, AuditLog audit,
        ApplicationStage? stage = null, string? search = null, string? lang = null)
    {
        var rows = await ApplicationEndpoints.RowsAsync(db, MarketScope.For(http.User), stage, search);
        return await FileAsync("Application", "applications", stage?.ToString() ?? "Open", search, lang, http.User, clock, audit, rows,
            [
                new("code", a => a.Code),
                new("student", a => a.Student.Name),
                new("studentCode", a => a.StudentCode),
                new("university", a => a.University.Name),
                new("program", a => a.Program.Name),
                new("degree", a => Word(a.Degree.ToString(), lang)),
                new("language", a => Word(a.Language.ToString(), lang)),
                new("intake", a => $"{Word(a.IntakeTerm.ToString(), lang)} {a.IntakeYear}"),
                new("stage", a => Word(a.Stage.ToString(), lang)),
                new("since", a => clock.DayOf(a.StageChangedAt)),
                new("agent", a => a.Agent?.Name),
            ]);
    }

    private static async Task<FileContentHttpResult> FileAsync<T>(
        string entityType, string table, string filter, string? search, string? lang, ClaimsPrincipal user, CompanyClock clock, AuditLog audit,
        IReadOnlyList<T> rows, IReadOnlyList<ExportColumn<T>> columns)
    {
        var searched = !string.IsNullOrWhiteSpace(search);
        var file = ExportSheet.Write(table, filter, searched, user.FindFirst(EverestClaims.FullName)?.Value ?? "", clock.LocalNow, Lang(lang), rows, columns);
        // Not what was searched for: it can be a passport or a phone number.
        await audit.WriteAsync(AuditActions.Export, entityType, details: new { rows = rows.Count, filter, searched });
        return TypedResults.File(
            file, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"everest-{table}-{clock.Today:yyyy-MM-dd}.xlsx");
    }
}
