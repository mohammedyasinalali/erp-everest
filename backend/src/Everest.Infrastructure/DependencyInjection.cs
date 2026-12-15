using Everest.Infrastructure.Audit;
using Everest.Infrastructure.Files;
using Everest.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Everest.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("Database")
            ?? throw new InvalidOperationException("Connection string 'Database' is not configured.");

        // Every saved change gets its audit line (R10-03). The API replaces the actor accessor with the signed-in user.
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddScoped<IAuditActorAccessor, SystemActorAccessor>();
        services.AddScoped<AuditInterceptor>();
        services.AddScoped<Reports.AlertInterceptor>();
        services.AddDbContext<EverestDbContext>((provider, options) => options
            .UseNpgsql(connectionString)
            .UseSnakeCaseNamingConvention()
            // Alerts first: the alerts and notifications they add aren't audit lines of their own.
            .AddInterceptors(provider.GetRequiredService<Reports.AlertInterceptor>(), provider.GetRequiredService<AuditInterceptor>()));

        var storageRoot = configuration["Storage:Root"] ?? Path.Combine(AppContext.BaseDirectory, "App_Data", "files");
        services.AddSingleton<IFileStorage>(new LocalFileStorage(storageRoot));

        return services;
    }
}
