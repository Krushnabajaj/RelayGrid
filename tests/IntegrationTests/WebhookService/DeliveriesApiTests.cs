using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using RabbitMQ.Client;
using RelayGrid.Contracts;
using RelayGrid.IntegrationTests.Infrastructure;
using RelayGrid.WebhookService.Api;

namespace RelayGrid.IntegrationTests.WebhookService;

/// <summary>
/// Delivery history, replay, cancel, the internal dispatch API, signing-secret rotation, and the consumer that applies
/// attempt results. Attempt results are injected as real RabbitMQ messages, exactly as the Job Service sends them.
/// </summary>
public sealed class DeliveriesApiTests(WebhookServiceFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Dispatch_spec_requires_the_internal_token_and_returns_payload_url_and_the_signing_secret()
    {
        var (client, endpoint, delivery) = await NewDelivery();
        using var internalClient = factory.CreateClient();

        var anonymous = await internalClient.GetAsync(DeliveryDispatchSpecV1.Path(delivery, 0), Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

        var spec = await GetSpec(delivery, 0);
        Assert.Equal(HttpStatusCode.OK, spec.Status);
        Assert.Equal(delivery, spec.Spec!.DeliveryId);
        Assert.Equal("https://hooks.example.com/" + endpoint.Id, spec.Spec.Url);
        Assert.Equal("{\"orderId\":\"o_42\"}", spec.Spec.Payload);
        Assert.True(spec.Spec.EndpointActive);
        Assert.Equal([endpoint.SigningSecret!], spec.Spec.SigningSecrets);
        _ = client;
    }

    [Fact]
    public async Task Rotating_the_secret_signs_with_both_during_the_overlap()
    {
        var (client, endpoint, delivery) = await NewDelivery();

        var rotated = await (await client.PostAsync($"/v1/endpoints/{endpoint.Id}/secret:rotate", null, Ct)).Content.ReadFromJsonAsync<EndpointResponse>(Ct);
        var spec = await GetSpec(delivery, 0);

        Assert.NotEqual(endpoint.SigningSecret, rotated!.SigningSecret);
        Assert.Equal([rotated.SigningSecret!, endpoint.SigningSecret!], spec.Spec!.SigningSecrets);
    }

    [Fact]
    public async Task Attempt_results_move_the_delivery_and_are_listed_as_history()
    {
        var (client, _, delivery) = await NewDelivery();
        var tenant = await TenantOf(client);

        await Publish(Result(tenant, delivery, attempt: 1, "retryable", 503, "retrying", next: DateTimeOffset.UtcNow.AddSeconds(30)));
        await WaitForState(client, delivery, "retrying");
        await Publish(Result(tenant, delivery, attempt: 2, "success", 200, "succeeded"));
        var detail = await WaitForState(client, delivery, "succeeded");

        Assert.Equal(2, detail.Delivery.AttemptCount);
        Assert.Equal(200, detail.Delivery.LastStatusCode);
        Assert.NotNull(detail.Delivery.CompletedAt);
        Assert.Equal([1, 2], detail.Attempts.Select(a => a.AttemptNumber));
        Assert.Equal([503, 200], detail.Attempts.Select(a => a.StatusCode));
    }

    [Fact]
    public async Task Duplicate_late_and_superseded_results_are_recorded_once_and_never_move_state_backwards()
    {
        var (client, _, delivery) = await NewDelivery();
        var tenant = await TenantOf(client);
        var success = Result(tenant, delivery, attempt: 2, "success", 200, "succeeded");

        await Publish(success);
        await Publish(success);                                                              // duplicate message
        await Publish(Result(tenant, delivery, attempt: 1, "retryable", 500, "retrying"));  // late, out of order
        await Publish(Result(tenant, delivery, attempt: 3, "unknown", null, "retrying", superseded: true));
        await WaitForAttempts(client, delivery, 3);

        var detail = await client.GetFromJsonAsync<DeliveryDetailResponse>($"/v1/deliveries/{delivery.ToPrefixed()}", Ct);
        Assert.Equal("succeeded", detail!.Delivery.State);
        Assert.Equal(3, detail.Attempts.Count);
        Assert.Single(detail.Attempts, a => a.Superseded);
    }

    [Fact]
    public async Task Cancel_stops_a_pending_delivery_publishes_a_cancel_request_and_blocks_dispatch()
    {
        await using var tap = await factory.Broker.TapAsync(DeliveryCancelRequestedV1.Type);
        var (client, _, delivery) = await NewDelivery();

        var response = await client.PostAsync($"/v1/deliveries/{delivery.ToPrefixed()}:cancel", null, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("cancelled", (await response.Content.ReadFromJsonAsync<DeliveryResponse>(Ct))!.State);
        await tap.WaitForAsync(delivery.ToString(), TimeSpan.FromSeconds(10));
        Assert.Equal(HttpStatusCode.Conflict, (await GetSpec(delivery, 0)).Status);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsync($"/v1/deliveries/{delivery.ToPrefixed()}:cancel", null, Ct)).StatusCode);
    }

    [Fact]
    public async Task Replay_is_only_for_failed_deliveries_and_starts_a_new_generation()
    {
        await using var tap = await factory.Broker.TapAsync(DeliveryRequestedV1.Type);
        var (client, _, delivery) = await NewDelivery();
        var tenant = await TenantOf(client);
        var path = $"/v1/deliveries/{delivery.ToPrefixed()}:replay";

        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsync(path, null, Ct)).StatusCode); // still pending

        await Publish(Result(tenant, delivery, attempt: 5, "retryable", 500, "dead_lettered"));
        await WaitForState(client, delivery, "dead_lettered");
        var replay = await client.PostAsync(path, null, Ct);

        Assert.Equal(HttpStatusCode.Accepted, replay.StatusCode);
        var replayed = await replay.Content.ReadFromJsonAsync<DeliveryResponse>(Ct);
        Assert.Equal("pending", replayed!.State);
        Assert.Equal(1, replayed.ReplayGeneration);
        Assert.Equal(0, replayed.AttemptCount);
        var (body, _) = await tap.WaitForAsync("\"replayGeneration\":1", TimeSpan.FromSeconds(10));
        Assert.Contains(delivery.ToString(), body, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Conflict, (await GetSpec(delivery, 0)).Status);        // old generation refused
        Assert.Equal(HttpStatusCode.OK, (await GetSpec(delivery, 1)).Status);
    }

    [Fact]
    public async Task List_filters_by_state_endpoint_and_event_and_hides_other_tenants()
    {
        var (client, endpoint, delivery) = await NewDelivery();
        var tenant = await TenantOf(client);
        await Publish(Result(tenant, delivery, attempt: 1, "non_retryable", 410, "failed"));
        await WaitForState(client, delivery, "failed");

        var failed = await client.GetFromJsonAsync<Page<DeliveryResponse>>("/v1/deliveries?state=failed,dead_lettered", Ct);
        var byEndpoint = await client.GetFromJsonAsync<Page<DeliveryResponse>>($"/v1/deliveries?endpointId={endpoint.Id}", Ct);
        var pending = await client.GetFromJsonAsync<Page<DeliveryResponse>>("/v1/deliveries?state=pending", Ct);
        var other = factory.CreateClientForTenant(Guid.CreateVersion7());

        Assert.Equal(delivery.ToPrefixed(), Assert.Single(failed!.Data).Id);
        Assert.Equal("order.packed", byEndpoint!.Data.Single().EventType);
        Assert.Empty(pending!.Data);
        Assert.Empty((await other.GetFromJsonAsync<Page<DeliveryResponse>>("/v1/deliveries", Ct))!.Data);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/v1/deliveries/{delivery.ToPrefixed()}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/v1/deliveries?state=exploded", Ct)).StatusCode);
    }

    private async Task<(HttpClient Client, EndpointResponse Endpoint, Guid Delivery)> NewDelivery()
    {
        var tenant = Guid.CreateVersion7();
        var client = factory.CreateClientForTenant(tenant);
        client.DefaultRequestHeaders.Add("X-Test-Tenant", tenant.ToString());
        var endpointId = $"ep_{Guid.CreateVersion7():N}";
        var endpoint = await (await client.PostAsJsonAsync("/v1/endpoints", new { url = "https://hooks.example.com/placeholder" }, Ct)).Content.ReadFromJsonAsync<EndpointResponse>(Ct);
        // Point the endpoint at a URL containing its own id so tests can assert on it.
        await client.PatchAsJsonAsync($"/v1/endpoints/{endpoint!.Id}", new { url = $"https://hooks.example.com/{endpoint.Id}" }, Ct);
        await client.PostAsJsonAsync($"/v1/endpoints/{endpoint.Id}/subscriptions", new { eventType = "order.packed" }, Ct);
        var accepted = await (await client.PostAsJsonAsync("/v1/events", new { eventType = "order.packed", payload = new { orderId = "o_42" } }, Ct))
            .Content.ReadFromJsonAsync<EventAcceptedResponse>(Ct);
        _ = endpointId;
        return (client, endpoint, Guid.ParseExact(accepted!.Deliveries.Single().Id[4..], "N"));
    }

    private static Task<Guid> TenantOf(HttpClient client) =>
        Task.FromResult(Guid.Parse(client.DefaultRequestHeaders.GetValues("X-Test-Tenant").Single()));

    private async Task<(HttpStatusCode Status, DeliveryDispatchSpecV1? Spec)> GetSpec(Guid delivery, int generation)
    {
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add(DeliveryDispatchSpecV1.InternalTokenHeader, WebhookServiceFactory.InternalToken);
        var response = await client.GetAsync(DeliveryDispatchSpecV1.Path(delivery, generation), Ct);
        return (response.StatusCode, response.IsSuccessStatusCode ? await response.Content.ReadFromJsonAsync<DeliveryDispatchSpecV1>(Ct) : null);
    }

    private static DeliveryAttemptCompletedV1 Result(
        Guid tenant, Guid delivery, int attempt, string outcome, int? status, string state, DateTimeOffset? next = null, bool superseded = false)
    {
        var now = DateTimeOffset.UtcNow;
        return new DeliveryAttemptCompletedV1(
            Guid.CreateVersion7(), now, tenant, delivery, Guid.CreateVersion7(), 0, attempt, outcome, status, 120,
            status is >= 400 ? "http_status" : null, status is >= 400 ? $"HTTP {status}" : null, null, now.AddMilliseconds(-120), now, state, next, superseded, null);
    }

    private async Task Publish(DeliveryAttemptCompletedV1 message)
    {
        await using var connection = await factory.Broker.ConnectAsync();
        await using var channel = await connection.CreateChannelAsync();
        var body = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(message, MessageJson.Options));
        await channel.BasicPublishAsync(Topology.EventsExchange, DeliveryAttemptCompletedV1.Type, mandatory: false,
            new BasicProperties { MessageId = message.MessageId.ToString(), Type = message.MessageType, ContentType = "application/json" }, body, Ct);
    }

    private static async Task<DeliveryDetailResponse> WaitForState(HttpClient client, Guid delivery, string state)
    {
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (true)
        {
            var detail = await client.GetFromJsonAsync<DeliveryDetailResponse>($"/v1/deliveries/{delivery.ToPrefixed()}", Ct);
            if (detail!.Delivery.State == state)
            {
                return detail;
            }

            Assert.True(DateTime.UtcNow < deadline, $"delivery stayed {detail.Delivery.State}, expected {state}");
            await Task.Delay(50, Ct);
        }
    }

    private static async Task WaitForAttempts(HttpClient client, Guid delivery, int count)
    {
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while ((await client.GetFromJsonAsync<DeliveryDetailResponse>($"/v1/deliveries/{delivery.ToPrefixed()}", Ct))!.Attempts.Count < count)
        {
            Assert.True(DateTime.UtcNow < deadline, $"fewer than {count} attempts recorded");
            await Task.Delay(50, Ct);
        }

        await Task.Delay(300, Ct); // let any (wrong) extra processing of the duplicate show up
    }
}

internal static class DeliveryIds
{
    public static string ToPrefixed(this Guid id) => $"dlv_{id:N}";
}
