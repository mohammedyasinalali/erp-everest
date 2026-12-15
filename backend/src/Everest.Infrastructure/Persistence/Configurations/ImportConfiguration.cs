using System.Text.Json;
using Everest.Domain.Imports;
using Everest.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Everest.Infrastructure.Persistence.Configurations;

internal sealed class ImportBatchConfiguration : IEntityTypeConfiguration<ImportBatch>
{
    public void Configure(EntityTypeBuilder<ImportBatch> builder)
    {
        builder.ToTable("import_batches");
        builder.Property(b => b.Kind).HasEnumAsString();
        builder.Property(b => b.FileName).HasMaxLength(260);
        builder.Property(b => b.FileHash).HasMaxLength(64).IsFixedLength();
        builder.Property(b => b.Sheet).HasMaxLength(100);

        // The same file can't be imported twice (R05-05, R08-01).
        builder.HasIndex(b => new { b.Kind, b.FileHash }).IsUnique();
        builder.HasIndex(b => b.ImportedAt);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(b => b.ImportedById).OnDelete(DeleteBehavior.Restrict);

        builder.HasMany(b => b.ReviewRows).WithOne(r => r.Batch).HasForeignKey(r => r.BatchId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(b => b.ReviewRows).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class ImportReviewRowConfiguration : IEntityTypeConfiguration<ImportReviewRow>
{
    public void Configure(EntityTypeBuilder<ImportReviewRow> builder)
    {
        builder.ToTable("import_review_rows");
        builder.Property(r => r.LegacyCode).HasMaxLength(50);
        builder.Property(r => r.Reason).HasMaxLength(40);
        builder.Property(r => r.Values)
            .HasColumnType("jsonb")
            .HasConversion(
                v => JsonSerializer.Serialize(v, (JsonSerializerOptions?)null),
                v => JsonSerializer.Deserialize<Dictionary<string, string>>(v, (JsonSerializerOptions?)null) ?? new())
            .Metadata.SetValueComparer(new ValueComparer<Dictionary<string, string>>(
                (a, b) => a!.Count == b!.Count && !a.Except(b).Any(),
                v => v.Aggregate(0, (h, kv) => HashCode.Combine(h, kv.Key.GetHashCode(), kv.Value.GetHashCode())),
                v => new Dictionary<string, string>(v)));
        builder.HasIndex(r => new { r.BatchId, r.RowNumber });
    }
}
