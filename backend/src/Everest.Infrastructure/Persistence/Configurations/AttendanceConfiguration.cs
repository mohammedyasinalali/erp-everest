using Everest.Domain.Employees;
using Everest.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Everest.Infrastructure.Persistence.Configurations;

internal sealed class WorkScheduleConfiguration : IEntityTypeConfiguration<WorkSchedule>
{
    public void Configure(EntityTypeBuilder<WorkSchedule> builder)
    {
        builder.ToTable("work_schedules", t => t.HasCheckConstraint("ck_work_schedules_break", "break_minutes BETWEEN 0 AND 240"));
        builder.Property(s => s.Days).HasJsonList();
        builder.HasIndex(s => new { s.EmployeeId, s.EffectiveFrom }).IsUnique();
        builder.HasOne<Employee>().WithMany().HasForeignKey(s => s.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(s => s.SetById).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class AttendanceDayConfiguration : IEntityTypeConfiguration<AttendanceDay>
{
    public void Configure(EntityTypeBuilder<AttendanceDay> builder)
    {
        builder.ToTable("attendance_days", t =>
        {
            t.HasCheckConstraint("ck_attendance_days_times", "checked_out_at IS NULL OR checked_out_at >= checked_in_at");
            t.HasCheckConstraint("ck_attendance_days_shift", "(shift_starts_at IS NULL) = (shift_ends_at IS NULL)");
            t.HasCheckConstraint("ck_attendance_days_by_hand", "entered_by_id IS NULL OR note IS NOT NULL");
        });
        // The company's wall-clock time, not an instant.
        builder.Property(d => d.CheckedInAt).HasColumnType("timestamp without time zone");
        builder.Property(d => d.CheckedOutAt).HasColumnType("timestamp without time zone");
        builder.Property(d => d.BreakStartedAt).HasColumnType("timestamp without time zone");
        builder.Property(d => d.Note).HasMaxLength(AttendanceDay.MaxNoteLength);
        builder.Property<uint>("Version").IsRowVersion();
        builder.HasIndex(d => new { d.EmployeeId, d.Day }).IsUnique();
        builder.HasOne<Employee>().WithMany().HasForeignKey(d => d.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(d => d.EnteredById).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class AttendanceRequestConfiguration : IEntityTypeConfiguration<AttendanceRequest>
{
    public void Configure(EntityTypeBuilder<AttendanceRequest> builder)
    {
        builder.ToTable("attendance_requests", t =>
        {
            t.HasCheckConstraint(
                "ck_attendance_requests_decision", "(status = 'Pending') = (decided_by_id IS NULL) AND (status = 'Pending') = (decided_at IS NULL)");
            t.HasCheckConstraint("ck_attendance_requests_correction", "(matter = 'Correction') = (checked_in_at IS NOT NULL)");
        });
        builder.Property(r => r.Matter).HasEnumAsString();
        builder.Property(r => r.Status).HasEnumAsString();
        builder.Property(r => r.Excuse).HasMaxLength(AttendanceDay.MaxNoteLength);
        builder.Property(r => r.DecisionNote).HasMaxLength(AttendanceDay.MaxNoteLength);
        builder.Property(r => r.CheckedInAt).HasColumnType("timestamp without time zone");
        builder.Property(r => r.CheckedOutAt).HasColumnType("timestamp without time zone");
        builder.Property<uint>("Version").IsRowVersion();
        // One decision per matter and day; a correction can be asked for again once decided.
        builder.HasIndex(r => new { r.EmployeeId, r.Day, r.Matter }).IsUnique().HasFilter("matter <> 'Correction' OR status = 'Pending'");
        builder.HasOne<Employee>().WithMany().HasForeignKey(r => r.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(r => r.DecidedById).OnDelete(DeleteBehavior.Restrict);
    }
}
