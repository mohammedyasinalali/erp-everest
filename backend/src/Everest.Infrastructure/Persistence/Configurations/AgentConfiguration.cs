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
        builder.ToTable("agents", t =>
        {
            t.HasCheckConstraint(
                "ck_agents_contract_dates",
                "contract_ends_on IS NULL OR contract_starts_on IS NULL OR contract_ends_on >= contract_starts_on");
            t.HasCheckConstraint("ck_agents_parent", "parent_id <> id");
        });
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
        builder.HasOne(a => a.Market).WithMany().HasForeignKey(a => a.MarketId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(a => a.OwnerId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(a => a.OwnerId);
        builder.HasOne(a => a.Parent).WithMany().HasForeignKey(a => a.ParentId).OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(a => a.Owners).WithOne().HasForeignKey(o => o.AgentId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(a => a.Owners).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class MarketConfiguration : IEntityTypeConfiguration<Market>
{
    public void Configure(EntityTypeBuilder<Market> builder)
    {
        builder.ToTable("markets");
        builder.Property(m => m.NameAr).HasMaxLength(100);
        builder.Property(m => m.NameEn).HasMaxLength(100);
        builder.Property(m => m.NameTr).HasMaxLength(100);
        builder.HasIndex(m => m.NameAr).IsUnique();
        builder.HasIndex(m => m.NameEn).IsUnique();
        builder.HasIndex(m => m.NameTr).IsUnique();
    }
}

internal sealed class UserMarketConfiguration : IEntityTypeConfiguration<UserMarket>
{
    public void Configure(EntityTypeBuilder<UserMarket> builder)
    {
        builder.ToTable("user_markets");
        builder.HasKey(m => new { m.UserId, m.MarketId });
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(m => m.UserId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Market>().WithMany().HasForeignKey(m => m.MarketId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class AgentOwnerPeriodConfiguration : IEntityTypeConfiguration<AgentOwnerPeriod>
{
    public void Configure(EntityTypeBuilder<AgentOwnerPeriod> builder)
    {
        builder.ToTable("agent_owner_periods", t => t.HasCheckConstraint(
            "ck_agent_owner_periods_dates", "ended_at IS NULL OR ended_at >= started_at"));
        builder.Property(o => o.Reason).HasMaxLength(1000);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(o => o.OwnerId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(o => o.ApprovedById).OnDelete(DeleteBehavior.Restrict);

        // One current owner per agent.
        builder.HasIndex(o => o.AgentId).IsUnique().HasFilter("ended_at IS NULL").HasDatabaseName("ux_agent_owner_periods_current");
        builder.HasIndex(o => o.OwnerId);
    }
}

internal sealed class AgentTransferConfiguration : IEntityTypeConfiguration<AgentTransfer>
{
    public void Configure(EntityTypeBuilder<AgentTransfer> builder)
    {
        builder.ToTable("agent_transfers");
        builder.Property(t => t.Reason).HasMaxLength(1000);
        builder.Property(t => t.ReviewNote).HasMaxLength(1000);
        builder.Property(t => t.Status).HasEnumAsString();
        builder.HasOne(t => t.Agent).WithMany().HasForeignKey(t => t.AgentId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(t => t.FromOwnerId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(t => t.ToOwnerId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(t => t.RequestedById).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(t => t.ReviewedById).OnDelete(DeleteBehavior.Restrict);

        // One open request per agent at a time.
        builder.HasIndex(t => t.AgentId).IsUnique().HasFilter("status = 'Pending'").HasDatabaseName("ux_agent_transfers_one_pending");
        builder.Property<uint>("Version").IsRowVersion();
    }
}

internal sealed class AgentContactConfiguration : IEntityTypeConfiguration<AgentContact>
{
    public void Configure(EntityTypeBuilder<AgentContact> builder)
    {
        builder.ToTable("agent_contacts");
        builder.Property(c => c.FullName).HasMaxLength(200);
        builder.Property(c => c.JobTitle).HasMaxLength(100);
        builder.Property(c => c.Phone).HasMaxLength(40);
        builder.Property(c => c.Email).HasMaxLength(254);
        builder.HasOne<Agent>().WithMany().HasForeignKey(c => c.AgentId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class AgentRateConfiguration : IEntityTypeConfiguration<AgentRate>
{
    public void Configure(EntityTypeBuilder<AgentRate> builder)
    {
        builder.ToTable("agent_rates", t =>
        {
            t.HasCheckConstraint("ck_agent_rates_value", "value > 0 AND (kind = 'Fixed' OR value <= 100)");
            t.HasCheckConstraint("ck_agent_rates_currency", "(kind = 'Fixed') = (currency IS NOT NULL)");
            t.HasCheckConstraint("ck_agent_rates_days", "ends_on IS NULL OR ends_on >= starts_on");
            t.HasCheckConstraint("ck_agent_rates_program", "program_id IS NULL OR university_id IS NOT NULL");
        });
        builder.Property(r => r.Kind).HasEnumAsString();
        builder.Property(r => r.Currency).HasEnumAsString();
        builder.Property(r => r.Value).HasPrecision(18, 2);
        builder.Property(r => r.Note).HasMaxLength(AgentRate.MaxNoteLength);
        builder.Ignore(r => r.Specificity);
        builder.HasIndex(r => r.AgentId);
        builder.HasOne<Agent>().WithMany().HasForeignKey(r => r.AgentId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Everest.Domain.Universities.University>().WithMany().HasForeignKey(r => r.UniversityId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Everest.Domain.Universities.UniversityProgram>().WithMany().HasForeignKey(r => r.ProgramId).OnDelete(DeleteBehavior.Restrict);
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
