using Everest.Domain.Common;

namespace Everest.Domain.Operations;

public enum BackupRunKind
{
    /// <summary>The daily copy of the database and the uploaded files.</summary>
    Backup,

    /// <summary>A backup restored into a separate database and checked there, without touching the live data (R10-04).</summary>
    RestoreTest,
}

/// <summary>
/// One run of the backup job or of its restore test, written by the job itself (deploy/backup.sh). The app only reads
/// them, to show when each last succeeded.
/// </summary>
public class BackupRun : Entity
{
    public const int MaxDetailLength = 2000;

    public BackupRunKind Kind { get; private set; }

    public DateTimeOffset StartedAt { get; private set; }

    public DateTimeOffset FinishedAt { get; private set; }

    public bool Succeeded { get; private set; }

    /// <summary>The backup file made or tested.</summary>
    public string? FileName { get; private set; }

    /// <summary>What was checked, or what went wrong.</summary>
    public string? Detail { get; private set; }

    private BackupRun()
    {
    }

    public BackupRun(BackupRunKind kind, DateTimeOffset startedAt, DateTimeOffset finishedAt, bool succeeded, string? fileName, string? detail)
    {
        Kind = kind;
        StartedAt = startedAt;
        FinishedAt = finishedAt;
        Succeeded = succeeded;
        FileName = Guard.Optional(fileName);
        Detail = Guard.Optional(detail);
    }
}
