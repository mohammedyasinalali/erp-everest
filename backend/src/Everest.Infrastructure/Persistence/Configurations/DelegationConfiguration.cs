using Everest.Domain.Access;
using Everest.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Everest.Infrastructure.Persistence.Configurations;

internal sealed class DelegationConfiguration : IEntityTypeConfiguration<Delegation>
{
    public void Configure(EntityTypeBuilder<Delegation> builder)
    {
        builder.ToTable("delegations", t => t.HasCheckConstraint("ck_delegations_period", "ends_at > starts_at"));
        builder.Ignore(d => d.Code);
        builder.Property(d => d.Number).UseIdentityAlwaysColumn();
        builder.HasIndex(d => d.Number).IsUnique();
        builder.Property(d => d.Status).HasEnumAsString();
        builder.Property(d => d.Reason).HasMaxLength(Delegation.MaxTextLength);
        builder.Property(d => d.DecisionNote).HasMaxLength(Delegation.MaxTextLength);
        builder.Property<uint>("RowVersion").IsRowVersion();
        // Read on every request of the delegate: what is in force for them now.
        builder.HasIndex(d => new { d.DelegateId, d.Status, d.EndsAt });
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(d => d.DelegatorId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(d => d.DelegateId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(d => d.DecidedById).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(d => d.RevokedById).OnDelete(DeleteBehavior.Restrict);
    }
}
