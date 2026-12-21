using Everest.Domain.Partners;
using Everest.Domain.Treasury;
using Everest.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Everest.Infrastructure.Persistence.Configurations;

internal sealed class PartnerCommissionConfiguration : IEntityTypeConfiguration<PartnerCommission>
{
    public void Configure(EntityTypeBuilder<PartnerCommission> builder)
    {
        builder.ToTable("partner_commissions", t =>
        {
            t.HasCheckConstraint("ck_partner_commissions_amounts", "gross >= 0 AND tax >= 0 AND bonus >= 0 AND tax <= gross + bonus");
            t.HasCheckConstraint("ck_partner_commissions_confirmed", "confirmed_amount IS NULL OR confirmed_amount > 0");
        });
        builder.Property(c => c.Currency).HasConversion<string>().HasMaxLength(3);
        builder.Property(c => c.Calculated).HasPrecision(18, 2);
        builder.Property(c => c.Gross).HasPrecision(18, 2);
        builder.Property(c => c.Tax).HasPrecision(18, 2);
        builder.Property(c => c.Bonus).HasPrecision(18, 2);
        builder.Property(c => c.ConfirmedAmount).HasPrecision(18, 2);
        builder.Property(c => c.ReducedFrom).HasPrecision(18, 2);
        builder.Property(c => c.ExceptionReason).HasMaxLength(1000);
        builder.Property(c => c.ConfirmNote).HasMaxLength(1000);
        builder.Property(c => c.InvoiceNumber).HasMaxLength(64);
        builder.Property(c => c.Status).HasEnumAsString();
        builder.Property(c => c.Required).HasJsonList();
        builder.Property(c => c.MetConditions).HasJsonList();
        builder.Property<uint>("RowVersion").IsRowVersion();
        builder.Ignore(c => c.Total);
        builder.Ignore(c => c.Entitlement);
        builder.Ignore(c => c.CollectedTotal);
        builder.Ignore(c => c.Losses);
        builder.Ignore(c => c.Outstanding);
        builder.Ignore(c => c.Net);
        builder.Ignore(c => c.OpenClaim);
        builder.Ignore(c => c.IsConfirmed);
        builder.Ignore(c => c.NeedsReconfirmation);

        // One commission per application: rerouting reprices it rather than opening another.
        builder.HasIndex(c => c.ApplicationId).IsUnique();
        builder.HasIndex(c => c.Status);
        builder.HasOne(c => c.Application).WithMany().HasForeignKey(c => c.ApplicationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(c => c.Agreement).WithMany().HasForeignKey(c => c.AgreementId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(c => c.EnteredById).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(c => c.ConfirmedById).OnDelete(DeleteBehavior.Restrict);

        builder.HasMany(c => c.Collections).WithOne().HasForeignKey(c => c.CommissionId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(c => c.Collections).UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.HasMany(c => c.Claims).WithOne().HasForeignKey(c => c.CommissionId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(c => c.Claims).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class CommissionCollectionConfiguration : IEntityTypeConfiguration<CommissionCollection>
{
    public void Configure(EntityTypeBuilder<CommissionCollection> builder)
    {
        builder.ToTable("commission_collections", t => t.HasCheckConstraint("ck_commission_collections_amount", "amount > 0"));
        builder.Property(c => c.Kind).HasEnumAsString();
        builder.Property(c => c.Amount).HasPrecision(18, 2);
        builder.Property(c => c.Note).HasMaxLength(1000);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(c => c.RecordedById).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(c => c.ReversedById).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<CashMovement>().WithMany().HasForeignKey(c => c.MovementId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class CommissionClaimConfiguration : IEntityTypeConfiguration<CommissionClaim>
{
    public void Configure(EntityTypeBuilder<CommissionClaim> builder)
    {
        builder.ToTable("commission_claims", t => t.HasCheckConstraint("ck_commission_claims_loss", "approved_loss IS NULL OR approved_loss > 0"));
        builder.Property(c => c.Reason).HasEnumAsString();
        builder.Property(c => c.StatusBefore).HasEnumAsString();
        builder.Property(c => c.Decision).HasEnumAsString();
        builder.Property(c => c.Details).HasMaxLength(2000);
        builder.Property(c => c.DecisionNote).HasMaxLength(2000);
        builder.Property(c => c.ApprovedLoss).HasPrecision(18, 2);
        // At most one open claim per commission.
        builder.HasIndex(c => c.CommissionId).IsUnique().HasFilter("decision IS NULL").HasDatabaseName("ux_commission_claims_one_open");
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(c => c.OpenedById).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(c => c.DecidedById).OnDelete(DeleteBehavior.Restrict);
    }
}
