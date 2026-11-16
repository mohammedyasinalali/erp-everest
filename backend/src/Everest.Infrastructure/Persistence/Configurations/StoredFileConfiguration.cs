using Everest.Domain.Files;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Everest.Infrastructure.Persistence.Configurations;

internal sealed class StoredFileConfiguration : IEntityTypeConfiguration<StoredFile>
{
    public void Configure(EntityTypeBuilder<StoredFile> builder)
    {
        builder.ToTable("stored_files", t => t.HasCheckConstraint("ck_stored_files_size", "size_bytes > 0"));
        builder.Property(f => f.FileName).HasMaxLength(255);
        builder.Property(f => f.ContentType).HasMaxLength(127);
        builder.Property(f => f.StorageKey).HasMaxLength(512);
        builder.HasIndex(f => f.StorageKey).IsUnique();
    }
}
