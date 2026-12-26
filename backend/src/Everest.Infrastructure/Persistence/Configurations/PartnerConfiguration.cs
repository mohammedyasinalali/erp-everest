using Everest.Domain.Partners;
using Everest.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Everest.Infrastructure.Persistence.Configurations;

internal sealed class PartnerConfiguration : IEntityTypeConfiguration<Partner>
{
    public void Configure(EntityTypeBuilder<Partner> builder)
    {
        builder.ToTable("partners", t =>
            t.HasCheckConstraint("ck_partners_university", "(kind = 'University') = (university_id IS NOT NULL)"));
        builder.Property(p => p.Name).HasMaxLength(200);
        builder.Property(p => p.Kind).HasEnumAsString();
        builder.Property(p => p.Country).HasMaxLength(100);
        builder.Property(p => p.Contact).HasMaxLength(300);
        builder.Property(p => p.Notes).HasMaxLength(2000);
        builder.HasIndex(p => p.Name);

        // A university is one partner.
        builder.HasOne(p => p.University).WithMany().HasForeignKey(p => p.UniversityId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(p => p.UniversityId).IsUnique().HasFilter("university_id IS NOT NULL");
        builder.Ignore(p => p.ActiveAgreement);

        builder.HasMany(p => p.Agreements).WithOne(a => a.Partner).HasForeignKey(a => a.PartnerId).OnDelete(DeleteBehavior.Restrict);
        builder.Navigation(p => p.Agreements).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class AgreementConfiguration : IEntityTypeConfiguration<Agreement>
{
    public void Configure(EntityTypeBuilder<Agreement> builder)
    {
        builder.ToTable("agreements", t =>
        {
            t.HasCheckConstraint("ck_agreements_rate", "rate >= 0 AND (rate_kind <> 'Percent' OR rate <= 100)");
            t.HasCheckConstraint("ck_agreements_dates", "ends_on IS NULL OR ends_on >= effective_from - 1");
        });
        builder.Property(a => a.Status).HasEnumAsString();
        builder.Property(a => a.EffectiveBasis).HasEnumAsString();
        builder.Property(a => a.Currency).HasConversion<string>().HasMaxLength(3);
        builder.Property(a => a.Base).HasEnumAsString();
        builder.Property(a => a.RateKind).HasEnumAsString();
        builder.Property(a => a.Rate).HasPrecision(18, 2);
        builder.Property(a => a.Collection).HasEnumAsString();
        builder.Property(a => a.Rules).HasJsonList();
        builder.Property(a => a.Discounts).HasJsonList();
        builder.Property(a => a.Conditions).HasJsonList();
        builder.Property(a => a.UniversityIds).HasJsonList();
        builder.Property(a => a.Exceptions).HasMaxLength(2000);
        builder.Property(a => a.Notes).HasMaxLength(2000);
        builder.Property<uint>("RowVersion").IsRowVersion();

        builder.HasIndex(a => new { a.PartnerId, a.Version }).IsUnique();
        // One draft per partner. Only a draft can be put in force, and its row version stops two people doing it
        // at once, so there is also only ever one version in force.
        builder.HasIndex(a => a.PartnerId).IsUnique().HasFilter("status = 'Draft'").HasDatabaseName("ux_agreements_one_draft");
        builder.HasIndex(a => new { a.PartnerId, a.Status });
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(a => a.ActivatedById).OnDelete(DeleteBehavior.Restrict);
    }
}
