using System.Net;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;

namespace Everest.Api.Startup;

/// <summary>Settings that matter once the API runs on a server behind the Caddy reverse proxy.</summary>
internal static class ProductionSetup
{
    public static IServiceCollection AddProductionSupport(this IServiceCollection services, IConfiguration configuration)
    {
        // Behind Caddy, the connection comes from the proxy. Trust its X-Forwarded-For/-Proto so the
        // login rate limit sees the real client IP and the app knows the request was HTTPS (needed for
        // the Secure cookie). Only private networks are trusted: the API is not reachable from outside
        // the Docker network, so nobody else can send these headers to it.
        if (configuration.GetValue<bool>("ReverseProxy:Enabled"))
        {
            services.Configure<ForwardedHeadersOptions>(options =>
            {
                options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
                options.KnownIPNetworks.Clear();
                options.KnownProxies.Clear();
                foreach (var network in new[] { "10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16" })
                {
                    options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(network));
                }
            });
        }

        // The keys that encrypt the sign-in cookie. Kept on a volume so a restart or an update doesn't
        // sign everyone out.
        if (configuration["DataProtection:KeysPath"] is { Length: > 0 } keysPath)
        {
            services.AddDataProtection()
                .SetApplicationName("Everest")
                .PersistKeysToFileSystem(new DirectoryInfo(keysPath));
        }

        return services;
    }

    public static WebApplication UseProductionSupport(this WebApplication app)
    {
        if (app.Configuration.GetValue<bool>("ReverseProxy:Enabled"))
        {
            app.UseForwardedHeaders();
        }

        return app;
    }

    /// <summary>
    /// `dotnet Everest.Api.dll healthcheck` — used by the Docker health check, since the runtime image
    /// has no curl. Exit code 0 when the API answers and can reach the database.
    /// </summary>
    public static async Task<int> RunHealthCheckAsync()
    {
        var port = Environment.GetEnvironmentVariable("ASPNETCORE_HTTP_PORTS")?.Split(';')[0] ?? "8080";
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
            var response = await http.GetAsync($"http://localhost:{port}/api/health/ready");
            return response.StatusCode == HttpStatusCode.OK ? 0 : 1;
        }
        catch (Exception)
        {
            return 1;
        }
    }
}
