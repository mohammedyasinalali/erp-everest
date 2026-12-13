using Everest.Infrastructure.Identity;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Everest.Api.Startup;

/// <summary>
/// Runs at startup: optionally applies migrations, makes sure the roles exist, and creates the
/// first admin account when there is none (from the Seed:Admin settings).
/// </summary>
internal static class DatabaseInitializer
{
    public static async Task InitializeDatabaseAsync(this WebApplication app)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var config = app.Configuration;
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger(nameof(DatabaseInitializer));

        if (config.GetValue<bool>("Database:MigrateOnStartup"))
        {
            await services.GetRequiredService<EverestDbContext>().Database.MigrateAsync();
        }

        var roleManager = services.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        foreach (var role in Roles.All)
        {
            if (!await roleManager.RoleExistsAsync(role))
            {
                await roleManager.CreateAsync(new IdentityRole<Guid>(role) { Id = Guid.CreateVersion7() });
            }
        }

        var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();
        var email = config["Seed:Admin:Email"];
        var password = config["Seed:Admin:Password"];
        if (!string.IsNullOrWhiteSpace(email) && !string.IsNullOrWhiteSpace(password)
            && (await userManager.GetUsersInRoleAsync(Roles.Admin)).Count == 0)
        {
            await CreateFirstAdminAsync(config, userManager, email, password, logger, mustChange: !app.Environment.IsDevelopment());
        }

        if (config.GetValue<bool>("Seed:DemoData"))
        {
            await DemoDataSeeder.SeedAsync(services, logger);
            await DemoEmployeesSeeder.SeedAsync(services, logger);
            await DemoDocumentsSeeder.SeedAsync(services, logger);
            await DemoTasksSeeder.SeedAsync(services, logger);
        }
    }

    private static async Task CreateFirstAdminAsync(
        IConfiguration config, UserManager<ApplicationUser> userManager, string email, string password, ILogger logger, bool mustChange)
    {
        var admin = new ApplicationUser
        {
            FullName = config["Seed:Admin:FullName"] ?? "Administrator",
            Email = email,
            UserName = email,
            Position = Positions.Ceo,
            // Outside development the first password comes from server settings: replace it on first sign-in.
            MustChangePassword = mustChange,
        };
        var result = await userManager.CreateAsync(admin, password);
        if (result.Succeeded)
        {
            result = await userManager.AddToRoleAsync(admin, Roles.Admin);
        }

        if (!result.Succeeded)
        {
            throw new InvalidOperationException(
                "Could not create the first admin: " + string.Join("; ", result.Errors.Select(e => e.Description)));
        }

        logger.LogWarning("Created the first admin account {Email}. Change its password after signing in.", email);
    }
}
