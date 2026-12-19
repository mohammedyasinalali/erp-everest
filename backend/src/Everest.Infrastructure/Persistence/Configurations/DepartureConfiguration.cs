using Everest.Domain.Employees;
using Everest.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Everest.Infrastructure.Persistence.Configurations;

internal sealed class EmployeeAssetConfiguration : IEntityTypeConfiguration<EmployeeAsset>
{
    public void Configure(EntityTypeBuilder<EmployeeAsset> builder)
    {
        builder.ToTable("employee_assets", t => t.HasCheckConstraint(
            "ck_employee_assets_returned", "returned_on IS NULL OR returned_on >= given_on"));
        builder.Ignore(a => a.IsHeld);
        builder.Property(a => a.Kind).HasEnumAsString();
        builder.Property(a => a.Name).HasMaxLength(EmployeeAsset.MaxNameLength);
        builder.Property(a => a.Identifier).HasMaxLength(EmployeeAsset.MaxNameLength);
        builder.Property(a => a.Note).HasMaxLength(EmployeeAsset.MaxNoteLength);
        builder.Property(a => a.ReturnNote).HasMaxLength(EmployeeAsset.MaxNoteLength);
        builder.Property<uint>("RowVersion").IsRowVersion();
        builder.HasIndex(a => a.EmployeeId);
        // An employee with anything on record, given back or not, can't be deleted.
        builder.HasOne<Employee>().WithMany().HasForeignKey(a => a.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(a => a.CreatedById).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(a => a.ReturnedToId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class DepartureConfiguration : IEntityTypeConfiguration<Departure>
{
    public void Configure(EntityTypeBuilder<Departure> builder)
    {
        builder.ToTable("departures", t => t.HasCheckConstraint(
            "ck_departures_handover", "decision <> 'Handover' OR handover_until IS NOT NULL"));
        builder.Ignore(d => d.IsOpen);
        builder.Property(d => d.Status).HasEnumAsString();
        builder.Property(d => d.Decision).HasEnumAsString();
        builder.Property(d => d.Reason).HasMaxLength(Departure.MaxTextLength);
        builder.Property(d => d.DecisionNote).HasMaxLength(Departure.MaxTextLength);
        builder.Property(d => d.SettlementNote).HasMaxLength(Departure.MaxTextLength);
        builder.Property<uint>("RowVersion").IsRowVersion();
        // One departure in progress per employee; closed ones stay on record. Read on every request of the
        // employee's account: whether it is stopped or narrowed right now.
        builder.HasIndex(d => d.EmployeeId).IsUnique().HasFilter("status = 'Open'");
        builder.HasOne<Employee>().WithMany().HasForeignKey(d => d.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(d => d.OpenedById).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(d => d.DecidedById).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(d => d.ClosedById).OnDelete(DeleteBehavior.Restrict);
    }
}
