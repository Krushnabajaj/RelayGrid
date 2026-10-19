using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Npgsql;
using RelayGrid.Contracts;
using RelayGrid.IntegrationTests.Infrastructure;
using RelayGrid.WebhookService.Api;

namespace RelayGrid.IntegrationTests.Messaging;

/// <summary>End to end through a real broker: an accepted event leaves the Webhook Service as delivery.requested messages.</summary>
public sealed class EventPublishingTests(WebhookServiceFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Accepted_event_is_published_as_delivery_requested_with_metadata_and_marked_published()
    {
        await using var tap = await factory.Broker.TapAsync(DeliveryRequestedV1.Type);
        var client = factory.CreateClientForTenant(Guid.CreateVersion7());
        var endpoint = await (await client.PostAsJsonAsync("/v1/endpoints", new { url = "https://hooks.example.com/a", retryPolicy = "demo-fast" }, Ct))
            .Content.ReadFromJsonAsync<EndpointResponse>(Ct);
        await client.PostAsJsonAsync($"/v1/endpoints/{endpoint!.Id}/subscriptions", new { eventType = "order.shipped" }, Ct);

        var accepted = await (await client.PostAsJsonAsync("/v1/events", new { eventType = "order.shipped", payload = new { orderId = "o_1" } }, Ct))
            .Content.ReadFromJsonAsync<EventAcceptedResponse>(Ct);
        var deliveryId = Guid.ParseExact(accepted!.Deliveries.Single().Id[4..], "N");

        var (body, properties) = await tap.WaitForAsync(deliveryId.ToString(), TimeSpan.FromSeconds(10));

        var message = JsonSerializer.Deserialize<DeliveryRequestedV1>(body, MessageJson.Options)!;
        Assert.Equal(deliveryId, message.DeliveryId);
        Assert.Equal("demo-fast", message.RetryPolicy);
        Assert.Equal(0, message.ReplayGeneration);
        Assert.Equal(DeliveryRequestedV1.Type, properties.Type);
        Assert.Equal(message.MessageId.ToString(), properties.MessageId);
        Assert.Equal("application/json", properties.ContentType);
        Assert.Equal(RabbitMQ.Client.DeliveryModes.Persistent, properties.DeliveryMode);

        // The row is marked only after the broker confirmed it.
        await WaitForPublishedAsync(message.MessageId);
    }

    [Fact]
    public async Task Events_are_still_accepted_when_the_broker_is_unreachable_and_readiness_reports_degraded()
    {
        await using var noBroker = new NoBrokerFactory(factory);
        var client = noBroker.CreateClient();
        client.DefaultRequestHeaders.Add(DevTenantFilter.HeaderName, Guid.CreateVersion7().ToString());
        var endpoint = await (await client.PostAsJsonAsync("/v1/endpoints", new { url = "https://hooks.example.com/b" }, Ct))
            .Content.ReadFromJsonAsync<EndpointResponse>(Ct);
        await client.PostAsJsonAsync($"/v1/endpoints/{endpoint!.Id}/subscriptions", new { eventType = "*" }, Ct);

        var response = await client.PostAsJsonAsync("/v1/events", new { eventType = "invoice.paid", payload = new { id = 1 } }, Ct);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var ready = await client.GetAsync("/health/ready", Ct);
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
        Assert.Equal("Degraded", await ready.Content.ReadAsStringAsync(Ct));
    }

    private async Task WaitForPublishedAsync(Guid messageId)
    {
        await using var admin = new NpgsqlConnection(factory.Database.AdminConnectionString);
        await admin.OpenAsync(Ct);
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (true)
        {
            await using var cmd = new NpgsqlCommand("SELECT published_at IS NOT NULL FROM webhooks.outbox WHERE id = $1", admin);
            cmd.Parameters.AddWithValue(messageId);
            if (await cmd.ExecuteScalarAsync(Ct) is true)
            {
                return;
            }

            Assert.True(DateTime.UtcNow < deadline, "outbox row was not marked published");
            await Task.Delay(50, Ct);
        }
    }

    /// <summary>Same database, but RabbitMQ points at a closed port.</summary>
    private sealed class NoBrokerFactory(WebhookServiceFactory shared) : WebApplicationFactory<WebhookServiceEntryPoint>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("ConnectionStrings:Webhooks", shared.Database.ConnectionStringFor("webhooks"));
            builder.UseSetting("DevAuth:Enabled", "true");
            builder.UseSetting("RabbitMq:Host", "127.0.0.1");
            builder.UseSetting("RabbitMq:Port", "1");
            builder.UseSetting("Secrets:EncryptionKey", WebhookServiceFactory.SecretsKey);
        }
    }
}
