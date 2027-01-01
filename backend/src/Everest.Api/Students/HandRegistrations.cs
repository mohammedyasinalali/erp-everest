using Everest.Api.Common;
using Everest.Api.Treasury;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Everest.Api.Students;

/// <summary>
/// A registration added by hand, with no application behind it, is an old one from before this system kept the books:
/// it is dated before the day they opened (R01-02). From that day a registration comes from an application, which
/// carries its papers, its route and its approvals.
/// </summary>
internal static class HandRegistrations
{
    /// <summary>The day a hand-added registration is dated before: the day the books opened. Null while they aren't open.</summary>
    public static Task<DateOnly?> BeforeAsync(EverestDbContext db) => TreasuryBooks.OpenedOnAsync(db);

    /// <summary>Why a registration can't be entered by hand with this date, or null.</summary>
    public static async Task<ValidationProblem?> DateProblemAsync(EverestDbContext db, DateOnly enrolledOn) =>
        await BeforeAsync(db) is { } opened && enrolledOn >= opened
            ? Problems.Validation(
                "enrolledOn",
                $"A registration entered by hand is an old one, dated before {opened:yyyy-MM-dd}, the day the books opened. A new one comes from an application.")
            : null;
}
