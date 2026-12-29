using Everest.Api.Exports;
using Everest.Api.ExtraPermissions;
using Everest.Api.Disputes;
using Everest.Api.Partners;
using Everest.Api.Commissions;
using Everest.Api.Sales;
using Everest.Api.Reports;
using Everest.Api.Payroll;
using Everest.Api.Grants;
using Everest.Api.StudentServices;
using Everest.Api.Treasury;
using Everest.Api.Imports;
using Everest.Api.Applications;
using Everest.Api.Agents;
using Everest.Api.Attendance;
using Everest.Api.Audit;
using Everest.Api.Auth;
using Everest.Api.Calendar;
using Everest.Api.Common;
using Everest.Api.Dashboard;
using Everest.Api.Documents;
using Everest.Api.Employees;
using Everest.Api.Files;
using Everest.Api.Operations;
using Everest.Api.Notifications;
using Everest.Api.Portal;
using Everest.Api.Programs;
using Everest.Api.Search;
using Everest.Api.Startup;
using Everest.Api.Students;
using Everest.Api.Tasks;
using Everest.Api.Users;
using Everest.Infrastructure;
using Everest.Infrastructure.Audit;
using Everest.Infrastructure.Persistence;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;

if (args is ["healthcheck", ..])
{
    return await ProductionSetup.RunHealthCheckAsync();
}

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddProductionSupport(builder.Configuration);

builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddEverestAuth(builder.Environment, builder.Configuration);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<CompanyClock>();
builder.Services.AddScoped<Notifier>();
builder.Services.AddScoped<Microsoft.AspNetCore.Authentication.IClaimsTransformation, AccountAccess>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<IAuditActorAccessor, HttpAuditActorAccessor>();
builder.Services.AddScoped<AuditLog>();
builder.Services.AddScoped<CalendarService>();
builder.Services.AddScoped<Everest.Api.Reports.ManagementFigures>();
builder.Services.AddScoped<Everest.Api.Treasury.TreasuryBooks>();
builder.Services.AddScoped<Everest.Api.Reports.DailyReports>();
builder.Services.AddSingleton<Everest.Api.Reports.DailyReportScheduler>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<Everest.Api.Reports.DailyReportScheduler>());
builder.Services.AddScoped<AdvanceAlerts>();
builder.Services.AddHostedService<AdvanceAlertScheduler>();
builder.Services.ConfigureHttpJsonOptions(o => InputChecks.Json(o.SerializerOptions));
builder.Services.AddProblemDetails();
// Unparseable input (e.g. currency=GBP, filter=xyz) is the client's mistake: answer 400 in every
// environment instead of throwing (the Development default), which the error handler turned into 500.
builder.Services.Configure<Microsoft.AspNetCore.Routing.RouteHandlerOptions>(o => o.ThrowOnBadRequest = false);
builder.Services.AddValidation();
builder.Services.AddOpenApi();

builder.Services.AddHealthChecks()
    .AddDbContextCheck<EverestDbContext>("database", tags: ["ready"]);

const string FrontendCors = "frontend";
builder.Services.AddCors(options => options.AddPolicy(FrontendCors, policy => policy
    .WithOrigins(builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [])
    .AllowAnyHeader()
    .AllowAnyMethod()
    .AllowCredentials()));

var app = builder.Build();

app.UseProductionSupport();
app.UseExceptionHandler();
app.UseStatusCodePages();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi().AllowAnonymous();
}

app.UseCors(FrontendCors);
app.UseAuthentication();
// A leaving employee whose account was stopped, or whose handover time ran out, is signed out whatever their cookie
// says (R09-04): the anonymous principal the access check leaves is answered like any signed-out request.
app.Use(async (context, next) =>
{
    if (context.Items.ContainsKey(AccountAccess.BlockedItem) && context.GetEndpoint()?.Metadata
            .GetMetadata<Microsoft.AspNetCore.Authorization.IAllowAnonymous>() is null)
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        return;
    }

    await next(context);
});
app.UseAuthorization();
app.UsePasswordChangeGate();
app.UseHandoverGate();
app.UseRateLimiter();

var api = app.MapGroup("/api");

// Undefined enum values and NUL characters get a 400 before any endpoint runs.
api.AddEndpointFilter(InputChecks.Filter);

// Liveness: the process is up. Does not touch the database.
api.MapHealthChecks("/health", new HealthCheckOptions { Predicate = _ => false }).AllowAnonymous();
// Readiness: the process can reach its dependencies (PostgreSQL).
api.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = check => check.Tags.Contains("ready") })
    .AllowAnonymous();

api.MapAuthEndpoints();
api.MapUserEndpoints();
api.MapAuditEndpoints();
var agentsGroup = api.MapAgentEndpoints();
api.MapMarketEndpoints();
agentsGroup.MapAgentTabEndpoints(api);
agentsGroup.MapAgentRateEndpoints();
agentsGroup.MapAgentOwnerEndpoints(api);
api.MapFileEndpoints();
api.MapDocumentEndpoints();
api.MapPortalEndpoints();
api.MapEmployeeEndpoints();
api.MapMyLeaveEndpoints();
api.MapMyAttendanceEndpoints();
api.MapAttendanceEndpoints();
api.MapNotificationEndpoints();
api.MapDashboardEndpoints();
api.MapCalendarEndpoints();
api.MapStudentEndpoints();
api.MapApplicationEndpoints();
api.MapPortalApplicationEndpoints();
api.MapLogoEndpoints();
api.MapSearchEndpoints();
api.MapExportEndpoints();
api.MapTaskEndpoints();
api.MapProgramEndpoints().MapProgramPdfEndpoint().MapProgramImportEndpoints();
api.MapImportEndpoints();
api.MapPartnerEndpoints();
api.MapCommissionEndpoints();
api.MapLeadEndpoints();
api.MapReportEndpoints();
api.MapTreasuryEndpoints();
api.MapObligationEndpoints();
api.MapFounderEndpoints();
api.MapAssetEndpoints();
api.MapBudgetEndpoints();
api.MapGrantEndpoints();
api.MapStudentServiceEndpoints();
api.MapFundingEndpoints();
api.MapDisputeEndpoints();
api.MapExtraPermissionEndpoints();
api.MapDepartureEndpoints();
api.MapBackupEndpoints();
api.MapPayrollEndpoints();

await app.InitializeDatabaseAsync();
await app.RunAsync();
return 0;

// Exposed for WebApplicationFactory in integration tests.
public partial class Program;
