using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Npgsql;
using RelayGrid.IntegrationTests.Infrastructure;
using RelayGrid.WebhookService.Api;

namespace RelayGrid.IntegrationTests.WebhookService;

public sealed class EventsApiTests(WebhookServiceFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Accept_creates_one_delivery_per_matching_enabled_endpoint_and_an_outbox_message_for_each()
    {
        var client = factory.CreateClientForTenant(Guid.CreateVersion7());
        var exact = await CreateEndpoint(client, "invoice.paid");
        var wildcard = await CreateEndpoint(client, "*");
        var both = await CreateEndpoint(client, "invoice.paid", "*");
        await CreateEndpoint(client, "order.shipped");                     // other type
        var disabled = await CreateEndpoint(client, "invoice.paid");
        await client.PatchAsJsonAsync($"/v1/endpoints/{disabled}", new { enabled = false }, Ct);

        var response = await client.PostAsJsonAsync("/v1/events", new { eventType = "invoice.paid", payload = new { invoiceId = "inv_1", total = 4200 } }, Ct);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var accepted = await response.Content.ReadFromJsonAsync<EventAcceptedResponse>(Ct);
        Assert.StartsWith("evt_", accepted!.Id, StringComparison.Ordinal);
        Assert.Equal($"/v1/events/{accepted.Id}", response.Headers.Location?.OriginalString);
        Assert.Equal(new[] { exact, wildcard, both }.Order(), accepted.Deliveries.Select(d => d.EndpointId).Order());
        Assert.All(accepted.Deliveries, d => Assert.StartsWith("dlv_", d.Id, StringComparison.Ordinal));

        var outbox = await OutboxFor(accepted.Id);
        Assert.Equal(3, outbox.Count);
        Assert.All(outbox, m => Assert.Equal("delivery.requested", m.Type));
        Assert.Equal(
            accepted.Deliveries.Select(d => Guid.ParseExact(d.Id[4..], "N")).Order(),
            outbox.Select(m => m.Payload.GetProperty("deliveryId").GetGuid()).Order());
        Assert.All(outbox, m => Assert.Equal("standard", m.Payload.GetProperty("retryPolicy").GetString()));
    }

    [Fact]
    public async Task Event_without_subscribers_is_still_accepted_and_stored()
    {
        var client = factory.CreateClientForTenant(Guid.CreateVersion7());

        var response = await client.PostAsJsonAsync("/v1/events", new { eventType = "nobody.listens", payload = new { } }, Ct);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var accepted = await response.Content.ReadFromJsonAsync<EventAcceptedResponse>(Ct);
        Assert.Empty(accepted!.Deliveries);
        var evt = await client.GetFromJsonAsync<EventResponse>($"/v1/events/{accepted.Id}", Ct);
        Assert.Equal("no_subscribers", evt!.Status);
        Assert.Empty(await OutboxFor(accepted.Id));
    }

    [Fact]
    public async Task Get_returns_payload_verbatim_with_deliveries_and_derived_status()
    {
        var client = factory.CreateClientForTenant(Guid.CreateVersion7());
        await CreateEndpoint(client, "order.created");
        const string body = "{\"eventType\":\"order.created\",\"payload\":{\"zeta\":1,\"alpha\":{\"n\":[1,2]}},\"occurredAt\":\"2026-10-20T08:00:00Z\"}";

        var accepted = await (await PostRaw(client, body)).Content.ReadFromJsonAsync<EventAcceptedResponse>(Ct);
        var evt = await client.GetFromJsonAsync<EventResponse>($"/v1/events/{accepted!.Id}", Ct);

        Assert.Equal("in_progress", evt!.Status);
        Assert.Equal("{\"zeta\":1,\"alpha\":{\"n\":[1,2]}}", evt.Payload.GetRawText());
        Assert.Equal(new DateTimeOffset(2026, 10, 20, 8, 0, 0, TimeSpan.Zero), evt.OccurredAt);
        var delivery = Assert.Single(evt.Deliveries);
        Assert.Equal("pending", delivery.State);
        Assert.Equal(0, delivery.AttemptCount);
    }

    [Fact]
    public async Task Retrying_with_the_same_key_and_body_replays_the_original_response_without_new_rows()
    {
        var client = factory.CreateClientForTenant(Guid.CreateVersion7());
        await CreateEndpoint(client, "invoice.paid");
        var key = $"key-{Guid.NewGuid()}";

        var first = await PostWithKey(client, key, "{\"eventType\":\"invoice.paid\",\"payload\":{\"id\":1}}");
        var second = await PostWithKey(client, key, "{ \"eventType\": \"invoice.paid\", \"payload\": { \"id\": 1 } }");

        Assert.Equal(HttpStatusCode.Accepted, second.StatusCode);
        Assert.False(first.Headers.Contains("Idempotent-Replayed"));
        Assert.Equal("true", second.Headers.GetValues("Idempotent-Replayed").Single());
        Assert.Equal(await first.Content.ReadAsStringAsync(Ct), await second.Content.ReadAsStringAsync(Ct));
        var list = await client.GetFromJsonAsync<Page<EventListItem>>("/v1/events", Ct);
        Assert.Single(list!.Data);
        var accepted = await second.Content.ReadFromJsonAsync<EventAcceptedResponse>(Ct);
        Assert.Single(await OutboxFor(accepted!.Id));
    }

    [Fact]
    public async Task Reusing_a_key_for_a_different_request_is_a_409_conflict()
    {
        var client = factory.CreateClientForTenant(Guid.CreateVersion7());
        var key = $"key-{Guid.NewGuid()}";
        await PostWithKey(client, key, "{\"eventType\":\"invoice.paid\",\"payload\":{\"id\":1}}");

        var reused = await PostWithKey(client, key, "{\"eventType\":\"invoice.paid\",\"payload\":{\"id\":2}}");

        Assert.Equal(HttpStatusCode.Conflict, reused.StatusCode);
        Assert.Equal("application/problem+json", reused.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Concurrent_requests_with_the_same_key_create_exactly_one_event()
    {
        var client = factory.CreateClientForTenant(Guid.CreateVersion7());
        await CreateEndpoint(client, "invoice.paid");
        var key = $"key-{Guid.NewGuid()}";

        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ =>
            PostWithKey(client, key, "{\"eventType\":\"invoice.paid\",\"payload\":{\"id\":7}}")));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.Accepted, r.StatusCode));
        var ids = await Task.WhenAll(responses.Select(async r => (await r.Content.ReadFromJsonAsync<EventAcceptedResponse>(Ct))!.Id));
        Assert.Single(ids.Distinct());
        Assert.Single((await client.GetFromJsonAsync<Page<EventListItem>>("/v1/events", Ct))!.Data);
        Assert.Single(await OutboxFor(ids[0]));
    }

    [Fact]
    public async Task The_same_key_in_two_tenants_creates_two_independent_events()
    {
        var a = factory.CreateClientForTenant(Guid.CreateVersion7());
        var b = factory.CreateClientForTenant(Guid.CreateVersion7());
        const string body = "{\"eventType\":\"invoice.paid\",\"payload\":{\"id\":1}}";

        var ra = await (await PostWithKey(a, "shared-key", body)).Content.ReadFromJsonAsync<EventAcceptedResponse>(Ct);
        var rb = await (await PostWithKey(b, "shared-key", body)).Content.ReadFromJsonAsync<EventAcceptedResponse>(Ct);

        Assert.NotEqual(ra!.Id, rb!.Id);
        Assert.Equal(HttpStatusCode.NotFound, (await b.GetAsync($"/v1/events/{ra.Id}", Ct)).StatusCode);
    }

    [Theory]
    [InlineData("{\"payload\":{}}", "eventType")]
    [InlineData("{\"eventType\":\"*\",\"payload\":{}}", "eventType")]
    [InlineData("{\"eventType\":\"Invoice Paid\",\"payload\":{}}", "eventType")]
    [InlineData("{\"eventType\":\"invoice.paid\"}", "payload")]
    [InlineData("{\"eventType\":\"invoice.paid\",\"payload\":[1,2]}", "payload")]
    [InlineData("{\"eventType\":\"invoice.paid\",\"payload\":\"text\"}", "payload")]
    [InlineData("{\"eventType\":\"invoice.paid\",\"payload\":{},\"occurredAt\":\"2099-01-01T00:00:00Z\"}", "occurredAt")]
    public async Task Invalid_events_return_400_naming_the_field(string body, string field)
    {
        var client = factory.CreateClientForTenant(Guid.CreateVersion7());

        var response = await PostRaw(client, body);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var errors = (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("errors");
        Assert.True(errors.TryGetProperty(field, out _), $"expected an error for {field}: {errors}");
    }

    [Fact]
    public async Task Invalid_idempotency_key_returns_400()
    {
        var client = factory.CreateClientForTenant(Guid.CreateVersion7());

        var response = await PostWithKey(client, "has spaces", "{\"eventType\":\"invoice.paid\",\"payload\":{}}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Events_accept_payloads_up_to_256_KB_and_reject_larger_ones()
    {
        var client = factory.CreateClientForTenant(Guid.CreateVersion7());
        static string Body(int size) => $"{{\"eventType\":\"bulk.export\",\"payload\":{{\"data\":\"{new string('x', size)}\"}}}}";

        var large = await PostRaw(client, Body(200_000));
        var tooLarge = await PostRaw(client, Body(270_000));

        Assert.Equal(HttpStatusCode.Accepted, large.StatusCode);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, tooLarge.StatusCode);
        Assert.Contains("262144", await tooLarge.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Other_endpoints_keep_the_16_KB_limit()
    {
        var client = factory.CreateClientForTenant(Guid.CreateVersion7());

        var response = await client.PostAsJsonAsync("/v1/endpoints", new { url = "https://a.example.com/h", description = new string('x', 20_000) }, Ct);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
    }

    [Fact]
    public async Task List_pages_newest_first_and_filters_by_type()
    {
        var client = factory.CreateClientForTenant(Guid.CreateVersion7());
        var ids = new List<string>();
        foreach (var type in new[] { "a.one", "b.two", "a.one", "a.one" })
        {
            var r = await PostRaw(client, $"{{\"eventType\":\"{type}\",\"payload\":{{}}}}");
            ids.Add((await r.Content.ReadFromJsonAsync<EventAcceptedResponse>(Ct))!.Id);
        }

        var page1 = await client.GetFromJsonAsync<Page<EventListItem>>("/v1/events?limit=2&eventType=a.one", Ct);
        var page2 = await client.GetFromJsonAsync<Page<EventListItem>>($"/v1/events?limit=2&eventType=a.one&cursor={page1!.NextCursor}", Ct);

        Assert.Equal([ids[3], ids[2]], page1.Data.Select(e => e.Id));
        Assert.Equal([ids[0]], page2!.Data.Select(e => e.Id));
        Assert.Null(page2.NextCursor);
    }

    [Fact]
    public async Task Another_tenant_cannot_read_an_event()
    {
        var owner = factory.CreateClientForTenant(Guid.CreateVersion7());
        var accepted = await (await PostRaw(owner, "{\"eventType\":\"invoice.paid\",\"payload\":{\"secret\":true}}")).Content.ReadFromJsonAsync<EventAcceptedResponse>(Ct);

        var intruder = factory.CreateClientForTenant(Guid.CreateVersion7());

        Assert.Equal(HttpStatusCode.NotFound, (await intruder.GetAsync($"/v1/events/{accepted!.Id}", Ct)).StatusCode);
        Assert.Empty((await intruder.GetFromJsonAsync<Page<EventListItem>>("/v1/events", Ct))!.Data);
    }

    private async Task<string> CreateEndpoint(HttpClient client, params string[] eventTypes)
    {
        var endpoint = await (await client.PostAsJsonAsync("/v1/endpoints", new { url = $"https://hooks.example.com/{Guid.NewGuid():N}" }, Ct))
            .Content.ReadFromJsonAsync<EndpointResponse>(Ct);
        foreach (var type in eventTypes)
        {
            var r = await client.PostAsJsonAsync($"/v1/endpoints/{endpoint!.Id}/subscriptions", new { eventType = type }, Ct);
            r.EnsureSuccessStatusCode();
        }

        return endpoint!.Id;
    }

    private static Task<HttpResponseMessage> PostRaw(HttpClient client, string json) =>
        client.PostAsync("/v1/events", new StringContent(json, Encoding.UTF8, "application/json"), Ct);

    private static Task<HttpResponseMessage> PostWithKey(HttpClient client, string key, string json)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/v1/events") { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        request.Headers.Add("Idempotency-Key", key);
        return client.SendAsync(request, Ct);
    }

    private async Task<List<(string Type, JsonElement Payload)>> OutboxFor(string eventId)
    {
        await using var admin = new NpgsqlConnection(factory.Database.AdminConnectionString);
        await admin.OpenAsync(Ct);
        await using var cmd = new NpgsqlCommand("SELECT message_type, payload::text FROM webhooks.outbox WHERE (payload->>'eventId')::uuid = $1", admin);
        cmd.Parameters.AddWithValue(Guid.ParseExact(eventId[4..], "N"));
        var rows = new List<(string, JsonElement)>();
        await using var reader = await cmd.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            rows.Add((reader.GetString(0), JsonDocument.Parse(reader.GetString(1)).RootElement.Clone()));
        }

        return rows;
    }
}
