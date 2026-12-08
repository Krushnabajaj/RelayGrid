using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.EntityFrameworkCore;
using RelayGrid.Security.Identity;
using Microsoft.Extensions.Options;
using RelayGrid.Contracts;
using RelayGrid.Messaging;
using RelayGrid.Observability;
using RelayGrid.WebhookService.Api;
using RelayGrid.WebhookService.Domain;
using RelayGrid.WebhookService.Infrastructure;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);
builder.AddRelayGridObservability("webhook-service");

if (builder.Configuration.GetValue<bool>("DevAuth:Enabled") && builder.Environment.IsProduction())
{
    throw new InvalidOperationException("DevAuth:Enabled must not be true in Production. It is a development-only shortcut (SECURITY.md §11).");
}

// Tenants come from the Gateway's signed identity token (SECURITY.md §2); see TenantFilter.
builder.Services.AddInternalIdentityVerifier(builder.Configuration, audience: "webhook-service");

builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<DatabaseUnavailableExceptionHandler>();
builder.Services.AddExceptionHandler<BadRequestExceptionHandler>();
// Throw on unreadable bodies in every environment so BadRequestExceptionHandler always shapes the response.
builder.Services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = true);
builder.Services.AddOpenApi(options => options.AddDocumentTransformer<DevTenantOpenApi>());
builder.Services.AddSingleton(TimeProvider.System);

builder.Services.Configure<EndpointUrlPolicyOptions>(builder.Configuration.GetSection("Endpoints"));
builder.Services.AddSingleton(sp => new EndpointUrlPolicy(sp.GetRequiredService<IOptions<EndpointUrlPolicyOptions>>().Value));

builder.Services.AddScoped<TenantContext>();
builder.Services.AddScoped<ITenantContext>(sp => sp.GetRequiredService<TenantContext>());
var connectionString = DatabaseConnection.Resolve(builder.Configuration);
builder.Services.AddDbContext<WebhooksDbContext>((sp, options) =>
{
    WebhooksDbContext.Configure(options, connectionString);
    options.AddOutboxInterceptor(sp); // wakes the outbox relay right after commits
});

// Messaging: outbox rows are published to RabbitMQ by a background relay (ADR-0005). The broker is not needed to
// accept events, so its health check reports Degraded, not Unhealthy.
builder.Services.AddRabbitMq(builder.Configuration, clientName: "webhook-service");
builder.Services.AddOutboxRelay<WebhooksDbContext>(builder.Configuration);
// Results are handled concurrently (the handler locks the delivery row; see AttemptCompletedHandler).
builder.Services.AddMessageConsumer<WebhooksDbContext, DeliveryAttemptCompletedV1, AttemptCompletedHandler>(
    Topology.WebhooksAttemptCompletedQueue, consumerName: "webhook-service.attempt-completed", concurrency: 8);

builder.Services.Configure<PendingSweepOptions>(builder.Configuration.GetSection(PendingSweepOptions.Section));
builder.Services.AddSingleton<PendingDeliverySweeper>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<PendingDeliverySweeper>());

// Signing secrets are encrypted at rest; fail at start-up (not at first use) if the key is missing.
builder.Services.AddSingleton(SecretProtector.FromConfiguration(builder.Configuration));

builder.Services.AddHealthChecks().AddDbContextCheck<WebhooksDbContext>("postgres", tags: ["ready"]);

var app = builder.Build();

// `dotnet run -- migrate` applies EF Core migrations as rg_webhooks and exits. Migrations are a separate
// deployment step, never run implicitly at start-up, so several instances can't race each other.
if (args.Contains("migrate", StringComparer.OrdinalIgnoreCase))
{
    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<WebhooksDbContext>().Database.MigrateAsync();
    app.Logger.LogInformation("Webhook Service migrations applied.");
    return;
}

TenantIdentity.EnsureVerifierConfigured(app.Services, app.Configuration);

app.UseExceptionHandler();
app.UseRelayGridCorrelation();
app.UseStatusCodePages();
app.UseManagementApiBodyLimit();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    // Interactive API explorer at /scalar (Development only). Its assets are served by this process, not a CDN.
    // Everything that could send data to Scalar's cloud (telemetry, AI agent, MCP, share/deploy tools) is disabled:
    // the project must stay on this machine.
    app.MapScalarApiReference(options => options
        .WithTitle("RelayGrid · Webhook Service (local)")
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
    .MapEndpointsApi()
    .MapEventsApi()
    .MapDeliveriesApi()
    .MapStatsApi()
    .MapEventTypesApi();

app.MapInternalApi();

await app.RunAsync();

/// <summary>Entry-point marker for WebApplicationFactory (several services share one test project).</summary>
public sealed partial class WebhookServiceEntryPoint;
