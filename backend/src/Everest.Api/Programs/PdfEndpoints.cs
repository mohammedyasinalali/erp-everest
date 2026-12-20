using Everest.Api.Auth;
using Everest.Api.Common;
using Everest.Infrastructure.Files;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using static Everest.Api.Programs.ProgramText;

namespace Everest.Api.Programs;

internal static class PdfEndpoints
{
    public static RouteGroupBuilder MapProgramPdfEndpoint(this RouteGroupBuilder programs)
    {
        programs.MapGet("/pdf", PdfAsync);
        return programs;
    }

    /// <summary>
    /// The filtered catalog as a PDF. An agent's file carries their logo (Everest's when they have
    /// none) and contact details; staff get the company's.
    /// </summary>
    private static async Task<Results<FileContentHttpResult, ProblemHttpResult>> PdfAsync(
        [AsParameters] ProgramFilter filter,
        HttpContext http,
        EverestDbContext db,
        IFileStorage storage,
        IConfiguration configuration,
        CompanyClock clock,
        string? lang = null)
    {
        if (ProgramQueries.Check(filter) is { } problem)
        {
            return problem;
        }

        var query = ProgramQueries.Apply(db.Programs.AsNoTracking().Include(p => p.University), filter);
        var programs = await query.Take(ProgramsPdf.MaxRows + 1).ToListAsync();
        if (programs.Count > ProgramsPdf.MaxRows)
        {
            return TypedResults.Problem(
                title: $"At most {ProgramsPdf.MaxRows} programs per PDF. Narrow the filters.",
                statusCode: StatusCodes.Status400BadRequest,
                extensions: new Dictionary<string, object?> { ["code"] = "too_many_rows" });
        }

        var logos = new Dictionary<Guid, byte[]>();
        foreach (var university in programs.Select(p => p.University).Where(u => u.LogoFileId is not null).DistinctBy(u => u.Id))
        {
            if (await LogoEndpoints.ReadAsync(db, storage, university.LogoFileId) is { } bytes)
            {
                logos[university.Id] = bytes;
            }
        }

        PdfBranding branding;
        if (http.User.AgentId() is { } agentId)
        {
            var agent = await db.Agents.AsNoTracking().SingleAsync(a => a.Id == agentId);
            branding = new PdfBranding(
                await LogoEndpoints.ReadAsync(db, storage, agent.LogoFileId) ?? await LogoEndpoints.CompanyLogoAsync(db, storage),
                agent.FullName, agent.Email, agent.Phone);
        }
        else
        {
            branding = new PdfBranding(
                await LogoEndpoints.CompanyLogoAsync(db, storage),
                configuration["Company:Name"] ?? "Everest Education",
                Blank(configuration["Company:Email"]),
                Blank(configuration["Company:Phone"]));
        }

        lang = Lang(lang);
        var summary = await SummaryAsync(filter, db, lang);
        var pdf = ProgramsPdf.Render(
            programs.Select(p => ProgramQueries.ToRow(p, withNotes: false)).ToList(), logos, branding, summary, clock.Today, lang);
        return TypedResults.File(pdf, "application/pdf", $"everest-programs-{clock.Today:yyyy-MM-dd}.pdf");
    }

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;

    /// <summary>"Degree: Bachelor · Language: English · City: Istanbul", in the PDF's language.</summary>
    private static async Task<string> SummaryAsync(ProgramFilter f, EverestDbContext db, string lang)
    {
        var parts = new List<string>();
        void Add(string key, IEnumerable<string>? values)
        {
            var list = values?.ToList();
            if (list is { Count: > 0 })
            {
                parts.Add($"{Word(key, lang)}: {string.Join(", ", list)}");
            }
        }

        if (f.University is { Length: > 0 } ids)
        {
            Add("university", await db.Universities.Where(u => ids.Contains(u.Id)).OrderBy(u => u.Name).Select(u => u.Name).ToListAsync());
        }

        Add("degree", f.Degree?.Select(d => DegreeName(d, lang)));
        Add("language", f.Language?.Select(l => LanguageName(l, lang)));
        Add("major", f.Major);
        Add("country", f.Country);
        Add("city", f.City);
        Add("status", f.Status?.Select(s => StatusName(s, lang)));
        if (f.Currency is { } currency && (f.PriceFrom is not null || f.PriceTo is not null))
        {
            Add("price", [$"{(f.PriceFrom is { } a ? Money(a, currency) : "")} – {(f.PriceTo is { } b ? Money(b, currency) : "")}"]);
        }

        Add("thesis", f.Thesis is { } t ? [YesNo(t, lang)] : null);
        Add("distance", f.Distance is { } d ? [YesNo(d, lang)] : null);
        Add("evening", f.Evening is { } e ? [YesNo(e, lang)] : null);
        Add("search", string.IsNullOrWhiteSpace(f.Search) ? null : [f.Search.Trim()]);
        return parts.Count == 0 ? Word("all", lang) : string.Join(" · ", parts);
    }
}
