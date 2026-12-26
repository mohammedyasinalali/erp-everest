using Everest.Domain.Access;
using Everest.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Everest.Infrastructure.Persistence.Configurations;

internal sealed class ExtraPermissionConfiguration : IEntityTypeConfiguration<ExtraPermission>
{
    public void Configure(EntityTypeBuilder<ExtraPermission> builder)
    {
        builder.Property(p => p.Permission).HasMaxLength(100);
        builder.Property<uint>("RowVersion").IsRowVersion();
        // Read on every request of the employee; one in force per permission.
        builder.HasIndex(p => new { p.UserId, p.Permission }).IsUnique().HasFilter("revoked_at IS NULL");
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(p => p.UserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(p => p.GrantedById).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(p => p.RevokedById).OnDelete(DeleteBehavior.Restrict);
    }
}
