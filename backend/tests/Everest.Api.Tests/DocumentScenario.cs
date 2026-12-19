using System.Net.Http.Json;
using Everest.Domain.Documents;
using Everest.Domain.Employees;
using Everest.Domain.Files;
using Everest.Infrastructure.Files;
using Everest.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Everest.Api.Tests;

/// <summary>Documents and staff for the documents tests. The test clock is Monday 16 Nov 2026.</summary>
internal static class DocumentScenario
{
    public static readonly DateOnly Today = new(2026, 11, 16);

    public static readonly byte[] Pdf = "%PDF-1.4 contract"u8.ToArray();

    public sealed record Saved(Guid Id, Guid FileId, string Title);

    public sealed record StaffMember(HttpClient Client, Guid EmployeeId, Guid UserId);

    public static Task<Saved> EmployeeContractAsync(ApiFactory factory, string? title = null, DateOnly? endsOn = null) =>
        SaveAsync(factory, title, (name, suffix) => Document.ForEmployee(
            name, new Employee($"موظف {suffix}", "محاسب", Department.Finance, "+90", new DateOnly(2025, 1, 1))), endsOn);

    public static Task<Saved> CompanyContractAsync(
        ApiFactory factory, string? title = null, string party = "شركة", DateOnly? endsOn = null, bool archived = false) =>
        SaveAsync(factory, title, (name, _) => Document.ForParty(DocumentCategory.Company, name, party), endsOn, archived);

    public static async Task<Guid> AddVersionAsync(ApiFactory factory, Guid documentId) =>
        await factory.WithServicesAsync(async services =>
        {
            var db = services.GetRequiredService<EverestDbContext>();
            var document = await db.Documents.Include(d => d.Versions).SingleAsync(d => d.Id == documentId);
            var version = document.AddVersion(Today, null, await FileAsync(services), document.Current.UploadedById);
            await db.SaveChangesAsync();
            return version.FileId!.Value;
        });

    /// <summary>A staff login linked to an employee in the department.</summary>
    public static async Task<StaffMember> StaffInAsync(ApiFactory factory, Department department)
    {
        var (client, email) = await factory.NewUserWithEmailAsync("Staff");
        var admin = await factory.AdminAsync();
        var userId = await factory.WithServicesAsync(services =>
            services.GetRequiredService<EverestDbContext>().Users.Where(u => u.Email == email).Select(u => u.Id).SingleAsync());
        var response = await admin.PostAsJsonAsync("/api/employees", new
        {
            fullName = email, jobTitle = "موظف", department = department.ToString(), phone = "+90", email = (string?)null,
            hiredOn = "2025-01-01", annualLeaveDays = 14, notes = (string?)null, userId,
        });
        response.EnsureSuccessStatusCode();
        var employeeId = await factory.WithServicesAsync(services =>
            services.GetRequiredService<EverestDbContext>().Employees.Where(e => e.UserId == userId).Select(e => e.Id).SingleAsync());
        return new StaffMember(client, employeeId, userId);
    }

    private static async Task<Saved> SaveAsync(
        ApiFactory factory, string? title, Func<string, string, Document> create, DateOnly? endsOn = null, bool archived = false) =>
        await factory.WithServicesAsync(async services =>
        {
            var db = services.GetRequiredService<EverestDbContext>();
            var suffix = Guid.NewGuid().ToString("N")[..8];
            var user = await db.Users.Where(u => u.Email == ApiFactory.AdminEmail).Select(u => u.Id).SingleAsync();
            var document = create(title ?? $"عقد {suffix}", suffix);
            var version = document.AddVersion(new DateOnly(2025, 1, 1), endsOn, await FileAsync(services), user);
            if (archived)
            {
                document.Archive(user, "رُفع بالغلط", FixedTimeProvider.Now);
            }

            db.Add(document);
            await db.SaveChangesAsync();
            return new Saved(document.Id, version.FileId!.Value, document.Title);
        });

    private static async Task<StoredFile> FileAsync(IServiceProvider services)
    {
        var key = $"test/{Guid.NewGuid():N}.pdf";
        await services.GetRequiredService<IFileStorage>().SaveAsync(key, new MemoryStream(Pdf));
        return new StoredFile("contract.pdf", "application/pdf", Pdf.Length, key);
    }
}
