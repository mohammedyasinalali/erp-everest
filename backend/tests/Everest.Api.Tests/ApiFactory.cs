using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Everest.Api.Tests;

/// <summary>
/// Runs the real API against a throwaway PostgreSQL database (migrated and seeded on startup).
/// Needs a running PostgreSQL; override the connection with EVEREST_TEST_DATABASE.
/// </summary>
public sealed class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string AdminEmail = "admin@everest.test";
    public const string AdminPassword = "admin-password-1";

    private static readonly string ConnectionString =
        (Environment.GetEnvironmentVariable("EVEREST_TEST_DATABASE")
         ?? "Host=localhost;Port=5432;Database=everest_test;Username=everest;Password=everest_dev")
        // Separate database from Everest.Infrastructure.Tests: test projects run in parallel.
        .Replace("Database=everest_test", "Database=everest_api_test");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:Database", ConnectionString);
        builder.UseSetting("Database:MigrateOnStartup", "true");
        builder.UseSetting("Seed:Admin:Email", AdminEmail);
        builder.UseSetting("Seed:Admin:Password", AdminPassword);
        builder.UseSetting("Seed:Admin:FullName", "Test Admin");
        builder.UseSetting("Auth:LoginAttemptsPerMinutePerIp", "1000");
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
    }

    public async Task<T> WithDbAsync<T>(Func<EverestDbContext, Task<T>> action)
    {
        await using var scope = Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<EverestDbContext>());
    }
}

[CollectionDefinition(Name)]
public class ApiCollection : ICollectionFixture<ApiFactory>
{
    public const string Name = "api";
}
