using Everest.Domain.Documents;
using Everest.Infrastructure.Persistence;

namespace Everest.Api.Documents;

internal static class DocumentQueries
{
    private const int MaxSearchWords = 8;

    /// <summary>Employee contracts are for Human Resources only.</summary>
    public static IQueryable<DocumentIndexRow> VisibleTo(this IQueryable<DocumentIndexRow> rows, bool isHr) =>
        isHr ? rows : rows.Where(r => r.Category != DocumentCategory.Employee);

    /// <summary>Every word must appear, in any order. Spelling variants match (see <see cref="EverestDbContext.Normalize"/>).</summary>
    public static IQueryable<DocumentIndexRow> Matching(this IQueryable<DocumentIndexRow> rows, string? search)
    {
        var words = (search ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Take(MaxSearchWords);
        foreach (var word in words)
        {
            rows = rows.Where(r => r.SearchText.Contains(EverestDbContext.Normalize(word)));
        }

        return rows;
    }

    public static IQueryable<DocumentIndexRow> InState(this IQueryable<DocumentIndexRow> rows, DocumentState? state, DateOnly today)
    {
        var limit = today.AddDays(DocumentStates.WarningDays);
        return state switch
        {
            DocumentState.Open => rows.Where(r => r.EndsOn == null),
            DocumentState.Ended => rows.Where(r => r.EndsOn < today),
            DocumentState.EndingSoon => rows.Where(r => r.EndsOn >= today && r.EndsOn <= limit),
            DocumentState.Active => rows.Where(r => r.EndsOn > limit),
            _ => rows,
        };
    }

    /// <summary>Ending soon, ended, active, then open; the nearest end date first.</summary>
    public static IQueryable<DocumentIndexRow> MostUrgentFirst(this IQueryable<DocumentIndexRow> rows, DateOnly today)
    {
        var limit = today.AddDays(DocumentStates.WarningDays);
        return rows
            .OrderBy(r => r.EndsOn == null ? 3 : r.EndsOn < today ? 1 : r.EndsOn <= limit ? 0 : 2)
            .ThenBy(r => r.EndsOn)
            .ThenBy(r => r.Title)
            .ThenBy(r => r.Id);
    }

    public static DocumentItem ToItem(this DocumentIndexRow row, DateOnly today) => new(
        row.Source, row.Id, row.Category, row.Title, row.Party, row.StartsOn, row.EndsOn,
        DocumentStates.Of(row.EndsOn, today), row.EndsOn?.DayNumber - today.DayNumber);
}
