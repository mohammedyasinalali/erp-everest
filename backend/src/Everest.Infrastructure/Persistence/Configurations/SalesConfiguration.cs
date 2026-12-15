using Everest.Domain.Applications;
using Everest.Domain.Sales;
using Everest.Domain.Universities;
using Everest.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Everest.Infrastructure.Persistence.Configurations;

internal sealed class LeadConfiguration : IEntityTypeConfiguration<Lead>
{
    public void Configure(EntityTypeBuilder<Lead> builder)
    {
        builder.ToTable("leads", t => t.HasCheckConstraint(
            "ck_leads_converted", "(status = 'Converted') = (student_id IS NOT NULL)"));
        builder.Property(l => l.FullName).HasMaxLength(200);
        builder.Property(l => l.Phone).HasMaxLength(40);
        builder.Property(l => l.Source).HasEnumAsString();
        builder.Property(l => l.Status).HasEnumAsString();
        builder.Property(l => l.Interest).HasMaxLength(500);
        builder.Property(l => l.BroadcastRef).HasMaxLength(100);
        builder.Property(l => l.ReferrerName).HasMaxLength(200);
        builder.Property(l => l.LostReason).HasMaxLength(500);
        builder.Property<uint>("RowVersion").IsRowVersion();
        builder.Ignore(l => l.IsAttributed);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(l => l.ConsultantId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(l => l.CreatedById).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(l => l.Student).WithMany().HasForeignKey(l => l.StudentId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(l => l.ReferrerStudent).WithMany().HasForeignKey(l => l.ReferrerStudentId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(l => l.Offer).WithOne(o => o.Lead).HasForeignKey<Offer>(o => o.LeadId).OnDelete(DeleteBehavior.Cascade);
        builder.HasMany(l => l.Notes).WithOne().HasForeignKey(n => n.LeadId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(l => l.Notes).UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.HasIndex(l => new { l.ConsultantId, l.Status });
        builder.HasIndex(l => l.FollowUpOn);
        builder.HasIndex(l => l.StudentId);
    }
}

internal sealed class LeadNoteConfiguration : IEntityTypeConfiguration<LeadNote>
{
    public void Configure(EntityTypeBuilder<LeadNote> builder)
    {
        builder.ToTable("lead_notes");
        builder.Property(n => n.Text).HasMaxLength(2000);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(n => n.ById).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class OfferConfiguration : IEntityTypeConfiguration<Offer>
{
    public void Configure(EntityTypeBuilder<Offer> builder)
    {
        builder.ToTable("offers", t =>
        {
            t.HasCheckConstraint("ck_offers_prices",
                "final_price > 0 AND final_price <= base_price AND first_price > 0 AND minimum_price <= base_price AND cashback >= 0 AND cashback < final_price");
        });
        builder.Property(o => o.Currency).HasConversion<string>().HasMaxLength(3);
        builder.Property(o => o.BasePrice).HasPrecision(18, 2);
        builder.Property(o => o.MinimumPrice).HasPrecision(18, 2);
        builder.Property(o => o.FirstPrice).HasPrecision(18, 2);
        builder.Property(o => o.FinalPrice).HasPrecision(18, 2);
        builder.Property(o => o.Cashback).HasPrecision(18, 2);
        builder.Property(o => o.Exception).HasMaxLength(1000);
        builder.Property(o => o.DecisionNote).HasMaxLength(1000);
        builder.Property(o => o.Status).HasEnumAsString();
        builder.Property<uint>("RowVersion").IsRowVersion();
        builder.Ignore(o => o.Discount);
        builder.Ignore(o => o.NeedsApproval);
        builder.HasIndex(o => o.LeadId).IsUnique();
        builder.HasIndex(o => o.Status);
        builder.HasIndex(o => o.ApplicationId);
        builder.HasOne<UniversityProgram>().WithMany().HasForeignKey(o => o.ProgramId).OnDelete(DeleteBehavior.SetNull);
        builder.HasOne<StudentApplication>().WithMany().HasForeignKey(o => o.ApplicationId).OnDelete(DeleteBehavior.SetNull);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(o => o.OfferedById).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(o => o.DecidedById).OnDelete(DeleteBehavior.Restrict);
    }
}
