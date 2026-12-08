using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.EntityFrameworkCore;
using RelayGrid.Security.Identity;
using RelayGrid.FailureSimulator.Api;
using RelayGrid.FailureSimulator.Infrastructure;
using RelayGrid.Observability;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);
builder.AddRelayGridObservability("simulator");

if (builder.Configuration.GetValue<bool>("DevAuth:Enabled") && builder.Environment.IsProduction())
{
    throw new InvalidOperationException("DevAuth:Enabled must not be true in Production. It is a development-only shortcut (SECURITY.md §11).");
}

// Tenants come from the Gateway's signed identity token (SECURITY.md §2); see TenantFilter.
builder.Services.AddInternalIdentityVerifier(builder.Configuration, audience: "simulator");

builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<DatabaseUnavailableExceptionHandler>();
builder.Services.AddExceptionHandler<BadRequestExceptionHandler>();
// Throw on unreadable bodies in every environment so BadRequestExceptionHandler always shapes the response.
builder.Services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = true);
builder.Services.AddOpenApi(options => options.AddDocumentTransformer<DevTenantOpenApi>());
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.Configure<SimulatorOptions>(builder.Configuration.GetSection(SimulatorOptions.Section));

builder.Services.AddScoped<TenantContext>();
builder.Services.AddScoped<ITenantContext>(sp => sp.GetRequiredService<TenantContext>());
var connectionString = DatabaseConnection.Resolve(builder.Configuration);
builder.Services.AddDbContext<SimulatorDbContext>(options => SimulatorDbContext.Configure(options, connectionString));

builder.Services.AddSingleton<ScenarioCleanup>();
builder.Services.AddHostedService<ScenarioCleanupService>();

builder.Services.AddHealthChecks().AddDbContextCheck<SimulatorDbContext>("postgres", tags: ["ready"]);

var app = builder.Build();

// `dotnet run -- migrate` applies EF Core migrations as rg_simulator and exits. Migrations are a separate
// deployment step, never run implicitly at start-up, so several instances can't race each other.
if (args.Contains("migrate", StringComparer.OrdinalIgnoreCase))
{
    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<SimulatorDbContext>().Database.MigrateAsync();
    app.Logger.LogInformation("Simulator migrations applied.");
    return;
}

TenantIdentity.EnsureVerifierConfigured(app.Services, app.Configuration);

app.UseExceptionHandler();
app.UseRelayGridCorrelation();
app.UseStatusCodePages();
app.UseRequestBodyLimit();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    // Interactive API explorer at /scalar (Development only). Its assets are served by this process, not a CDN.
    // Everything that could send data to Scalar's cloud (telemetry, AI agent, MCP, share/deploy tools) is disabled:
    // the project must stay on this machine.
    app.MapScalarApiReference(options => options
        .WithTitle("RelayGrid · Failure Simulator (local)")
        .DisableTelemetry()
        .DisableAgent()
        .DisableMcp()
        .HideDeveloperTools()
        .AddPreferredSecuritySchemes(DevTenantOpenApi.SchemeName)
        .AddApiKeyAuthentication(DevTenantOpenApi.SchemeName, apiKey => apiKey.Value = DevTenantOpenApi.ExampleTenantId)
        .DisableDefaultFonts()
        .HideClientButton());
}

app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = check => check.Tags.Contains("ready") });

app.MapGroup("/v1")
    .AddEndpointFilter(TenantFilter.InvokeAsync)
    .MapScenariosApi();

app.MapHooksApi();

await app.RunAsync();

/// <summary>Entry-point marker for WebApplicationFactory (several services share one test project).</summary>
public sealed partial class SimulatorEntryPoint;
