using Everest.Infrastructure.Files;
using Everest.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Everest.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("Database")
            ?? throw new InvalidOperationException("Connection string 'Database' is not configured.");

        services.AddDbContext<EverestDbContext>(options => options
            .UseNpgsql(connectionString)
            .UseSnakeCaseNamingConvention());

        var storageRoot = configuration["Storage:Root"] ?? Path.Combine(AppContext.BaseDirectory, "App_Data", "files");
        services.AddSingleton<IFileStorage>(new LocalFileStorage(storageRoot));

        return services;
    }
}
