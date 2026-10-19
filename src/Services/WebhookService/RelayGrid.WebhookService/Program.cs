using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using RelayGrid.WebhookService.Api;
using RelayGrid.WebhookService.Domain;
using RelayGrid.WebhookService.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

if (builder.Configuration.GetValue<bool>("DevAuth:Enabled") && builder.Environment.IsProduction())
{
    throw new InvalidOperationException("DevAuth:Enabled must not be true in Production. It is a development-only shortcut (SECURITY.md §11).");
}

builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<BadRequestExceptionHandler>();
// Throw on unreadable bodies in every environment so BadRequestExceptionHandler always shapes the response.
builder.Services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = true);
builder.Services.AddOpenApi();
builder.Services.AddSingleton(TimeProvider.System);

builder.Services.Configure<EndpointUrlPolicyOptions>(builder.Configuration.GetSection("Endpoints"));
builder.Services.AddSingleton(sp => new EndpointUrlPolicy(sp.GetRequiredService<IOptions<EndpointUrlPolicyOptions>>().Value));

builder.Services.AddScoped<TenantContext>();
builder.Services.AddScoped<ITenantContext>(sp => sp.GetRequiredService<TenantContext>());
var connectionString = DatabaseConnection.Resolve(builder.Configuration);
builder.Services.AddDbContext<WebhooksDbContext>(options => WebhooksDbContext.Configure(options, connectionString));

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

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseManagementApiBodyLimit();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = check => check.Tags.Contains("ready") });

app.MapGroup("/v1")
    .AddEndpointFilter(DevTenantFilter.InvokeAsync)
    .MapEndpointsApi();

await app.RunAsync();

public partial class Program;
