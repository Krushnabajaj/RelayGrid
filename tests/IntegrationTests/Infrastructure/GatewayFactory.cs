using System.Collections.Concurrent;
using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using RelayGrid.Gateway;
using RelayGrid.Policy.Infrastructure;
using RelayGrid.Policy.Services;
using RelayGrid.Security.Identity;

namespace RelayGrid.IntegrationTests.Infrastructure;

/// <summary>
/// Hosts the real Gateway in memory against the shared PostgreSQL container (as rg_policy), the Redis container, and
/// <see cref="DownstreamStub"/> as every upstream service. Tests create as many instances as they need (for example two
/// Gateways sharing one Redis); each instance is cheap and isolated by tenant.
/// </summary>
public sealed class GatewayFactory : WebApplicationFactory<GatewayApp>
{
    /// <summary>Test-only header that sets the client address seen by the Gateway (TestServer has none).</summary>
    public const string ClientIpHeader = "X-Test-Client-Ip";

    public static readonly (string PrivatePem, string PublicPem) IdentityKeyPair = IdentityKeys.Generate();

    private static readonly SemaphoreSlim MigrationLock = new(1, 1);
    private static readonly HashSet<string> Migrated = [];

    private readonly Dictionary<string, string?> _settings;
    private readonly string _environment;

    private GatewayFactory(Dictionary<string, string?> settings, string environment)
    {
        _settings = settings;
        _environment = environment;
    }

    public GatewayLogCapture Logs { get; } = new();

    /// <summary>
    /// Creates a Gateway wired to the test containers. <paramref name="overrides"/> replace any setting
    /// (for example <c>Policy:AuthCacheTtl</c> or <c>Redis:Connection</c>).
    /// </summary>
    public static async Task<GatewayFactory> CreateAsync(
        DatabaseFixture database, RedisFixture redis, DownstreamStub stub, IDictionary<string, string?>? overrides = null, string environment = "Development")
    {
        var connectionString = database.ConnectionStringFor("policy");
        await EnsureMigratedAsync(connectionString);

        var settings = new Dictionary<string, string?>
        {
            ["ConnectionStrings:Policy"] = connectionString,
            ["Redis:Connection"] = redis.ConnectionString,
            ["Redis:Password"] = string.Empty,
            ["InternalIdentity:PrivateKey"] = IdentityKeyPair.PrivatePem,
            ["Gateway:ForwardDevTenantHeader"] = environment == "Development" ? "true" : "false",
            ["Policy:SimulatorBaseUrl"] = "http://localhost:5103",
            ["ReverseProxy:Clusters:webhook-service:Destinations:primary:Address"] = stub.BaseUrl,
            ["ReverseProxy:Clusters:simulator:Destinations:primary:Address"] = stub.BaseUrl,
            ["ReverseProxy:Clusters:job-service:Destinations:primary:Address"] = stub.BaseUrl,
        };
        foreach (var (key, value) in overrides ?? new Dictionary<string, string?>())
        {
            settings[key] = value;
        }

        return new GatewayFactory(settings, environment);
    }

    /// <summary>A client that authenticates with <paramref name="apiKey"/> (if any) from <paramref name="clientIp"/>.</summary>
    public HttpClient CreateClient(string? apiKey, string clientIp = "203.0.113.10")
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Add(ClientIpHeader, clientIp);
        if (apiKey is not null)
        {
            client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", apiKey);
        }

        return client;
    }

    /// <summary>Creates a standard tenant (optionally with custom limits) through the Policy module, as the CLI does.</summary>
    public async Task<TenantWithKey> CreateTenantAsync(PolicyChange? limits = null)
    {
        await using var scope = Services.CreateAsyncScope();
        var tenants = scope.ServiceProvider.GetRequiredService<TenantService>();
        var created = await tenants.CreateStandardAsync($"test-{Guid.NewGuid():N}"[..20], RelayGrid.Policy.Domain.AuditContext.Cli, CancellationToken.None);
        if (limits is not null)
        {
            await tenants.UpdatePolicyAsync(created.Tenant.Id, limits, RelayGrid.Policy.Domain.AuditContext.Cli, CancellationToken.None);
        }

        return created;
    }

    public async Task<T> WithDbAsync<T>(Func<PolicyDbContext, Task<T>> query)
    {
        await using var scope = Services.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<PolicyDbContext>());
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(_environment);
        // UseSetting (not ConfigureAppConfiguration) so the values exist before the Gateway reads them.
        foreach (var (key, value) in _settings)
        {
            builder.UseSetting(key, value);
        }

        builder.ConfigureServices(services =>
        {
            services.AddSingleton<IStartupFilter, ClientIpStartupFilter>();
            services.AddSingleton<ILoggerProvider>(Logs);
        });
    }

    private static async Task EnsureMigratedAsync(string connectionString)
    {
        await MigrationLock.WaitAsync();
        try
        {
            if (Migrated.Add(connectionString))
            {
                // Same path as `dotnet run -- migrate`: migrations run as the module's own role.
                var options = new DbContextOptionsBuilder<PolicyDbContext>();
                PolicyDbContext.Configure(options, connectionString);
                await using var db = new PolicyDbContext(options.Options);
                await db.Database.MigrateAsync();
            }
        }
        finally
        {
            MigrationLock.Release();
        }
    }

    private sealed class ClientIpStartupFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use(async (context, nextMiddleware) =>
            {
                if (IPAddress.TryParse(context.Request.Headers[ClientIpHeader], out var address))
                {
                    context.Connection.RemoteIpAddress = address;
                }

                await nextMiddleware(context);
            });
            next(app);
        };
    }
}

/// <summary>Collects every log message (with exception text) so tests can assert that no secret was logged.</summary>
public sealed class GatewayLogCapture : ILoggerProvider
{
    private readonly ConcurrentQueue<string> _lines = new();

    public IReadOnlyCollection<string> Lines => _lines;

    public ILogger CreateLogger(string categoryName) => new Logger(categoryName, _lines);

    public void Dispose()
    {
    }

    private sealed class Logger(string category, ConcurrentQueue<string> lines) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
        {
            lines.Enqueue($"{category} scope: {state}");
            return null;
        }

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            lines.Enqueue($"{logLevel} {category}: {formatter(state, exception)} {exception}");
    }
}
