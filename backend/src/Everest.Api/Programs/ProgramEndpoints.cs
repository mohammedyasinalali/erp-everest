using Everest.Api.Auth;
using Everest.Api.Common;
using Everest.Api.Students;
using Everest.Domain.Common;
using Everest.Domain.Universities;
using Everest.Infrastructure.Identity;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Everest.Api.Programs;

/// <summary>
/// The university fees catalog: agents and staff browse it; those with <see cref="Permissions.ManagePrograms"/> keep it.
/// </summary>
internal static class ProgramEndpoints
{
    public const int PageSize = 50;

    public static RouteGroupBuilder MapProgramEndpoints(this IEndpointRouteBuilder api)
    {
        var programs = api.MapGroup("/programs").WithTags("Programs").RequireAuthorization(Policies.StaffOrAgent);
        programs.MapGet("/", ListAsync);
        programs.MapGet("/filters", FilterOptionsAsync);
        var keep = Policies.For(Permissions.ManagePrograms);
        programs.MapPost("/", CreateAsync).RequireAuthorization(keep);
        programs.MapPut("/{id:guid}", UpdateAsync).RequireAuthorization(keep);
        programs.MapDelete("/{id:guid}", DeleteAsync).RequireAuthorization(keep);
        return programs;
    }

    private static async Task<Results<Ok<ProgramPage>, ProblemHttpResult>> ListAsync(
        [AsParameters] ProgramFilter filter, HttpContext http, EverestDbContext db, int page = 1)
    {
        if (ProgramQueries.Check(filter) is { } problem)
        {
            return problem;
        }

        // Beyond this the offset would overflow; such a page is just empty (same as the documents list).
        page = Math.Clamp(page, 1, 100_000);
        var query = ProgramQueries.Apply(db.Programs.AsNoTracking().Include(p => p.University), filter);
        var total = await query.CountAsync();
        var items = await query.Skip((page - 1) * PageSize).Take(PageSize).ToListAsync();
        var staff = http.User.IsStaff();
        return TypedResults.Ok(new ProgramPage(items.Select(p => ProgramQueries.ToRow(p, staff)).ToList(), total, page, PageSize));
    }

    private static async Task<Ok<ProgramFilterOptions>> FilterOptionsAsync(EverestDbContext db)
    {
        var used = db.Programs.AsNoTracking();
        return TypedResults.Ok(new ProgramFilterOptions(
            await used.Select(p => new { p.UniversityId, p.University.Name }).Distinct()
                .OrderBy(u => u.Name).Select(u => new NamedRef(u.UniversityId, u.Name)).ToListAsync(),
            await used.Select(p => p.Name).Distinct().OrderBy(n => n).ToListAsync(),
            await used.Select(p => p.University.Country).Distinct().OrderBy(c => c).ToListAsync(),
            await used.Where(p => p.University.City != null).Select(p => p.University.City!).Distinct().OrderBy(c => c).ToListAsync(),
            (await used.Select(p => p.Degree).Distinct().ToListAsync()).Order().ToList(),
            (await used.Select(p => p.Language).Distinct().ToListAsync()).Order().ToList()));
    }

    private static async Task<Results<Created<ProgramRow>, ValidationProblem, ProblemHttpResult>> CreateAsync(
        SaveProgramInput input, EverestDbContext db)
    {
        var university = await db.Universities.SingleOrDefaultAsync(u => u.Id == input.UniversityId);
        if (university is null)
        {
            return Problems.Validation("universityId", "University not found.");
        }

        UniversityProgram program;
        try
        {
            program = new UniversityProgram(university, input.Name, input.Degree, input.Language, input.Fees);
            Apply(program, university, input);
        }
        catch (DomainException ex)
        {
            return Problems.Validation("program", ex);
        }

        db.Programs.Add(program);
        if (await SaveAsync(db) is { } conflict)
        {
            return conflict;
        }

        return TypedResults.Created($"/api/programs/{program.Id}", ProgramQueries.ToRow(program, withNotes: true));
    }

    private static async Task<Results<Ok<ProgramRow>, NotFound, ValidationProblem, ProblemHttpResult>> UpdateAsync(
        Guid id, SaveProgramInput input, EverestDbContext db)
    {
        var program = await db.Programs.SingleOrDefaultAsync(p => p.Id == id);
        if (program is null)
        {
            return TypedResults.NotFound();
        }

        var university = await db.Universities.SingleOrDefaultAsync(u => u.Id == input.UniversityId);
        if (university is null)
        {
            return Problems.Validation("universityId", "University not found.");
        }

        try
        {
            Apply(program, university, input);
        }
        catch (DomainException ex)
        {
            return Problems.Validation("program", ex);
        }

        if (await SaveAsync(db) is { } conflict)
        {
            return conflict;
        }

        return TypedResults.Ok(ProgramQueries.ToRow(program, withNotes: true));
    }

    private static async Task<Results<NoContent, NotFound, ProblemHttpResult>> DeleteAsync(Guid id, EverestDbContext db)
    {
        if (await db.Programs.SingleOrDefaultAsync(p => p.Id == id) is not { } program)
        {
            return TypedResults.NotFound();
        }

        if (await db.Applications.AnyAsync(a => a.ProgramId == id))
        {
            return Problems.Conflict("in_use", "Students applied to this program, so it stays.");
        }

        if (await db.AgentRates.AnyAsync(r => r.ProgramId == id))
        {
            return Problems.Conflict("in_agent_rates", "An agent's commission table names this program, so it stays.");
        }

        // Through EF, so the activity log keeps what was deleted (R10-03).
        db.Programs.Remove(program);
        await db.SaveChangesAsync();
        return TypedResults.NoContent();
    }

    internal static void Apply(UniversityProgram program, University university, SaveProgramInput i) =>
        program.Update(university, i.Name, i.Faculty, i.Degree, i.Language, i.LanguageNote, i.Fees, i.Thesis,
            i.Distance, i.Evening, i.Status, i.DurationYears, i.AcademicYear, i.Notes);

    internal static bool IsDuplicate(DbUpdateException ex) =>
        ex.InnerException is PostgresException { ConstraintName: "ux_programs_identity" };

    private static async Task<ProblemHttpResult?> SaveAsync(EverestDbContext db)
    {
        try
        {
            await db.SaveChangesAsync();
            return null;
        }
        catch (DbUpdateException ex) when (IsDuplicate(ex))
        {
            return Problems.Conflict("duplicate_program", "This program is already in the catalog.");
        }
    }
}
