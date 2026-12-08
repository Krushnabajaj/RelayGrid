using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using RelayGrid.JobProcessingService.Delivery;
using RelayGrid.JobProcessingService.Infrastructure;
using RelayGrid.Outbound;
using RelayGrid.WebhookService.Api;
using RelayGrid.WebhookService.Infrastructure;

namespace RelayGrid.IntegrationTests.Infrastructure;

/// <summary>Connection details for one isolated environment: a database and a RabbitMQ virtual host.</summary>
public sealed record TestEnvironment(DatabaseFixture Database, BrokerFixture Broker, string DatabaseName, string VirtualHost)
{
    public const string SecretsKey = "integration-tests-secrets-key-0123456789";
    public const string InternalToken = "integration-tests-internal-token-0123";

    /// <summary>A private database plus a private broker vhost: services in it can't see or steal other tests' work.</summary>
    public static async Task<TestEnvironment> CreateIsolatedAsync(DatabaseFixture database, BrokerFixture broker, string name)
    {
        var databaseName = await database.CreateDatabaseAsync(name);
        var vhost = await broker.CreateVirtualHostAsync(name);
        return new TestEnvironment(database, broker, databaseName, vhost);
    }

    public IEnumerable<KeyValuePair<string, string?>> BrokerSettings() =>
    [
        new("RabbitMq:Host", Broker.Host),
        new("RabbitMq:Port", Broker.Port.ToString(System.Globalization.CultureInfo.InvariantCulture)),
        new("RabbitMq:Username", BrokerFixture.Username),
        new("RabbitMq:Password", BrokerFixture.Password),
        new("RabbitMq:VirtualHost", VirtualHost),
    ];
}

/// <summary>The Webhook Service in memory, configured for a <see cref="TestEnvironment"/>.</summary>
public class WebhookServiceHost(Func<TestEnvironment> environment) : WebApplicationFactory<WebhookServiceEntryPoint>
{
    /// <summary>A client that calls as <paramref name="tenantId"/> with a Gateway-signed identity token.</summary>
    public HttpClient CreateClientForTenant(Guid tenantId) => CreateDefaultClient(new TestIdentity.Handler(tenantId, "webhook-service"));

    /// <summary>A client using the development-only tenant header instead of a token.</summary>
    public HttpClient CreateDevHeaderClient(Guid tenantId)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Add(TenantFilter.HeaderName, tenantId.ToString());
        return client;
    }

    public async Task MigrateAsync()
    {
        await using var scope = Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<WebhooksDbContext>().Database.MigrateAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        var env = environment();
        builder.UseEnvironment("Development");
        // UseSetting (not ConfigureAppConfiguration) so the values exist before Program reads them.
        builder.UseSetting("ConnectionStrings:Webhooks", env.Database.ConnectionStringFor("webhooks", env.DatabaseName));
        builder.UseSetting("DevAuth:Enabled", "true");
        builder.UseSetting("InternalIdentity:PublicKey", TestIdentity.PublicKey);
        builder.UseSetting("Secrets:EncryptionKey", TestEnvironment.SecretsKey);
        builder.UseSetting("Internal:Token", TestEnvironment.InternalToken);
        foreach (var (key, value) in env.BrokerSettings())
        {
            builder.UseSetting(key, value);
        }

        builder.ConfigureTestServices(services => services.AddSingleton<Microsoft.Extensions.Logging.ILoggerProvider>(LogCapture.Instance));
    }
}

/// <summary>
/// The Job Service in memory. It calls the Webhook Service's internal API through the in-memory test server, and
/// delivers through the real SSRF-guarded handler with a fake DNS resolver, so tests never resolve or contact any
/// host outside this machine.
/// </summary>
public sealed class JobServiceHost(TestEnvironment environment, WebhookServiceHost webhooks, IReadOnlyDictionary<string, IPAddress> dns)
    : WebApplicationFactory<JobServiceEntryPoint>
{
    public async Task MigrateAsync()
    {
        await using var scope = Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<JobsDbContext>().Database.MigrateAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:Jobs", environment.Database.ConnectionStringFor("jobs", environment.DatabaseName));
        builder.UseSetting("DevAuth:Enabled", "true");
        builder.UseSetting("InternalIdentity:PublicKey", TestIdentity.PublicKey);
        builder.UseSetting("Internal:Token", TestEnvironment.InternalToken);
        builder.UseSetting("Worker:SafetySweepInterval", "00:00:05");
        builder.UseSetting("Worker:DrainTimeout", "00:00:03");
        foreach (var (key, value) in environment.BrokerSettings())
        {
            builder.UseSetting(key, value);
        }

        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<Microsoft.Extensions.Logging.ILoggerProvider>(LogCapture.Instance);
            services.AddHttpClient(WebhookDeliveryExecutor.DispatchClient).ConfigurePrimaryHttpMessageHandler(() => webhooks.Server.CreateHandler());
            services.AddHttpClient(WebhookDeliveryExecutor.DeliveryClient).ConfigurePrimaryHttpMessageHandler(sp =>
                SsrfGuard.CreateHandler(sp.GetRequiredService<IOptions<OutboundOptions>>().Value, (host, _) =>
                    dns.TryGetValue(host, out var address)
                        ? Task.FromResult(new[] { address })
                        : throw new HttpRequestException(HttpRequestError.NameResolutionError, $"Test DNS: '{host}' is not resolvable (tests never leave this machine).")));
        });
    }
}
