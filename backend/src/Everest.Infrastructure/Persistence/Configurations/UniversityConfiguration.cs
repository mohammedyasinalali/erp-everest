using Everest.Domain.Files;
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
        builder.HasOne<StoredFile>().WithMany().HasForeignKey(u => u.LogoFileId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class UniversityProgramConfiguration : IEntityTypeConfiguration<UniversityProgram>
{
    public void Configure(EntityTypeBuilder<UniversityProgram> builder)
    {
        builder.ToTable("programs", t =>
        {
            t.HasCheckConstraint("ck_programs_annual_fee", "annual_fee > 0");
            t.HasCheckConstraint("ck_programs_advance", "advance_payment_fee IS NULL OR advance_payment_fee <= annual_fee");
            t.HasCheckConstraint("ck_programs_thesis", "thesis IS NULL OR degree = 'Master'");
        });
        builder.HasOne(p => p.University).WithMany().HasForeignKey(p => p.UniversityId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(p => p.Name).HasMaxLength(200);
        builder.Property(p => p.Faculty).HasMaxLength(200);
        builder.Property(p => p.LanguageNote).HasMaxLength(40);
        builder.Property(p => p.FeesNote).HasMaxLength(300);
        builder.Property(p => p.AcademicYear).HasMaxLength(20);
        builder.Property(p => p.Notes).HasMaxLength(2000);
        builder.Property(p => p.Degree).HasEnumAsString();
        builder.Property(p => p.Language).HasEnumAsString();
        builder.Property(p => p.Status).HasEnumAsString();
        builder.Property(p => p.Currency).HasConversion<string>().HasMaxLength(3);
        builder.Property(p => p.AnnualFee).HasPrecision(12, 2);
        builder.Property(p => p.AdvancePaymentFee).HasPrecision(12, 2);
        builder.Property(p => p.PrepSchoolFee).HasPrecision(12, 2);
        builder.Property(p => p.Deposit).HasPrecision(12, 2);
        builder.Property(p => p.DurationYears).HasPrecision(3, 1);
        builder.Ignore(p => p.EffectiveFee);
        builder.Ignore(p => p.Fees);
        builder.Ignore(p => p.MinimumPrice);
        builder.Property(p => p.SalesFloor).HasPrecision(12, 2);
        // The unique "same program" index is an expression index (lower(name), coalesce(thesis)),
        // created in the AddProgramsAndLogos migration as ux_programs_identity.
        builder.HasIndex(p => p.UniversityId);
        builder.HasIndex(p => p.Degree);
        builder.HasIndex(p => p.Language);
        builder.HasIndex(p => p.Status);
    }
}
