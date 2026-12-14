using Everest.Domain.Employees;
using Everest.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Everest.Infrastructure.Persistence.Configurations;

internal sealed class EmployeeConfiguration : IEntityTypeConfiguration<Employee>
{
    public void Configure(EntityTypeBuilder<Employee> builder)
    {
        builder.ToTable("employees", t =>
        {
            t.HasCheckConstraint("ck_employees_annual_leave_days", "annual_leave_days BETWEEN 0 AND 60");
            t.HasCheckConstraint("ck_employees_left", "(status = 'Left') = (left_on IS NOT NULL)");
            t.HasCheckConstraint(
                "ck_employees_salary",
                "(salary_amount IS NULL) = (salary_currency IS NULL) AND (salary_amount IS NULL OR salary_amount > 0)");
        });
        builder.Property(e => e.FullName).HasMaxLength(200);
        builder.Property(e => e.JobTitle).HasMaxLength(120);
        builder.Property(e => e.Phone).HasMaxLength(40);
        builder.Property(e => e.Email).HasMaxLength(254);
        builder.Property(e => e.Notes).HasMaxLength(4000);
        builder.Property(e => e.Department).HasEnumAsString();
        builder.Property(e => e.Status).HasEnumAsString();
        builder.Property(e => e.SalaryAmount).HasPrecision(18, 2);
        builder.Property(e => e.SalaryCurrency).HasConversion<string>().HasMaxLength(3);
        builder.Ignore(e => e.MonthlySalary);
        builder.HasIndex(e => e.FullName);
        builder.HasIndex(e => e.Department);

        // One HR record per login account.
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(e => e.UserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(e => e.UserId).IsUnique();

        // The direct manager's account (R09-01); losing it only skips that step.
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(e => e.ManagerId).OnDelete(DeleteBehavior.SetNull);
        builder.HasIndex(e => e.ManagerId);

        builder.HasMany(e => e.LeaveRequests).WithOne(r => r.Employee).HasForeignKey(r => r.EmployeeId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(e => e.LeaveRequests).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class LeaveRequestConfiguration : IEntityTypeConfiguration<LeaveRequest>
{
    public void Configure(EntityTypeBuilder<LeaveRequest> builder)
    {
        builder.ToTable("leave_requests", t =>
        {
            t.HasCheckConstraint("ck_leave_requests_dates", "ends_on >= starts_on");
            t.HasCheckConstraint("ck_leave_requests_days", "working_day_count > 0");
            t.HasCheckConstraint("ck_leave_requests_rejection_note", "status <> 'Rejected' OR review_note IS NOT NULL");
            t.HasCheckConstraint(
                "ck_leave_requests_review",
                "(status IN ('Approved', 'Rejected')) = (reviewed_by_id IS NOT NULL AND reviewed_at IS NOT NULL)");
            // A pending request always waits for a step; a decided one never does.
            t.HasCheckConstraint("ck_leave_requests_step", "(status = 'Pending') = (step IS NOT NULL)");
        });
        builder.Property(r => r.Type).HasEnumAsString();
        builder.Property(r => r.Status).HasEnumAsString();
        builder.Property(r => r.Step).HasEnumAsString();
        builder.Property(r => r.Reason).HasMaxLength(500);
        builder.Property(r => r.ReviewNote).HasMaxLength(500);
        builder.Property<uint>("Version").IsRowVersion();
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(r => r.RequestedById).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(r => r.ReviewedById).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(r => r.ManagerApprovedById).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(r => r.DeputyApprovedById).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(r => r.Status);
        builder.HasIndex(r => r.Step);
        builder.HasIndex(r => new { r.EmployeeId, r.StartsOn });
        builder.Ignore(r => r.IsLive);
        // No-overlap rule for live requests: exclusion constraint added in the migration (needs btree_gist).
    }
}
