using Everest.Domain.Agents;
using Everest.Domain.Students;
using Everest.Domain.Tasks;
using Everest.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Everest.Infrastructure.Persistence.Configurations;

internal sealed class WorkTaskConfiguration : IEntityTypeConfiguration<WorkTask>
{
    public void Configure(EntityTypeBuilder<WorkTask> builder)
    {
        builder.ToTable("tasks", t =>
        {
            t.HasCheckConstraint("ck_tasks_one_subject", "student_id IS NULL OR agent_id IS NULL");
            t.HasCheckConstraint("ck_tasks_completed", "(status = 'Open') = (completed_at IS NULL)");
        });
        builder.Property(t => t.Title).HasMaxLength(200);
        builder.Property(t => t.Description).HasMaxLength(2000);
        builder.Property(t => t.ReturnNote).HasMaxLength(500);
        builder.Property(t => t.Department).HasEnumAsString();
        builder.Property(t => t.Priority).HasEnumAsString();
        builder.Property(t => t.Status).HasEnumAsString();
        // Two people finishing or approving the same task at once can't both win.
        builder.Property<uint>("Version").IsRowVersion();
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(t => t.AssigneeId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(t => t.CreatedById).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(t => t.CompletedById).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(t => t.ApprovedById).OnDelete(DeleteBehavior.Restrict);
        // Deleting a student or agent keeps their tasks, unlinked.
        builder.HasOne<Student>().WithMany().HasForeignKey(t => t.StudentId).OnDelete(DeleteBehavior.SetNull);
        builder.HasOne<Agent>().WithMany().HasForeignKey(t => t.AgentId).OnDelete(DeleteBehavior.SetNull);
        builder.HasIndex(t => new { t.AssigneeId, t.Status });
        builder.HasIndex(t => new { t.Status, t.DueOn });
        builder.HasIndex(t => t.CreatedById);
    }
}
