using Everest.Domain.Agents;
using Everest.Domain.Files;
using Everest.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Everest.Infrastructure.Persistence.Configurations;

internal sealed class AgentConfiguration : IEntityTypeConfiguration<Agent>
{
    public void Configure(EntityTypeBuilder<Agent> builder)
    {
        builder.ToTable("agents", t => t.HasCheckConstraint(
            "ck_agents_contract_dates",
            "contract_ends_on IS NULL OR contract_starts_on IS NULL OR contract_ends_on >= contract_starts_on"));
        builder.Property(a => a.FullName).HasMaxLength(200);
        builder.Property(a => a.Country).HasMaxLength(100);
        builder.Property(a => a.City).HasMaxLength(100);
        builder.Property(a => a.Phone).HasMaxLength(40);
        builder.Property(a => a.Email).HasMaxLength(254);
        builder.Property(a => a.Notes).HasMaxLength(4000);
        builder.Property(a => a.Status).HasEnumAsString();
        builder.HasIndex(a => a.Status);
        builder.HasIndex(a => a.FullName);
        builder.HasOne<StoredFile>().WithMany().HasForeignKey(a => a.LogoFileId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class AgentDocumentConfiguration : IEntityTypeConfiguration<AgentDocument>
{
    public void Configure(EntityTypeBuilder<AgentDocument> builder)
    {
        builder.ToTable("agent_documents");
        builder.Property(d => d.Title).HasMaxLength(200);
        builder.Property(d => d.Type).HasEnumAsString();
        builder.HasOne(d => d.Agent).WithMany().HasForeignKey(d => d.AgentId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(d => d.File).WithMany().HasForeignKey(d => d.FileId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(d => d.UploadedById).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(d => d.FileId).IsUnique();
    }
}
