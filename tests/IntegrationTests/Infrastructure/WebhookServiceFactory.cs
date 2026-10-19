using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RelayGrid.WebhookService.Api;
using RelayGrid.WebhookService.Infrastructure;

[assembly: AssemblyFixture(typeof(RelayGrid.IntegrationTests.Infrastructure.WebhookServiceFactory))]

namespace RelayGrid.IntegrationTests.Infrastructure;

/// <summary>
/// Hosts the real Webhook Service in memory against real PostgreSQL and RabbitMQ containers, connecting to the
/// database as rg_webhooks. One instance (and one set of containers) is shared by the whole test assembly.
/// </summary>
public sealed class WebhookServiceFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string SecretsKey = "integration-tests-secrets-key-0123456789";
    public const string InternalToken = "integration-tests-internal-token-0123";

    public DatabaseFixture Database { get; } = new();

    public BrokerFixture Broker { get; } = new();

    public HttpClient CreateClientForTenant(Guid tenantId)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Add(DevTenantFilter.HeaderName, tenantId.ToString());
        return client;
    }

    public async ValueTask InitializeAsync()
    {
        await Task.WhenAll(Database.InitializeAsync().AsTask(), Broker.InitializeAsync().AsTask());

        // Same path as `dotnet run -- migrate`: migrations run as the service's own role.
        await using var scope = Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<WebhooksDbContext>().Database.MigrateAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        // UseSetting (not ConfigureAppConfiguration) so the values exist before Program reads them.
        builder.UseSetting("ConnectionStrings:Webhooks", Database.ConnectionStringFor("webhooks"));
        builder.UseSetting("DevAuth:Enabled", "true");
        builder.UseSetting("RabbitMq:Host", Broker.Host);
        builder.UseSetting("RabbitMq:Port", Broker.Port.ToString(System.Globalization.CultureInfo.InvariantCulture));
        builder.UseSetting("RabbitMq:Username", BrokerFixture.Username);
        builder.UseSetting("RabbitMq:Password", BrokerFixture.Password);
        builder.UseSetting("Secrets:EncryptionKey", SecretsKey);
        builder.UseSetting("Internal:Token", InternalToken);
    }

    async ValueTask IAsyncDisposable.DisposeAsync()
    {
        await base.DisposeAsync();
        await Database.DisposeAsync();
        await Broker.DisposeAsync();
    }
}
