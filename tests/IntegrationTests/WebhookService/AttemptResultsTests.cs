using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using RabbitMQ.Client;
using RelayGrid.Contracts;
using RelayGrid.IntegrationTests.Infrastructure;
using RelayGrid.WebhookService.Api;

namespace RelayGrid.IntegrationTests.WebhookService;

/// <summary>Attempt results are consumed concurrently; the delivery's state must not depend on their arrival order.</summary>
public sealed class AttemptResultsTests(WebhookServiceFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Results_for_one_delivery_arriving_together_and_out_of_order_end_in_the_latest_state()
    {
        var tenant = Guid.CreateVersion7();
        var client = factory.CreateClientForTenant(tenant);
        var endpoint = await (await client.PostAsJsonAsync("/v1/endpoints", new { url = "https://hooks.example.com/order" }, Ct)).Content.ReadFromJsonAsync<EndpointResponse>(Ct);
        await client.PostAsJsonAsync($"/v1/endpoints/{endpoint!.Id}/subscriptions", new { eventType = "*" }, Ct);
        var deliveries = new List<string>();
        for (var i = 0; i < 10; i++)
        {
            var accepted = await (await client.PostAsJsonAsync("/v1/events", new { eventType = "o.r", payload = new { i } }, Ct)).Content.ReadFromJsonAsync<EventAcceptedResponse>(Ct);
            deliveries.Add(accepted!.Deliveries.Single().Id);
        }

        // For every delivery, the final success (attempt 3) is published first and the earlier failures right behind it.
        await using var connection = await factory.Broker.ConnectAsync();
        await using var channel = await connection.CreateChannelAsync(cancellationToken: Ct);
        foreach (var id in deliveries)
        {
            var deliveryId = Guid.ParseExact(id[4..], "N");
            await Publish(channel, tenant, deliveryId, 3, "success", 200, "succeeded");
            await Publish(channel, tenant, deliveryId, 1, "retryable", 503, "retrying");
            await Publish(channel, tenant, deliveryId, 2, "retryable", 500, "retrying");
        }

        foreach (var id in deliveries)
        {
            var deadline = DateTime.UtcNow.AddSeconds(15);
            DeliveryDetailResponse detail;
            while ((detail = (await client.GetFromJsonAsync<DeliveryDetailResponse>($"/v1/deliveries/{id}", Ct))!).Attempts.Count < 3)
            {
                Assert.True(DateTime.UtcNow < deadline, $"{id} has {detail.Attempts.Count} attempts recorded");
                await Task.Delay(50, Ct);
            }

            Assert.Equal("succeeded", detail.Delivery.State);
            Assert.Equal(3, detail.Delivery.AttemptCount);
        }
    }

    private static async Task Publish(IChannel channel, Guid tenant, Guid delivery, int attempt, string outcome, int status, string state)
    {
        var now = DateTimeOffset.UtcNow;
        var message = new DeliveryAttemptCompletedV1(
            Guid.CreateVersion7(), now, tenant, delivery, Guid.CreateVersion7(), 0, attempt, outcome, status, 10,
            status >= 400 ? "http_status" : null, null, null, now.AddMilliseconds(-10), now, state, null, false, null);
        await channel.BasicPublishAsync(Topology.EventsExchange, DeliveryAttemptCompletedV1.Type, mandatory: false,
            new BasicProperties { MessageId = message.MessageId.ToString(), Type = message.MessageType },
            Encoding.UTF8.GetBytes(JsonSerializer.Serialize(message, MessageJson.Options)), Ct);
    }
}
