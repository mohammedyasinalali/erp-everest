using Everest.Domain.Students;
using Everest.Domain.Treasury;
using Everest.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Everest.Infrastructure.Persistence.Configurations;

internal sealed class StudentServiceConfiguration : IEntityTypeConfiguration<StudentService>
{
    public void Configure(EntityTypeBuilder<StudentService> builder)
    {
        builder.ToTable("student_services", t =>
        {
            t.HasCheckConstraint("ck_student_services_cost", "cost >= 0");
            t.HasCheckConstraint("ck_student_services_price", "price >= 0");
        });
        builder.Ignore(s => s.IsFree);
        builder.Ignore(s => s.Net);
        builder.Property(s => s.Kind).HasEnumAsString();
        builder.Property(s => s.Status).HasEnumAsString();
        builder.Property(s => s.Currency).HasConversion<string>().HasMaxLength(3);
        builder.Property(s => s.Cost).HasPrecision(18, 2);
        builder.Property(s => s.Price).HasPrecision(18, 2);
        builder.Property(s => s.Description).HasMaxLength(StudentService.MaxTextLength);
        builder.Property(s => s.Note).HasMaxLength(StudentService.MaxTextLength);
        builder.Property<uint>("RowVersion").IsRowVersion();
        builder.HasIndex(s => s.StudentId);
        builder.HasIndex(s => s.EnrollmentId);
        builder.HasIndex(s => s.ObligationId).IsUnique();
        builder.HasOne<Student>().WithMany().HasForeignKey(s => s.StudentId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Enrollment>().WithMany().HasForeignKey(s => s.EnrollmentId).OnDelete(DeleteBehavior.SetNull);
        builder.HasOne<Obligation>().WithMany().HasForeignKey(s => s.ObligationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(s => s.AssignedToId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(s => s.CreatedById).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class DocumentCustodyConfiguration : IEntityTypeConfiguration<DocumentCustody>
{
    public void Configure(EntityTypeBuilder<DocumentCustody> builder)
    {
        builder.ToTable("document_custody", t =>
        {
            t.HasCheckConstraint("ck_document_custody_return_due", "return_due IS NULL OR return_due >= received_on");
            t.HasCheckConstraint("ck_document_custody_returned_on", "returned_on IS NULL OR returned_on >= received_on");
        });
        builder.Ignore(d => d.Held);
        builder.Property(d => d.Item).HasMaxLength(StudentService.MaxTextLength);
        builder.Property(d => d.Note).HasMaxLength(StudentService.MaxTextLength);
        builder.Property<uint>("RowVersion").IsRowVersion();
        builder.HasIndex(d => d.StudentId);
        builder.HasOne<Student>().WithMany().HasForeignKey(d => d.StudentId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(d => d.HeldById).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class InstallmentFundingConfiguration : IEntityTypeConfiguration<InstallmentFunding>
{
    public void Configure(EntityTypeBuilder<InstallmentFunding> builder)
    {
        builder.ToTable("installment_fundings", t =>
        {
            t.HasCheckConstraint("ck_installment_fundings_parts", "student_share >= 0 AND cashback >= 0 AND advance >= 0");
            t.HasCheckConstraint("ck_installment_fundings_advance_due", "advance = 0 OR advance_due_on IS NOT NULL");
        });
        builder.Property(f => f.Currency).HasConversion<string>().HasMaxLength(3);
        builder.Property(f => f.StudentShare).HasPrecision(18, 2);
        builder.Property(f => f.Cashback).HasPrecision(18, 2);
        builder.Property(f => f.Advance).HasPrecision(18, 2);
        builder.Property(f => f.Guarantors).HasMaxLength(InstallmentFunding.MaxTextLength);
        builder.Property(f => f.Note).HasMaxLength(InstallmentFunding.MaxTextLength);
        builder.Property<uint>("RowVersion").IsRowVersion();
        // One split per installment.
        builder.HasIndex(f => f.InstallmentId).IsUnique();
        builder.HasIndex(f => f.EnrollmentId);
        builder.HasIndex(f => f.StudentId);
        builder.HasIndex(f => f.AdvanceObligationId).IsUnique();
        builder.HasOne<Installment>().WithMany().HasForeignKey(f => f.InstallmentId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Enrollment>().WithMany().HasForeignKey(f => f.EnrollmentId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Student>().WithMany().HasForeignKey(f => f.StudentId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Obligation>().WithMany().HasForeignKey(f => f.AdvanceObligationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Everest.Domain.Files.StoredFile>().WithMany().HasForeignKey(f => f.AgreementFileId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(f => f.ResponsibleId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(f => f.CreatedById).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class SourceDisputeConfiguration : IEntityTypeConfiguration<Everest.Domain.Applications.SourceDispute>
{
    public void Configure(EntityTypeBuilder<Everest.Domain.Applications.SourceDispute> builder)
    {
        builder.ToTable("source_disputes");
        builder.Ignore(d => d.IsOpen);
        builder.Ignore(d => d.Incumbent);
        builder.Ignore(d => d.Winner);
        builder.Ignore(d => d.Authority);
        builder.Property(d => d.Status).HasEnumAsString();
        builder.Property(d => d.Note).HasMaxLength(Everest.Domain.Applications.SourceDispute.MaxTextLength);
        builder.Property(d => d.Decision).HasMaxLength(Everest.Domain.Applications.SourceDispute.MaxTextLength);
        builder.Property<uint>("RowVersion").IsRowVersion();
        builder.HasMany(d => d.Claims).WithOne().HasForeignKey(c => c.DisputeId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(d => d.Claims).UsePropertyAccessMode(PropertyAccessMode.Field);
        // At most one open dispute per application; a settled one stays on record.
        builder.HasIndex(d => d.ApplicationId).IsUnique().HasFilter("status = 'Open'");
        builder.HasOne<Everest.Domain.Applications.StudentApplication>().WithMany().HasForeignKey(d => d.ApplicationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(d => d.OpenedById).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(d => d.ResolvedById).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class SourceClaimConfiguration : IEntityTypeConfiguration<Everest.Domain.Applications.SourceClaim>
{
    public void Configure(EntityTypeBuilder<Everest.Domain.Applications.SourceClaim> builder)
    {
        builder.ToTable("source_claims", t =>
            t.HasCheckConstraint("ck_source_claims_claimant", "(agent_id IS NULL) <> (consultant_id IS NULL)"));
        builder.Ignore(c => c.ClaimantId);
        builder.Property(c => c.Kind).HasEnumAsString();
        builder.Property(c => c.Evidence).HasMaxLength(Everest.Domain.Applications.SourceDispute.MaxTextLength);
        builder.HasIndex(c => c.DisputeId);
        builder.HasOne<Everest.Domain.Agents.Agent>().WithMany().HasForeignKey(c => c.AgentId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(c => c.ConsultantId).OnDelete(DeleteBehavior.Restrict);
    }
}
