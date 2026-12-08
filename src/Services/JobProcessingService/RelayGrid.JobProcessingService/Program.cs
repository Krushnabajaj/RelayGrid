using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.EntityFrameworkCore;
using RelayGrid.Security.Identity;
using Microsoft.Extensions.Options;
using RelayGrid.Contracts;
using RelayGrid.JobProcessingService.Api;
using RelayGrid.JobProcessingService.Delivery;
using RelayGrid.JobProcessingService.Dispatch;
using RelayGrid.JobProcessingService.Infrastructure;
using RelayGrid.Messaging;
using RelayGrid.Observability;
using RelayGrid.Outbound;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);
builder.AddRelayGridObservability("job-service");

if (builder.Configuration.GetValue<bool>("DevAuth:Enabled") && builder.Environment.IsProduction())
{
    throw new InvalidOperationException("DevAuth:Enabled must not be true in Production. It is a development-only shortcut (SECURITY.md §11).");
}

// Tenants come from the Gateway's signed identity token (SECURITY.md §2); see TenantFilter.
builder.Services.AddInternalIdentityVerifier(builder.Configuration, audience: "job-service");

builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();
builder.Services.AddSingleton(TimeProvider.System);
// Leave room for the dispatcher's drain (WorkerOptions.DrainTimeout) before the host gives up on shutdown.
builder.Services.Configure<HostOptions>(o => o.ShutdownTimeout = TimeSpan.FromSeconds(40));

builder.Services.AddScoped<TenantContext>();
builder.Services.AddScoped<ITenantContext>(sp => sp.GetRequiredService<TenantContext>());
var connectionString = DatabaseConnection.Resolve(builder.Configuration);
builder.Services.AddDbContext<JobsDbContext>((sp, options) =>
{
    JobsDbContext.Configure(options, connectionString);
    options.AddOutboxInterceptor(sp);
});

// Messaging: consume delivery requests and cancellations; publish attempt results through the outbox.
builder.Services.AddRabbitMq(builder.Configuration, clientName: "job-service");
builder.Services.AddOutboxRelay<JobsDbContext>(builder.Configuration);
// Job creation is an idempotent insert (ON CONFLICT on the dedup key), so order doesn't matter and messages can be
// handled concurrently; one at a time capped intake at about 65 a second (docs/PERFORMANCE_RESULTS.md).
builder.Services.AddMessageConsumer<JobsDbContext, DeliveryRequestedV1, DeliveryRequestedHandler>(
    Topology.JobsDeliveryRequestedQueue, "job-service.delivery-requested", concurrency: 8);
builder.Services.AddMessageConsumer<JobsDbContext, DeliveryCancelRequestedV1, DeliveryCancelRequestedHandler>(Topology.JobsDeliveryCancelRequestedQueue, "job-service.delivery-cancel-requested");

// Dispatch.
builder.Services.Configure<WorkerOptions>(builder.Configuration.GetSection(WorkerOptions.Section));
builder.Services.AddSingleton<WorkerIdentity>();
builder.Services.AddSingleton<DispatchSignal>();
builder.Services.AddScoped<JobStore>();
builder.Services.AddSingleton<Dispatcher>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<Dispatcher>());
builder.Services.AddHostedService<HeartbeatService>();

// Delivery: the internal client talks to the Webhook Service; the delivery client talks to the outside world.
builder.Services.Configure<OutboundOptions>(builder.Configuration.GetSection(OutboundOptions.Section));
var internalToken = builder.Configuration["Internal:Token"] ?? builder.Configuration["RG_INTERNAL_TOKEN"];
if (string.IsNullOrWhiteSpace(internalToken))
{
    throw new InvalidOperationException("Internal:Token (or RG_INTERNAL_TOKEN) is required to call the Webhook Service. Run `bash scripts/setup/init-env.sh --add-missing`.");
}

builder.Services.AddHttpClient(WebhookDeliveryExecutor.DispatchClient, (sp, client) =>
{
    client.BaseAddress = new Uri(builder.Configuration["WebhookService:BaseUrl"] ?? "http://localhost:5101");
    client.Timeout = TimeSpan.FromSeconds(5);
    client.DefaultRequestHeaders.Add(DeliveryDispatchSpecV1.InternalTokenHeader, internalToken);
});
builder.Services.AddHttpClient(WebhookDeliveryExecutor.DeliveryClient, client => client.Timeout = Timeout.InfiniteTimeSpan) // per-attempt timeout instead
    .ConfigurePrimaryHttpMessageHandler(sp => SsrfGuard.CreateHandler(sp.GetRequiredService<IOptions<OutboundOptions>>().Value))
    .SetHandlerLifetime(Timeout.InfiniteTimeSpan); // the handler itself recycles connections (PooledConnectionLifetime)
builder.Services.AddScoped<IDeliveryExecutor, WebhookDeliveryExecutor>();

builder.Services.AddHealthChecks().AddDbContextCheck<JobsDbContext>("postgres", tags: ["ready"]);

var app = builder.Build();

if (args.Contains("migrate", StringComparer.OrdinalIgnoreCase))
{
    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<JobsDbContext>().Database.MigrateAsync();
    app.Logger.LogInformation("Job Service migrations applied.");
    return;
}

TenantIdentity.EnsureVerifierConfigured(app.Services, app.Configuration);

app.UseExceptionHandler();
app.UseRelayGridCorrelation();
app.UseStatusCodePages();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    // Same privacy settings as the Webhook Service: local assets, no telemetry, no AI/MCP/share features.
    app.MapScalarApiReference(options => options
        .WithTitle("RelayGrid · Job Service (local)")
        .DisableTelemetry()
        .DisableAgent()
        .DisableMcp()
        .HideDeveloperTools()
        .DisableDefaultFonts()
        .HideClientButton());
}

app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = check => check.Tags.Contains("ready") });

app.MapGroup("/v1")
    .AddEndpointFilter(TenantFilter.InvokeAsync)
    .MapJobsApi();

await app.RunAsync();

/// <summary>Entry-point marker for WebApplicationFactory (several services share one test project).</summary>
public sealed partial class JobServiceEntryPoint;
