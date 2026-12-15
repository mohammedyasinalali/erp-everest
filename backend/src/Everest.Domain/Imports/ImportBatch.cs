using Everest.Domain.Common;

namespace Everest.Domain.Imports;

/// <summary>What an import brings in. Only students for now; the other old files follow their modules.</summary>
public enum ImportKind
{
    Students,
}

/// <summary>
/// One Excel file imported once (R05-05, R08-01: the same file can't be imported twice). Keeps the counts and
/// every row set aside for review, untouched, so nothing in the old file is lost or guessed.
/// </summary>
public class ImportBatch : Entity
{
    private readonly List<ImportReviewRow> _reviewRows = [];

    public ImportKind Kind { get; private set; }

    public string FileName { get; private set; } = null!;

    /// <summary>SHA-256 of the file: the same bytes are refused a second time.</summary>
    public string FileHash { get; private set; } = null!;

    public string Sheet { get; private set; } = null!;

    public Guid ImportedById { get; private set; }

    /// <summary>When the import ran: kept apart from any time recorded in the old file.</summary>
    public DateTimeOffset ImportedAt { get; private set; }

    public int Created { get; private set; }

    public int Matched { get; private set; }

    public int AlreadyImported { get; private set; }

    public IReadOnlyCollection<ImportReviewRow> ReviewRows => _reviewRows;

    private ImportBatch()
    {
    }

    public ImportBatch(ImportKind kind, string fileName, string fileHash, string sheet, Guid importedById, DateTimeOffset at)
    {
        Kind = kind;
        FileName = Guard.Required(fileName, nameof(FileName));
        FileHash = Guard.Required(fileHash, nameof(FileHash));
        Sheet = Guard.Required(sheet, nameof(Sheet));
        ImportedById = importedById;
        ImportedAt = at;
    }

    public void Count(int created, int matched, int alreadyImported)
    {
        Created = created;
        Matched = matched;
        AlreadyImported = alreadyImported;
    }

    public void SetAside(int rowNumber, string? legacyCode, string reason, Dictionary<string, string> values) =>
        _reviewRows.Add(new ImportReviewRow(this, rowNumber, legacyCode, reason, values));
}

/// <summary>A row of the old file that wasn't imported because something needs a person to look at it.</summary>
public class ImportReviewRow : Entity
{
    public Guid BatchId { get; private set; }

    public ImportBatch Batch { get; private set; } = null!;

    /// <summary>The row number in the Excel sheet, as the person sees it.</summary>
    public int RowNumber { get; private set; }

    public string? LegacyCode { get; private set; }

    /// <summary>Why it was set aside: a short code the screens translate (e.g. passport_taken).</summary>
    public string Reason { get; private set; } = null!;

    /// <summary>The row exactly as it was in the file, by column title.</summary>
    public Dictionary<string, string> Values { get; private set; } = [];

    private ImportReviewRow()
    {
    }

    internal ImportReviewRow(ImportBatch batch, int rowNumber, string? legacyCode, string reason, Dictionary<string, string> values)
    {
        Batch = batch;
        BatchId = batch.Id;
        RowNumber = rowNumber;
        LegacyCode = legacyCode;
        Reason = reason;
        Values = values;
    }
}
