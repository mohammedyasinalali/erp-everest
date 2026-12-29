using Everest.Domain.Operations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Everest.Infrastructure.Persistence.Configurations;

internal sealed class BackupRunConfiguration : IEntityTypeConfiguration<BackupRun>
{
    public void Configure(EntityTypeBuilder<BackupRun> builder)
    {
        // Written by deploy/backup.sh with plain SQL: keep the column names in step with it.
        builder.ToTable("backup_runs");
        builder.Property(r => r.Kind).HasEnumAsString();
        builder.Property(r => r.FileName).HasMaxLength(200);
        builder.Property(r => r.Detail).HasMaxLength(BackupRun.MaxDetailLength);
        builder.HasIndex(r => new { r.Kind, r.FinishedAt });
    }
}
