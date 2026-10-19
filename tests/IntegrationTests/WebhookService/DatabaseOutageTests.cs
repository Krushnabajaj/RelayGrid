using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using RelayGrid.IntegrationTests.Infrastructure;
using RelayGrid.WebhookService.Api;

namespace RelayGrid.IntegrationTests.WebhookService;

/// <summary>When PostgreSQL is unreachable nothing can be stored durably, so the API must say 503, not 202 or 500.</summary>
public sealed class DatabaseOutageTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Event_acceptance_returns_503_with_retry_after_and_readiness_fails()
    {
        await using var factory = new UnreachableDatabaseFactory();
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add(DevTenantFilter.HeaderName, Guid.CreateVersion7().ToString());

        var response = await client.PostAsJsonAsync("/v1/events", new { eventType = "invoice.paid", payload = new { id = 1 } }, Ct);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("5", response.Headers.RetryAfter?.Delta?.TotalSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains("nothing was stored", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.GetAsync("/health/ready", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/live", Ct)).StatusCode);
    }

    private sealed class UnreachableDatabaseFactory : WebApplicationFactory<WebhookServiceEntryPoint>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            // Port 1 on loopback: connection refused immediately, no waiting for a timeout.
            builder.UseSetting("ConnectionStrings:Webhooks", "Host=127.0.0.1;Port=1;Database=relaygrid;Username=rg_webhooks;Password=x;Timeout=3");
            builder.UseSetting("DevAuth:Enabled", "true");
            builder.UseSetting("RabbitMq:Host", "127.0.0.1");
            builder.UseSetting("RabbitMq:Port", "1");
            builder.UseSetting("Secrets:EncryptionKey", WebhookServiceFactory.SecretsKey);
        }
    }
}
