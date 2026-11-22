using Everest.Api.Common;
using Everest.Domain.Universities;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Programs;

internal static class ProgramQueries
{
    /// <summary>Returns a 400 problem when the filter can't be applied, otherwise null.</summary>
    public static ProblemHttpResult? Check(ProgramFilter f)
    {
        if ((f.PriceFrom is not null || f.PriceTo is not null) && f.Currency is null)
        {
            return TypedResults.Problem(
                title: "Choose a currency for the price range.", statusCode: StatusCodes.Status400BadRequest,
                extensions: new Dictionary<string, object?> { ["code"] = "currency_required" });
        }

        if (f.PriceFrom > f.PriceTo || f.PriceFrom < 0)
        {
            return TypedResults.Problem(
                title: "The price range is invalid.", statusCode: StatusCodes.Status400BadRequest,
                extensions: new Dictionary<string, object?> { ["code"] = "invalid_price_range" });
        }

        return null;
    }

    public static IQueryable<UniversityProgram> Apply(IQueryable<UniversityProgram> q, ProgramFilter f)
    {
        if (f.Degree is { Length: > 0 } degrees)
        {
            q = q.Where(p => degrees.Contains(p.Degree));
        }

        if (f.Language is { Length: > 0 } languages)
        {
            q = q.Where(p => languages.Contains(p.Language));
        }

        if (f.University is { Length: > 0 } universities)
        {
            q = q.Where(p => universities.Contains(p.UniversityId));
        }

        if (f.Major is { Length: > 0 } majors)
        {
            q = q.Where(p => majors.Contains(p.Name));
        }

        if (f.Country is { Length: > 0 } countries)
        {
            q = q.Where(p => countries.Contains(p.University.Country));
        }

        if (f.City is { Length: > 0 } cities)
        {
            q = q.Where(p => p.University.City != null && cities.Contains(p.University.City));
        }

        if (f.Status is { Length: > 0 } statuses)
        {
            q = q.Where(p => statuses.Contains(p.Status));
        }

        if (f.Currency is { } currency)
        {
            q = q.Where(p => p.Currency == currency);
        }

        // Same rule as UniversityProgram.EffectiveFee, in SQL.
        if (f.PriceFrom is { } from)
        {
            q = q.Where(p => (p.AdvancePaymentFee ?? p.AnnualFee) >= from);
        }

        if (f.PriceTo is { } to)
        {
            q = q.Where(p => (p.AdvancePaymentFee ?? p.AnnualFee) <= to);
        }

        if (f.Thesis is { } thesis)
        {
            q = q.Where(p => p.Thesis == thesis);
        }

        if (f.Distance is { } distance)
        {
            q = q.Where(p => p.Distance == distance);
        }

        if (f.Evening is { } evening)
        {
            q = q.Where(p => p.Evening == evening);
        }

        if (!string.IsNullOrWhiteSpace(f.Search))
        {
            var pattern = Students.StudentViews.LikePattern(f.Search);
            q = q.Where(p =>
                EF.Functions.ILike(p.Name, pattern)
                || EF.Functions.ILike(p.Faculty!, pattern)
                || EF.Functions.ILike(p.University.Name, pattern));
        }

        return q.OrderBy(p => p.University.Name).ThenBy(p => p.Name).ThenBy(p => p.Degree).ThenBy(p => p.Language);
    }

    public static ProgramRow ToRow(UniversityProgram p, bool withNotes) => new(
        p.Id,
        p.UniversityId,
        p.University.Name,
        p.University.LogoFileId is not null,
        p.University.Country,
        p.University.City,
        p.Name,
        p.Faculty,
        p.Degree,
        p.Language,
        p.LanguageNote,
        p.Currency,
        p.AnnualFee,
        p.AdvancePaymentFee,
        p.PrepSchoolFee,
        p.Deposit,
        p.FeesNote,
        p.Thesis,
        p.Distance,
        p.Evening,
        p.Status,
        p.DurationYears,
        p.AcademicYear,
        withNotes ? p.Notes : null);
}
