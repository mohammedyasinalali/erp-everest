using Everest.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Everest.Infrastructure.Tests;

/// <summary>
/// Creates a throwaway database from the real migrations once per test run.
/// Needs a running PostgreSQL (docker compose up -d). Override the connection with the
/// EVEREST_TEST_DATABASE environment variable.
/// </summary>
public sealed class DatabaseFixture : IAsyncLifetime
{
    public string ConnectionString { get; } =
        Environment.GetEnvironmentVariable("EVEREST_TEST_DATABASE")
        ?? "Host=localhost;Port=5432;Database=everest_test;Username=everest;Password=everest_dev";

    public EverestDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<EverestDbContext>()
            .UseNpgsql(ConnectionString)
            .UseSnakeCaseNamingConvention()
            .Options);

    public async Task InitializeAsync()
    {
        await using var db = CreateContext();
        await db.Database.EnsureDeletedAsync();
        await db.Database.MigrateAsync();
    }

    public async Task DisposeAsync()
    {
        await using var db = CreateContext();
        await db.Database.EnsureDeletedAsync();
    }
}

[CollectionDefinition(Name)]
public class DatabaseCollection : ICollectionFixture<DatabaseFixture>
{
    public const string Name = "database";
}
