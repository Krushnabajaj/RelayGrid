using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RelayGrid.WebhookService.Api;
using RelayGrid.WebhookService.Infrastructure;

[assembly: AssemblyFixture(typeof(RelayGrid.IntegrationTests.Infrastructure.WebhookServiceFactory))]

namespace RelayGrid.IntegrationTests.Infrastructure;

/// <summary>
/// Hosts the real Webhook Service in memory against a real PostgreSQL container, connecting as rg_webhooks.
/// One instance (and one container) is shared by the whole test assembly.
/// </summary>
public sealed class WebhookServiceFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public DatabaseFixture Database { get; } = new();

    public HttpClient CreateClientForTenant(Guid tenantId)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Add(DevTenantFilter.HeaderName, tenantId.ToString());
        return client;
    }

    public async ValueTask InitializeAsync()
    {
        await Database.InitializeAsync();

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
    }

    async ValueTask IAsyncDisposable.DisposeAsync()
    {
        await base.DisposeAsync();
        await Database.DisposeAsync();
    }
}
