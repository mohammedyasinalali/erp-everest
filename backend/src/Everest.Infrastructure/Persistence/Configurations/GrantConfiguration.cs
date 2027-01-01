using Everest.Domain.Applications;
using Everest.Domain.Grants;
using Everest.Domain.Partners;
using Everest.Domain.Treasury;
using Everest.Domain.Universities;
using Everest.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Everest.Infrastructure.Persistence.Configurations;

internal sealed class GrantConfiguration : IEntityTypeConfiguration<Grant>
{
    public void Configure(EntityTypeBuilder<Grant> builder)
    {
        builder.ToTable("grants", t =>
        {
            t.HasCheckConstraint("ck_grants_nominal_value", "nominal_value > 0");
            t.HasCheckConstraint("ck_grants_cash_cost", "cash_cost >= 0");
            t.HasCheckConstraint("ck_grants_valuation", "valuation IS NULL OR valuation > 0");
        });
        builder.Property(g => g.Source).HasEnumAsString();
        builder.Property(g => g.Status).HasEnumAsString();
        builder.Property(g => g.WithdrawnFor).HasEnumAsString();
        builder.Property(g => g.Currency).HasConversion<string>().HasMaxLength(3);
        builder.Property(g => g.NominalValue).HasPrecision(18, 2);
        builder.Property(g => g.CashCost).HasPrecision(18, 2);
        builder.Property(g => g.Valuation).HasPrecision(18, 2);
        builder.Property(g => g.MarketPrice).HasPrecision(18, 2);
        builder.Property(g => g.LossFloor).HasPrecision(18, 2);
        builder.Property(g => g.SwapDifference).HasPrecision(18, 2);
        builder.Property(g => g.SourceReference).HasMaxLength(Grant.MaxTextLength);
        builder.Property(g => g.Faculties).HasMaxLength(Grant.MaxTextLength);
        builder.Property(g => g.Exceptions).HasMaxLength(Grant.MaxTextLength);
        builder.Property(g => g.Language).HasMaxLength(Grant.MaxTextLength);
        builder.Property(g => g.Note).HasMaxLength(Grant.MaxNoteLength);
        builder.Property(g => g.LossNote).HasMaxLength(Grant.MaxNoteLength);
        builder.Property(g => g.LegacyRef).HasMaxLength(Grant.MaxLegacyRefLength);
        builder.Property<uint>("RowVersion").IsRowVersion();
        builder.HasIndex(g => g.Number).IsUnique();
        // A grant of the opening stock comes in from the old records once (R08-01).
        builder.HasIndex(g => g.LegacyRef).IsUnique().HasFilter("legacy_ref IS NOT NULL");
        builder.HasIndex(g => g.Status);
        // A collection is received as one grant; a swap carries it over to the next, which is why it isn't unique.
        builder.HasIndex(g => g.CommissionCollectionId);
        builder.HasOne<University>().WithMany().HasForeignKey(g => g.UniversityId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Partner>().WithMany().HasForeignKey(g => g.PartnerId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Agreement>().WithMany().HasForeignKey(g => g.AgreementId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<CommissionCollection>().WithMany().HasForeignKey(g => g.CommissionCollectionId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Grant>().WithMany().HasForeignKey(g => g.ReplacesId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Grant>().WithMany().HasForeignKey(g => g.ReplacedById).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(g => g.CreatedById).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(g => g.ValuedById).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(g => g.LossApprovedById).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class GrantAttemptConfiguration : IEntityTypeConfiguration<GrantAttempt>
{
    public void Configure(EntityTypeBuilder<GrantAttempt> builder)
    {
        builder.ToTable("grant_attempts");
        builder.Property(a => a.Outcome).HasEnumAsString();
        builder.Property(a => a.Note).HasMaxLength(Grant.MaxNoteLength);
        builder.Property<uint>("RowVersion").IsRowVersion();
        // One waits at a time, whatever two people do at once.
        builder.HasIndex(a => a.GrantId).IsUnique().HasFilter("outcome = 'Waiting'");
        builder.HasOne<Grant>().WithMany().HasForeignKey(a => a.GrantId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<GrantSale>().WithMany().HasForeignKey(a => a.SaleId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<StudentApplication>().WithMany().HasForeignKey(a => a.ApplicationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(a => a.RecordedById).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class GrantSaleConfiguration : IEntityTypeConfiguration<GrantSale>
{
    public void Configure(EntityTypeBuilder<GrantSale> builder)
    {
        builder.ToTable("grant_sales", t =>
        {
            t.HasCheckConstraint("ck_grant_sales_price", "price > 0");
            t.HasCheckConstraint("ck_grant_sales_direct_costs", "direct_costs >= 0");
        });
        builder.Ignore(s => s.Result);
        builder.Property(s => s.Kind).HasEnumAsString();
        builder.Property(s => s.Buyer).HasEnumAsString();
        builder.Property(s => s.Status).HasEnumAsString();
        builder.Property(s => s.Issuance).HasEnumAsString();
        builder.Property(s => s.CancelledFor).HasEnumAsString();
        builder.Property(s => s.Currency).HasConversion<string>().HasMaxLength(3);
        builder.Property(s => s.Price).HasPrecision(18, 2);
        builder.Property(s => s.Capital).HasPrecision(18, 2);
        builder.Property(s => s.DirectCosts).HasPrecision(18, 2);
        builder.Property(s => s.Refund).HasPrecision(18, 2);
        builder.Property(s => s.BuyerName).HasMaxLength(Grant.MaxTextLength);
        builder.Property(s => s.DocumentRef).HasMaxLength(Grant.MaxTextLength);
        builder.Property(s => s.Note).HasMaxLength(Grant.MaxNoteLength);
        builder.Property(s => s.CancelReason).HasMaxLength(Grant.MaxNoteLength);
        builder.Property<uint>("RowVersion").IsRowVersion();
        // A grant is sold once: at most one active sale on it, whatever two people do at the same time (R06-03).
        builder.HasIndex(s => s.GrantId).IsUnique().HasFilter("status = 'Active'");
        builder.HasIndex(s => s.SoldOn);
        builder.HasOne<Grant>().WithMany().HasForeignKey(s => s.GrantId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Grant>().WithMany().HasForeignKey(s => s.OriginalGrantId).OnDelete(DeleteBehavior.Restrict);
        // The buyer is an agent or a student, so it has no single foreign key.
        builder.HasIndex(s => new { s.Buyer, s.BuyerId });
        builder.HasOne<StudentApplication>().WithMany().HasForeignKey(s => s.ApplicationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Obligation>().WithMany().HasForeignKey(s => s.ObligationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(s => s.SellerId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(s => s.LossApprovedById).OnDelete(DeleteBehavior.Restrict);
    }
}
