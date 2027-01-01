using Everest.Domain.Partners;
using Everest.Domain.Imports;
using Everest.Domain.Agents;
using Everest.Domain.Common;
using Everest.Domain.Documents;
using Everest.Domain.Employees;
using Everest.Domain.Files;
using Everest.Domain.Notifications;
using Everest.Domain.Students;
using Everest.Domain.Universities;
using Everest.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Everest.Infrastructure.Persistence;

public class EverestDbContext(DbContextOptions<EverestDbContext> options)
    : IdentityDbContext<ApplicationUser, IdentityRole<Guid>, Guid>(options)
{
    public DbSet<Agent> Agents => Set<Agent>();

    public DbSet<Market> Markets => Set<Market>();

    public DbSet<UserMarket> UserMarkets => Set<UserMarket>();

    public DbSet<AgentDocument> AgentDocuments => Set<AgentDocument>();

    public DbSet<AgentContact> AgentContacts => Set<AgentContact>();

    public DbSet<AgentRate> AgentRates => Set<AgentRate>();

    public DbSet<AgentOwnerPeriod> AgentOwnerPeriods => Set<AgentOwnerPeriod>();

    public DbSet<AgentTransfer> AgentTransfers => Set<AgentTransfer>();


    public DbSet<ImportBatch> ImportBatches => Set<ImportBatch>();


    public DbSet<ImportReviewRow> ImportReviewRows => Set<ImportReviewRow>();



    public DbSet<Partner> Partners => Set<Partner>();



    public DbSet<Agreement> Agreements => Set<Agreement>();

    public DbSet<PartnerCommission> PartnerCommissions => Set<PartnerCommission>();

    public DbSet<CommissionClaim> CommissionClaims => Set<CommissionClaim>();

    public DbSet<CommissionClaimFile> CommissionClaimFiles => Set<CommissionClaimFile>();

    public DbSet<CommissionEvidence> CommissionEvidence => Set<CommissionEvidence>();

    public DbSet<Everest.Domain.Sales.Lead> Leads => Set<Everest.Domain.Sales.Lead>();

    public DbSet<Everest.Domain.Sales.Offer> Offers => Set<Everest.Domain.Sales.Offer>();

    public DbSet<University> Universities => Set<University>();

    public DbSet<UniversityProgram> Programs => Set<UniversityProgram>();

    public DbSet<Everest.Domain.Tasks.WorkTask> Tasks => Set<Everest.Domain.Tasks.WorkTask>();

    public DbSet<Student> Students => Set<Student>();

    public DbSet<Enrollment> Enrollments => Set<Enrollment>();

    public DbSet<Installment> Installments => Set<Installment>();

    public DbSet<PaymentReceipt> PaymentReceipts => Set<PaymentReceipt>();

    public DbSet<Commission> Commissions => Set<Commission>();

    public DbSet<StudentFile> StudentFiles => Set<StudentFile>();

    public DbSet<Everest.Domain.Applications.StudentApplication> Applications => Set<Everest.Domain.Applications.StudentApplication>();

    public DbSet<Everest.Domain.Applications.ApplicationStageChange> ApplicationStageChanges => Set<Everest.Domain.Applications.ApplicationStageChange>();

    public DbSet<Everest.Domain.Applications.ApplicationFile> ApplicationFiles => Set<Everest.Domain.Applications.ApplicationFile>();

    public DbSet<StoredFile> StoredFiles => Set<StoredFile>();

    public DbSet<Employee> Employees => Set<Employee>();

    public DbSet<LeaveRequest> LeaveRequests => Set<LeaveRequest>();

    public DbSet<WorkSchedule> WorkSchedules => Set<WorkSchedule>();

    public DbSet<AttendanceDay> AttendanceDays => Set<AttendanceDay>();

    public DbSet<AttendanceRequest> AttendanceRequests => Set<AttendanceRequest>();

    public DbSet<Notification> Notifications => Set<Notification>();

    public DbSet<Everest.Domain.Reports.Season> Seasons => Set<Everest.Domain.Reports.Season>();

    public DbSet<Everest.Domain.Reports.DailyReport> DailyReports => Set<Everest.Domain.Reports.DailyReport>();

    public DbSet<Everest.Domain.Reports.Alert> Alerts => Set<Everest.Domain.Reports.Alert>();

    public DbSet<Everest.Domain.Reports.AlertPolicy> AlertPolicies => Set<Everest.Domain.Reports.AlertPolicy>();

    public DbSet<Everest.Domain.Treasury.CashLocation> CashLocations => Set<Everest.Domain.Treasury.CashLocation>();

    public DbSet<Everest.Domain.Treasury.CashMovement> CashMovements => Set<Everest.Domain.Treasury.CashMovement>();

    public DbSet<Everest.Domain.Treasury.CashCount> CashCounts => Set<Everest.Domain.Treasury.CashCount>();

    public DbSet<Everest.Domain.Treasury.TreasuryClose> TreasuryCloses => Set<Everest.Domain.Treasury.TreasuryClose>();

    public DbSet<Everest.Domain.Treasury.SpendingPolicy> SpendingPolicies => Set<Everest.Domain.Treasury.SpendingPolicy>();

    public DbSet<Everest.Domain.Treasury.Obligation> Obligations => Set<Everest.Domain.Treasury.Obligation>();

    public DbSet<Everest.Domain.Treasury.Allocation> Allocations => Set<Everest.Domain.Treasury.Allocation>();

    public DbSet<Everest.Domain.Treasury.CostCentre> CostCentres => Set<Everest.Domain.Treasury.CostCentre>();

    public DbSet<Everest.Domain.Treasury.Budget> Budgets => Set<Everest.Domain.Treasury.Budget>();

    public DbSet<Everest.Domain.Treasury.BudgetOverrun> BudgetOverruns => Set<Everest.Domain.Treasury.BudgetOverrun>();

    public DbSet<Everest.Domain.Grants.Grant> Grants => Set<Everest.Domain.Grants.Grant>();

    public DbSet<Everest.Domain.Treasury.FounderEntry> FounderEntries => Set<Everest.Domain.Treasury.FounderEntry>();

    public DbSet<Everest.Domain.Treasury.CompanyAsset> CompanyAssets => Set<Everest.Domain.Treasury.CompanyAsset>();

    public DbSet<Everest.Domain.Grants.GrantSale> GrantSales => Set<Everest.Domain.Grants.GrantSale>();

    public DbSet<Everest.Domain.Grants.GrantAttempt> GrantAttempts => Set<Everest.Domain.Grants.GrantAttempt>();

    public DbSet<StudentService> StudentServices => Set<StudentService>();

    public DbSet<DocumentCustody> DocumentCustody => Set<DocumentCustody>();

    public DbSet<InstallmentFunding> InstallmentFundings => Set<InstallmentFunding>();

    public DbSet<Everest.Domain.Applications.SourceDispute> SourceDisputes => Set<Everest.Domain.Applications.SourceDispute>();

    public DbSet<Everest.Domain.Applications.SourceClaim> SourceClaims => Set<Everest.Domain.Applications.SourceClaim>();

    public DbSet<Everest.Domain.Access.ExtraPermission> ExtraPermissions => Set<Everest.Domain.Access.ExtraPermission>();

    public DbSet<Everest.Domain.Employees.EmployeeAsset> EmployeeAssets => Set<Everest.Domain.Employees.EmployeeAsset>();

    public DbSet<Everest.Domain.Employees.Departure> Departures => Set<Everest.Domain.Employees.Departure>();

    public DbSet<Everest.Domain.Payroll.PayContract> PayContracts => Set<Everest.Domain.Payroll.PayContract>();

    public DbSet<Everest.Domain.Payroll.PayItem> PayItems => Set<Everest.Domain.Payroll.PayItem>();

    public DbSet<Everest.Domain.Payroll.Payslip> Payslips => Set<Everest.Domain.Payroll.Payslip>();

    public DbSet<Everest.Domain.Payroll.PayAdjustment> PayAdjustments => Set<Everest.Domain.Payroll.PayAdjustment>();

    public DbSet<Everest.Domain.Payroll.PayrollMonth> PayrollMonths => Set<Everest.Domain.Payroll.PayrollMonth>();

    public DbSet<WorkWeek> WorkWeeks => Set<WorkWeek>();

    public DbSet<PublicHoliday> PublicHolidays => Set<PublicHoliday>();

    public DbSet<Document> Documents => Set<Document>();

    public DbSet<DocumentVersion> DocumentVersions => Set<DocumentVersion>();

    public DbSet<DocumentLink> DocumentLinks => Set<DocumentLink>();

    public DbSet<DocumentGrant> DocumentGrants => Set<DocumentGrant>();

    public DbSet<DocumentIndexRow> DocumentIndex => Set<DocumentIndexRow>();

    public DbSet<Everest.Domain.Operations.BackupRun> BackupRuns => Set<Everest.Domain.Operations.BackupRun>();

    public DbSet<Everest.Domain.Operations.CompanyProfile> CompanyProfiles => Set<Everest.Domain.Operations.CompanyProfile>();

    public DbSet<Audit.AuditEntry> AuditEntries => Set<Audit.AuditEntry>();

    /// <summary>Lower case, without Arabic diacritics or spelling variants. Runs in the database only.</summary>
    public static string Normalize(string value) => throw new NotSupportedException("Only usable inside a query.");

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // PostgreSQL timestamptz only accepts UTC values; store every DateTimeOffset as UTC,
        // whatever offset the code used (e.g. Istanbul time +03:00).
        configurationBuilder.Properties<DateTimeOffset>().HaveConversion<UtcConverter>();
    }

    private sealed class UtcConverter() : Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter<DateTimeOffset, DateTimeOffset>(
        value => value.ToUniversalTime(),
        value => value);

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(EverestDbContext).Assembly);
        modelBuilder.HasDbFunction(() => Normalize(default!)).HasName("everest_normalize");

        // Ids are created in the domain (Guid v7), never by the database. Telling EF this lets it
        // mark new children reached through a navigation (e.g. a receipt added to an installment)
        // as Added instead of assuming they already exist.
        foreach (var entityType in modelBuilder.Model.GetEntityTypes()
                     .Where(t => typeof(Entity).IsAssignableFrom(t.ClrType)))
        {
            modelBuilder.Entity(entityType.ClrType).Property(nameof(Entity.Id)).ValueGeneratedNever();
        }
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        StampTimestamps();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        StampTimestamps();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    /// <summary>
    /// A new or corrected version counts as a change to its document, so the document's row version
    /// catches two people changing it at once (e.g. uploading while someone archives it).
    /// </summary>
    private void TouchDocumentsWithChangedVersions()
    {
        var documentIds = ChangeTracker.Entries<DocumentVersion>()
            .Where(e => e.State is EntityState.Added or EntityState.Modified)
            .Select(e => e.Entity.DocumentId)
            .ToHashSet();
        foreach (var entry in ChangeTracker.Entries<Document>()
                     .Where(e => e.State == EntityState.Unchanged && documentIds.Contains(e.Entity.Id)))
        {
            entry.Property(d => d.UpdatedAt).IsModified = true;
        }
    }

    /// <summary>
    /// Stamps a record that an interceptor adds while the save is under way. It joins after the stamping below, so
    /// without this it is saved with no time at all, and a notice dated year 1 is listed under every other one.
    /// </summary>
    internal static T Stamped<T>(T added)
        where T : Entity
    {
        added.CreatedAt = added.UpdatedAt = DateTimeOffset.UtcNow;
        return added;
    }

    private void StampTimestamps()
    {
        ChangeTracker.DetectChanges();
        TouchDocumentsWithChangedVersions();
        var now = DateTimeOffset.UtcNow;
        foreach (var entry in ChangeTracker.Entries<ApplicationUser>().Where(e => e.State == EntityState.Added))
        {
            entry.Entity.CreatedAt = now;
        }

        foreach (var entry in ChangeTracker.Entries<Entity>())
        {
            if (entry.State == EntityState.Added)
            {
                entry.Entity.CreatedAt = now;
                entry.Entity.UpdatedAt = now;
            }
            else if (entry.State == EntityState.Modified)
            {
                entry.Entity.UpdatedAt = now;
            }
        }
    }
}
