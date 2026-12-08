using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Options;
using RelayGrid.Gateway.Api;
using RelayGrid.Gateway.Edge;
using RelayGrid.Gateway.Proxy;
using RelayGrid.Gateway.RateLimiting;
using RelayGrid.Gateway.Redis;
using RelayGrid.Observability;
using RelayGrid.Policy;
using RelayGrid.Policy.Services;
using RelayGrid.Security.Identity;
using Scalar.AspNetCore;

namespace RelayGrid.Gateway;

/// <summary>
/// Entry point. An explicit class (not top-level statements) so the test project, which also references the Webhook
/// Service's global <c>Program</c>, can name this one unambiguously: <c>WebApplicationFactory&lt;GatewayApp&gt;</c>.
/// </summary>
public sealed class GatewayApp
{
    public static async Task<int> Main(string[] args)
    {
        if (GatewayCommands.Find(args) is not { } command)
        {
            await Build(args).RunAsync();
            return 0;
        }

        WebApplication app;
        try
        {
            app = Build(args);
        }
        catch (InvalidOperationException e)
        {
            // Configuration problems (for example no connection string outside Development): a message, not a stack trace.
            await Console.Error.WriteLineAsync(e.Message);
            return 1;
        }

        return await GatewayCommands.RunAsync(app, command, args);
    }

    public static WebApplication Build(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.AddRelayGridObservability("gateway", GatewayMetrics.MeterName);
        var configuration = builder.Configuration;

        builder.Services.AddOptions<GatewayOptions>()
            .Bind(configuration.GetSection(GatewayOptions.Section))
            .Validate(o => o.KeyWriteRatePerSec > 0 && o.KeyWriteBurst >= 1 && o.SandboxCreationsPerHour >= 1, "Gateway rate limits must be positive.")
            .ValidateOnStart();
        if (configuration.GetValue<bool>($"{GatewayOptions.Section}:{nameof(GatewayOptions.ForwardDevTenantHeader)}") && !builder.Environment.IsDevelopment())
        {
            throw new InvalidOperationException("Gateway:ForwardDevTenantHeader is a Development-only transition aid (SECURITY.md §11) and must not be enabled outside Development.");
        }

        builder.Services.AddProblemDetails(options => options.CustomizeProblemDetails = context =>
            context.ProblemDetails.Extensions["correlationId"] = context.HttpContext.TraceIdentifier);
        builder.Services.AddExceptionHandler<BadRequestExceptionHandler>();
        // Throw on unreadable bodies in every environment so BadRequestExceptionHandler always shapes the response.
        builder.Services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = true);
        builder.Services.AddOpenApi(options => options.AddDocumentTransformer<GatewayOpenApi>());
        builder.Services.AddSingleton(TimeProvider.System);

        // Redis: shared rate-limit buckets, quotas and key-revocation broadcasts. Optional at run time (degraded mode).
        var redisOptions = configuration.GetSection(RedisOptions.Section).Get<RedisOptions>() ?? new RedisOptions();
        // REDIS_PASSWORD (from .env) applies only when Redis:Password is absent; an explicit empty value means "no password".
        if (configuration[$"{RedisOptions.Section}:{nameof(RedisOptions.Password)}"] is null && configuration["REDIS_PASSWORD"] is { Length: > 0 } redisPassword)
        {
            redisOptions.Password = redisPassword;
        }

        builder.Services.AddSingleton(redisOptions);
        builder.Services.AddSingleton<RedisConnection>();
        builder.Services.AddSingleton<IKeyRevocationBus, RedisKeyRevocationBus>();
        builder.Services.AddHostedService<KeyRevocationSubscriber>();
        builder.Services.AddSingleton<GatewayMetrics>();
        builder.Services.AddSingleton<InProcessTokenBuckets>();
        builder.Services.AddSingleton<RedisFailureGate>();
        builder.Services.AddSingleton<RateLimiter>();
        builder.Services.AddSingleton<DailyEventQuota>();

        // Policy module (schema `policy`, role rg_policy) and the internal identity token issuer.
        builder.Services.AddPolicyModule(configuration);
        builder.Services.AddInternalIdentityIssuer(configuration);

        builder.Services.AddHealthChecks().Add(new HealthCheckRegistration(
            "redis", sp => new RedisHealthCheck(sp.GetRequiredService<RedisConnection>()), HealthStatus.Degraded, ["ready"]));

        builder.Services.AddReverseProxy()
            .LoadFromConfig(configuration.GetSection("ReverseProxy"))
            .AddTransforms<IdentityForwarding>();

        var app = builder.Build();
        if (GatewayCommands.Find(args) is null)
        {
            Configure(app);
        }

        return app;
    }

    private static void Configure(WebApplication app)
    {
        // Fail at start-up, with a clear message, rather than on the first forwarded request.
        try
        {
            app.Services.GetRequiredService<InternalIdentityIssuer>();
        }
        catch (InvalidOperationException e)
        {
            throw new InvalidOperationException(
                "The Gateway needs its internal identity signing key. Run 'bash scripts/setup/init-env.sh' (it adds RG_IDENTITY_PRIVATE_KEY / RG_IDENTITY_PUBLIC_KEY to .env) and load .env, or set InternalIdentity:PrivateKey.", e);
        }

        if (string.IsNullOrWhiteSpace(app.Services.GetRequiredService<IOptions<PolicyOptions>>().Value.SimulatorBaseUrl))
        {
            app.Logger.LogWarning("Policy:SimulatorBaseUrl is not set: sandbox tenants cannot register any endpoint.");
        }

        app.UseExceptionHandler();
        app.UseStatusCodePages();
        var dashboard = DashboardFiles(app);
        if (dashboard is not null)
        {
            app.UseStaticFiles(new StaticFileOptions { FileProvider = dashboard });
        }

        // Order matters: strip forged headers and tag the request, authenticate and authorise (headers only), charge
        // the rate limit, and only then read the body (size limit, sandbox destination rule).
        app.UseMiddleware<CorrelationMiddleware>();
        app.UseMiddleware<ApiKeyAuthenticationMiddleware>();
        app.UseMiddleware<RateLimitMiddleware>();
        app.UseMiddleware<BodyLimitMiddleware>();
        app.UseMiddleware<SandboxDestinationGuard>();

        if (app.Environment.IsDevelopment())
        {
            app.MapOpenApi();
            // Interactive API explorer at /scalar (Development only). Its assets are served by this process, not a CDN.
            // Everything that could send data to Scalar's cloud (telemetry, AI agent, MCP, share/deploy tools) is disabled:
            // the project must stay on this machine.
            app.MapScalarApiReference(options => options
                .WithTitle("RelayGrid · Gateway (local)")
                .DisableTelemetry()
                .DisableAgent()
                .DisableMcp()
                .HideDeveloperTools()
                .AddPreferredSecuritySchemes(GatewayOpenApi.SchemeName)
                .DisableDefaultFonts()
                .HideClientButton());
        }

        app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
        app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = check => check.Tags.Contains("ready") });

        app.MapGroup("/v1").MapGatewayApi();
        app.MapReverseProxy(proxy => proxy.Use(ProxyErrors.InvokeAsync));

        // Client-side routes (/app/…) of the dashboard. /v1, /internal and /health never reach this: the middleware
        // above answers unknown API paths with 404 first.
        if (dashboard is not null)
        {
            app.MapFallbackToFile("index.html", new StaticFileOptions { FileProvider = dashboard });
        }
    }

    private static PhysicalFileProvider? DashboardFiles(WebApplication app)
    {
        var configured = app.Services.GetRequiredService<IOptions<GatewayOptions>>().Value.WebRoot;
        if (string.IsNullOrWhiteSpace(configured))
        {
            return null;
        }

        var root = Path.GetFullPath(configured, app.Environment.ContentRootPath);
        if (!File.Exists(Path.Combine(root, "index.html")))
        {
            app.Logger.LogWarning("Gateway:WebRoot is {Root}, but it has no index.html; the dashboard is not served. Build it with 'npm run build' in src/Web.", root);
            return null;
        }

        app.Logger.LogInformation("Serving the dashboard from {Root}", root);
        return new PhysicalFileProvider(root);
    }
}
