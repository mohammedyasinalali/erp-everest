using Everest.Domain.Applications;
using Everest.Domain.Students;
using Everest.Domain.Universities;
using Everest.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Everest.Infrastructure.Persistence.Configurations;

internal sealed class StudentApplicationConfiguration : IEntityTypeConfiguration<StudentApplication>
{
    public void Configure(EntityTypeBuilder<StudentApplication> builder)
    {
        builder.ToTable("applications", t =>
        {
            t.HasCheckConstraint("ck_applications_cancel_reason", "stage <> 'Cancelled' OR cancel_reason IS NOT NULL");
            t.HasCheckConstraint("ck_applications_registered", "stage NOT IN ('FinalAcceptance', 'Completed') OR enrollment_id IS NOT NULL");
        });
        // The student's code and the application's number among theirs (EVR-00013-2), set by the applications_code
        // trigger, which counts under a lock on the student so two made at once never share a number.
        builder.Property(a => a.Code).HasMaxLength(20)
            .HasDefaultValueSql("''")
            .ValueGeneratedOnAdd();
        builder.HasIndex(a => a.Code).IsUnique();
        builder.Property(a => a.Stage).HasEnumAsString();
        builder.Property(a => a.IntakeTerm).HasEnumAsString();
        builder.Property(a => a.VisaStatus).HasEnumAsString();
        builder.Property(a => a.StageNote).HasMaxLength(2000);
        builder.Property(a => a.VisaNote).HasMaxLength(500);
        builder.Property(a => a.CancelReason).HasMaxLength(500);
        builder.Property(a => a.RouteNote).HasMaxLength(1000);
        builder.HasOne(a => a.Agreement).WithMany().HasForeignKey(a => a.AgreementId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Everest.Infrastructure.Identity.ApplicationUser>().WithMany().HasForeignKey(a => a.RouteSetById)
            .OnDelete(DeleteBehavior.Restrict);
        builder.MapMoney(a => a.Fee, "fee");
        // Two people moving the same application at once: only one wins.
        builder.Property<uint>("Version").IsRowVersion();

        builder.HasOne(a => a.Student).WithMany().HasForeignKey(a => a.StudentId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(a => a.University).WithMany().HasForeignKey(a => a.UniversityId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(a => a.Program).WithMany().HasForeignKey(a => a.ProgramId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(a => a.Enrollment).WithOne().HasForeignKey<StudentApplication>(a => a.EnrollmentId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(a => a.EnrollmentId).IsUnique();
        builder.HasOne<Everest.Domain.Agents.Agent>().WithMany().HasForeignKey(a => a.AgentId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(a => new { a.AgentId, a.Stage });
        builder.HasIndex(a => new { a.Stage, a.StageChangedAt });

        // Only one open application per student and university at a time.
        builder.HasIndex(a => new { a.StudentId, a.UniversityId })
            .IsUnique()
            .HasFilter("stage IN ('Submitted', 'MissingPapers', 'PreliminaryAcceptance', 'PaymentUnderReview')")
            .HasDatabaseName("ux_applications_one_open_per_university");

        builder.HasMany(a => a.History).WithOne().HasForeignKey(h => h.ApplicationId).OnDelete(DeleteBehavior.Restrict);
        builder.Navigation(a => a.History).UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.HasMany(a => a.Files).WithOne().HasForeignKey(f => f.ApplicationId).OnDelete(DeleteBehavior.Restrict);
        builder.Navigation(a => a.Files).UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.Ignore(a => a.IsOpen);
        builder.Ignore(a => a.IsRegistered);
        builder.Ignore(a => a.IsClosed);
        builder.Ignore(a => a.NextStages);
    }
}

internal sealed class ApplicationStageChangeConfiguration : IEntityTypeConfiguration<ApplicationStageChange>
{
    public void Configure(EntityTypeBuilder<ApplicationStageChange> builder)
    {
        builder.ToTable("application_stage_changes");
        builder.Property(h => h.From).HasConversion<string>().HasMaxLength(32);
        builder.Property(h => h.To).HasEnumAsString();
        builder.Property(h => h.Note).HasMaxLength(2000);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(h => h.ById).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(h => new { h.ApplicationId, h.At });
    }
}

internal sealed class ApplicationFileConfiguration : IEntityTypeConfiguration<ApplicationFile>
{
    public void Configure(EntityTypeBuilder<ApplicationFile> builder)
    {
        builder.ToTable("application_files");
        builder.Property(f => f.Kind).HasEnumAsString();
        builder.HasOne(f => f.File).WithMany().HasForeignKey(f => f.FileId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(f => f.FileId).IsUnique();
        builder.HasIndex(f => f.ApplicationId);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(f => f.UploadedById).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class StudentFileConfiguration : IEntityTypeConfiguration<StudentFile>
{
    public void Configure(EntityTypeBuilder<StudentFile> builder)
    {
        builder.ToTable("student_files");
        builder.Property(f => f.Kind).HasEnumAsString();
        builder.HasOne(f => f.Student).WithMany().HasForeignKey(f => f.StudentId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(f => f.File).WithMany().HasForeignKey(f => f.FileId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(f => f.FileId).IsUnique();
        builder.HasIndex(f => f.StudentId);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(f => f.UploadedById).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Everest.Domain.Agents.Agent>().WithMany().HasForeignKey(f => f.AgentId).OnDelete(DeleteBehavior.Restrict);
    }
}
