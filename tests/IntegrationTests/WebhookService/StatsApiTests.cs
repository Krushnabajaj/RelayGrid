using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using RabbitMQ.Client;
using RelayGrid.Contracts;
using RelayGrid.IntegrationTests.Infrastructure;
using RelayGrid.WebhookService.Api;

namespace RelayGrid.IntegrationTests.WebhookService;

/// <summary>The overview numbers come from stored attempts and deliveries, scoped to the tenant.</summary>
public sealed class StatsApiTests(WebhookServiceFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Overview_reflects_real_attempts_and_deliveries_for_the_tenant_only()
    {
        var tenant = Guid.CreateVersion7();
        var client = factory.CreateClientForTenant(tenant);
        var endpoint = await (await client.PostAsJsonAsync("/v1/endpoints", new { url = "https://hooks.example.com/stats" }, Ct)).Content.ReadFromJsonAsync<EndpointResponse>(Ct);
        await client.PostAsJsonAsync($"/v1/endpoints/{endpoint!.Id}/subscriptions", new { eventType = "*" }, Ct);
        var deliveries = new List<Guid>();
        for (var i = 0; i < 2; i++)
        {
            var accepted = await (await client.PostAsJsonAsync("/v1/events", new { eventType = "s.t", payload = new { i } }, Ct)).Content.ReadFromJsonAsync<EventAcceptedResponse>(Ct);
            deliveries.Add(Guid.ParseExact(accepted!.Deliveries.Single().Id[4..], "N"));
        }

        // Delivery 1: 503 then 200. Delivery 2: 410 (non-retryable).
        await Publish(tenant, deliveries[0], 1, "retryable", 503, "retrying", 300);
        await Publish(tenant, deliveries[0], 2, "success", 200, "succeeded", 100);
        await Publish(tenant, deliveries[1], 1, "non_retryable", 410, "failed", 200);
        var deadline = DateTime.UtcNow.AddSeconds(15);
        StatsOverviewResponse stats;
        do
        {
            stats = (await client.GetFromJsonAsync<StatsOverviewResponse>("/v1/stats/overview?window=1h", Ct))!;
            await Task.Delay(100, Ct);
        }
        // The overview reads deliveries and attempts in separate queries, so wait until both reflect all three results.
        while ((stats.Attempts.Total < 3 || stats.DeliveriesByState["failed"] < 1 || stats.DeliveriesByState["succeeded"] < 1) && DateTime.UtcNow < deadline);

        Assert.Equal(2, stats.EventsAccepted);
        Assert.Equal(new AttemptTotals(3, 1, 1, 1), stats.Attempts);
        Assert.Equal(1, stats.DeliveriesByState["succeeded"]);
        Assert.Equal(1, stats.DeliveriesByState["failed"]);
        Assert.Equal(0.5, stats.DeliverySuccessRate);
        Assert.Equal(0.0, stats.FirstAttemptSuccessRate);
        Assert.Equal(200, stats.AttemptLatencyMs.P50);
        Assert.Equal(3, stats.Series.Sum(p => p.Attempts));
        var failing = Assert.Single(stats.TopFailingEndpoints);
        Assert.Equal(endpoint.Id, failing.EndpointId);
        Assert.Equal(2, failing.FailedAttempts);

        var other = await factory.CreateClientForTenant(Guid.CreateVersion7()).GetFromJsonAsync<StatsOverviewResponse>("/v1/stats/overview", Ct);
        Assert.Equal(0, other!.Attempts.Total);
        Assert.Equal(0, other.EventsAccepted);
        Assert.Null(other.DeliverySuccessRate);
        Assert.Null(other.AttemptLatencyMs.P50);
    }

    [Fact]
    public async Task Unknown_window_is_rejected() =>
        Assert.Equal(HttpStatusCode.BadRequest, (await factory.CreateClientForTenant(Guid.CreateVersion7()).GetAsync("/v1/stats/overview?window=forever", Ct)).StatusCode);

    private async Task Publish(Guid tenant, Guid delivery, int attempt, string outcome, int status, string state, int durationMs)
    {
        var now = DateTimeOffset.UtcNow;
        var message = new DeliveryAttemptCompletedV1(
            Guid.CreateVersion7(), now, tenant, delivery, Guid.CreateVersion7(), 0, attempt, outcome, status, durationMs,
            status >= 400 ? "http_status" : null, null, null, now.AddMilliseconds(-durationMs), now, state, null, false, null);
        await using var connection = await factory.Broker.ConnectAsync();
        await using var channel = await connection.CreateChannelAsync();
        await channel.BasicPublishAsync(Topology.EventsExchange, DeliveryAttemptCompletedV1.Type, mandatory: false,
            new BasicProperties { MessageId = message.MessageId.ToString(), Type = message.MessageType },
            Encoding.UTF8.GetBytes(JsonSerializer.Serialize(message, MessageJson.Options)), Ct);
    }
}

public sealed class EventTypesApiTests(WebhookServiceFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Lists_types_sent_or_subscribed_with_counts_for_the_tenant_only()
    {
        var client = factory.CreateClientForTenant(Guid.CreateVersion7());
        var endpoint = await (await client.PostAsJsonAsync("/v1/endpoints", new { url = "https://hooks.example.com/types" }, Ct)).Content.ReadFromJsonAsync<EndpointResponse>(Ct);
        await client.PostAsJsonAsync($"/v1/endpoints/{endpoint!.Id}/subscriptions", new { eventType = "order.shipped" }, Ct);
        await client.PostAsJsonAsync($"/v1/endpoints/{endpoint.Id}/subscriptions", new { eventType = "*" }, Ct);
        foreach (var type in new[] { "invoice.paid", "invoice.paid", "order.shipped" })
        {
            await client.PostAsJsonAsync("/v1/events", new { eventType = type, payload = new { } }, Ct);
        }

        var types = (await client.GetFromJsonAsync<List<EventTypeResponse>>("/v1/event-types", Ct))!;

        Assert.Equal(["*", "invoice.paid", "order.shipped"], types.Select(t => t.Name));
        Assert.Equal(2, types.Single(t => t.Name == "invoice.paid").Events);
        Assert.Equal(1, types.Single(t => t.Name == "order.shipped").Subscriptions);
        Assert.Null(types.Single(t => t.Name == "*").LastSeenAt);
        Assert.Empty((await factory.CreateClientForTenant(Guid.CreateVersion7()).GetFromJsonAsync<List<EventTypeResponse>>("/v1/event-types", Ct))!);
    }
}
