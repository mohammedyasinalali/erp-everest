using Everest.Domain.Documents;
using Everest.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Everest.Infrastructure.Persistence.Configurations;

internal sealed class DocumentConfiguration : IEntityTypeConfiguration<Document>
{
    public void Configure(EntityTypeBuilder<Document> builder)
    {
        builder.ToTable("documents", t =>
        {
            t.HasCheckConstraint(
                "ck_documents_party",
                """
                CASE category
                    WHEN 'Employee' THEN employee_id IS NOT NULL AND university_id IS NULL AND party_name IS NULL
                    WHEN 'University' THEN university_id IS NOT NULL AND employee_id IS NULL AND party_name IS NULL
                    WHEN 'Company' THEN party_name IS NOT NULL AND employee_id IS NULL AND university_id IS NULL
                    WHEN 'Handover' THEN party_name IS NOT NULL AND employee_id IS NULL AND university_id IS NULL
                    WHEN 'CompanyInfo' THEN party_name IS NULL AND employee_id IS NULL AND university_id IS NULL
                    ELSE FALSE
                END
                """);
            t.HasCheckConstraint(
                "ck_documents_archive",
                "(archived_at IS NULL) = (archived_by_id IS NULL) AND (archived_at IS NULL) = (archive_reason IS NULL)");
        });
        builder.Property(d => d.Category).HasEnumAsString();
        builder.Property(d => d.Title).HasMaxLength(200);
        builder.Property(d => d.PartyName).HasMaxLength(200);
        builder.Property(d => d.ArchiveReason).HasMaxLength(500);
        builder.Property<uint>("Version").IsRowVersion();
        builder.HasOne(d => d.Employee).WithMany().HasForeignKey(d => d.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(d => d.University).WithMany().HasForeignKey(d => d.UniversityId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(d => d.ArchivedById).OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(d => d.Versions).WithOne(v => v.Document).HasForeignKey(v => v.DocumentId).OnDelete(DeleteBehavior.Restrict);
        builder.Navigation(d => d.Versions).UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.Ignore(d => d.Current);
        builder.Ignore(d => d.IsArchived);
    }
}

internal sealed class DocumentVersionConfiguration : IEntityTypeConfiguration<DocumentVersion>
{
    public void Configure(EntityTypeBuilder<DocumentVersion> builder)
    {
        builder.ToTable("document_versions", t =>
            t.HasCheckConstraint("ck_document_versions_dates", "ends_on IS NULL OR ends_on >= starts_on"));
        builder.HasOne(v => v.File).WithMany().HasForeignKey(v => v.FileId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(v => v.UploadedById).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(v => new { v.DocumentId, v.Number }).IsUnique();
        builder.HasIndex(v => v.FileId).IsUnique();
        builder.HasIndex(v => v.EndsOn);
    }
}

internal sealed class DocumentIndexRowConfiguration : IEntityTypeConfiguration<DocumentIndexRow>
{
    public void Configure(EntityTypeBuilder<DocumentIndexRow> builder)
    {
        builder.HasNoKey().ToView("document_index");
        builder.Property(r => r.Category).HasEnumAsString();
    }
}
