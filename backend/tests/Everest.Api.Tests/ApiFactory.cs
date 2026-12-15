using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Everest.Api.Tests;

/// <summary>A clock frozen at 16 Nov 2026, 12:00 Istanbul time, so "overdue" is deterministic.</summary>
public sealed class FixedTimeProvider : TimeProvider
{
    public static readonly DateTimeOffset Now = new(2026, 11, 16, 9, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => Now;
}

/// <summary>
/// Runs the real API against a throwaway PostgreSQL database (migrated and seeded on startup).
/// Needs a running PostgreSQL; override the connection with EVEREST_TEST_DATABASE.
/// </summary>
public class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string AdminEmail = "admin@everest.test";
    public const string AdminPassword = "admin-password-1";

    private readonly string _storageRoot = Path.Combine(Path.GetTempPath(), "everest-tests", Guid.NewGuid().ToString("N"));

    public string StorageRoot => _storageRoot;

    /// <summary>Each factory gets its own database: test projects and fixtures run in parallel.</summary>
    protected virtual string DatabaseName => "everest_api_test";

    protected virtual bool SeedDemoData => false;

    /// <summary>Off for most tests, so the seeded CEO doesn't have to set up an authenticator first.</summary>
    protected virtual bool RequireTwoFactor => false;

    private string ConnectionString =>
        (Environment.GetEnvironmentVariable("EVEREST_TEST_DATABASE")
         ?? "Host=localhost;Port=5432;Database=everest_test;Username=everest;Password=everest_dev")
        .Replace("Database=everest_test", $"Database={DatabaseName}");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:Database", ConnectionString);
        builder.UseSetting("Database:MigrateOnStartup", "true");
        builder.UseSetting("Seed:Admin:Email", AdminEmail);
        builder.UseSetting("Seed:Admin:Password", AdminPassword);
        builder.UseSetting("Seed:Admin:FullName", "Test Admin");
        builder.UseSetting("Seed:DemoData", SeedDemoData ? "true" : "false");
        builder.UseSetting("Storage:Root", _storageRoot);
        builder.UseSetting("Auth:LoginAttemptsPerMinutePerIp", "1000");
        builder.UseSetting("Auth:RequireTwoFactor", RequireTwoFactor ? "true" : "false");
        builder.UseSetting("Company:Email", "info@everest.test");
        builder.UseSetting("Company:Phone", "+90 212 000 00 00");
        // Tests run the daily report by hand: the scheduler would add notifications at random moments.
        builder.UseSetting("Reports:Scheduler", "false");
        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<TimeProvider, FixedTimeProvider>();
            // Re-check sessions on every request, so tests can see a suspension take effect.
            // Negative because the frozen clock makes the elapsed time always exactly zero.
            services.Configure<SecurityStampValidatorOptions>(o => o.ValidationInterval = TimeSpan.FromTicks(-1));
        });
    }

    public async Task InitializeAsync()
    {
        await using var db = new EverestDbContext(new DbContextOptionsBuilder<EverestDbContext>()
            .UseNpgsql(ConnectionString).UseSnakeCaseNamingConvention().Options);
        await db.Database.EnsureDeletedAsync();
        _ = Server; // start the host: migrates and seeds
    }

    public new async Task DisposeAsync()
    {
        await using (var scope = Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<EverestDbContext>().Database.EnsureDeletedAsync();
        }

        await base.DisposeAsync();
        if (Directory.Exists(_storageRoot))
        {
            Directory.Delete(_storageRoot, recursive: true);
        }
    }

    public async Task<T> WithDbAsync<T>(Func<EverestDbContext, Task<T>> action)
    {
        await using var scope = Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<EverestDbContext>());
    }

    public async Task<T> WithServicesAsync<T>(Func<IServiceProvider, Task<T>> action)
    {
        await using var scope = Services.CreateAsyncScope();
        return await action(scope.ServiceProvider);
    }
}

/// <summary>Same API, started with the development demo data.</summary>
public sealed class DemoApiFactory : ApiFactory
{
    protected override string DatabaseName => "everest_api_demo_test";

    protected override bool SeedDemoData => true;
}

[CollectionDefinition(Name)]
public class ApiCollection : ICollectionFixture<ApiFactory>
{
    public const string Name = "api";
}
