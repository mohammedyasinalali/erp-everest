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
                    WHEN 'Receipt' THEN party_name IS NULL AND employee_id IS NULL AND university_id IS NULL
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
        builder.HasMany(d => d.Links).WithOne(l => l.Document).HasForeignKey(l => l.DocumentId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(d => d.Links).UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.Property(d => d.Number).UseIdentityAlwaysColumn();
        builder.HasIndex(d => d.Number).IsUnique();
        builder.Property(d => d.Department).HasEnumAsString();
        builder.Ignore(d => d.Code);
        builder.Ignore(d => d.Current);
        builder.Ignore(d => d.IsArchived);
    }
}

internal sealed class DocumentVersionConfiguration : IEntityTypeConfiguration<DocumentVersion>
{
    public void Configure(EntityTypeBuilder<DocumentVersion> builder)
    {
        builder.ToTable("document_versions", t =>
        {
            t.HasCheckConstraint("ck_document_versions_dates", "ends_on IS NULL OR ends_on >= starts_on");
            // An uploaded file, or a link to where it is kept: never both, never neither.
            t.HasCheckConstraint("ck_document_versions_source", "(file_id IS NULL) <> (external_url IS NULL)");
        });
        builder.Property(v => v.ExternalUrl).HasMaxLength(DocumentVersion.MaxUrlLength);
        builder.HasOne(v => v.File).WithMany().HasForeignKey(v => v.FileId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(v => v.UploadedById).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(v => new { v.DocumentId, v.Number }).IsUnique();
        builder.HasIndex(v => v.FileId).IsUnique();
        builder.HasIndex(v => v.EndsOn);
    }
}

internal sealed class DocumentLinkConfiguration : IEntityTypeConfiguration<DocumentLink>
{
    public void Configure(EntityTypeBuilder<DocumentLink> builder)
    {
        builder.ToTable("document_links");
        builder.Property(l => l.Kind).HasEnumAsString();
        builder.HasIndex(l => new { l.DocumentId, l.Kind, l.TargetId }).IsUnique();
        builder.HasIndex(l => new { l.Kind, l.TargetId });
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(l => l.CreatedById).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class DocumentGrantConfiguration : IEntityTypeConfiguration<DocumentGrant>
{
    public void Configure(EntityTypeBuilder<DocumentGrant> builder)
    {
        builder.ToTable("document_grants");
        builder.Property(g => g.Reason).HasMaxLength(DocumentGrant.MaxReasonLength);
        builder.HasIndex(g => new { g.UserId, g.EndsAt });
        builder.HasIndex(g => g.DocumentId);
        builder.HasOne<Document>().WithMany().HasForeignKey(g => g.DocumentId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(g => g.UserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(g => g.GrantedById).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(g => g.RevokedById).OnDelete(DeleteBehavior.Restrict);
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
