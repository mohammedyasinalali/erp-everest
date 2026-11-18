using Everest.Domain.Universities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Everest.Infrastructure.Persistence.Configurations;

internal sealed class UniversityConfiguration : IEntityTypeConfiguration<University>
{
    public void Configure(EntityTypeBuilder<University> builder)
    {
        builder.ToTable("universities");
        builder.Property(u => u.Name).HasMaxLength(200);
        builder.Property(u => u.Country).HasMaxLength(100);
        builder.Property(u => u.City).HasMaxLength(100);
        builder.HasIndex(u => u.Name).IsUnique();
    }
}
