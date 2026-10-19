using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Npgsql;
using RelayGrid.IntegrationTests.Infrastructure;
using RelayGrid.WebhookService.Api;

namespace RelayGrid.IntegrationTests.WebhookService;

public sealed class EndpointsApiTests(WebhookServiceFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static object NewEndpoint(string url = "https://api.example.com/hooks") =>
        new { url, description = "billing", timeoutMs = 5000, retryPolicy = "demo-fast" };

    [Fact]
    public async Task Create_returns_201_with_location_and_get_returns_the_same_endpoint()
    {
        var client = factory.CreateClientForTenant(Guid.CreateVersion7());

        var response = await client.PostAsJsonAsync("/v1/endpoints", NewEndpoint(), Ct);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await response.Content.ReadFromJsonAsync<EndpointResponse>(Ct);
        Assert.NotNull(created);
        Assert.StartsWith("ep_", created.Id, StringComparison.Ordinal);
        Assert.Equal($"/v1/endpoints/{created.Id}", response.Headers.Location?.OriginalString);
        Assert.Equal("https://api.example.com/hooks", created.Url);
        Assert.Equal(5000, created.TimeoutMs);
        Assert.Equal("demo-fast", created.RetryPolicy);
        Assert.True(created.Enabled);

        var fetched = await client.GetFromJsonAsync<EndpointResponse>($"/v1/endpoints/{created.Id}", Ct);
        Assert.StartsWith("whsec_", created.SigningSecret, StringComparison.Ordinal); // shown once, at creation
        Assert.Null(fetched!.SigningSecret);
        Assert.Equal(created with { SigningSecret = null }, fetched);
    }

    [Fact]
    public async Task Create_applies_defaults_for_optional_fields()
    {
        var client = factory.CreateClientForTenant(Guid.CreateVersion7());
        var response = await client.PostAsJsonAsync("/v1/endpoints", new { url = "https://api.example.com/x" }, Ct);

        var created = await response.Content.ReadFromJsonAsync<EndpointResponse>(Ct);
        Assert.Equal(10_000, created!.TimeoutMs);
        Assert.Equal("standard", created.RetryPolicy);
        Assert.Null(created.Description);
    }

    [Fact]
    public async Task Invalid_input_returns_problem_details_naming_each_field()
    {
        var client = factory.CreateClientForTenant(Guid.CreateVersion7());

        var response = await client.PostAsJsonAsync("/v1/endpoints",
            new { url = "https://169.254.169.254/latest", description = new string('d', 501), timeoutMs = 10, retryPolicy = "aggressive" }, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var errors = (await ReadJson(response)).GetProperty("errors");
        Assert.Contains("private or reserved", errors.GetProperty("url")[0].GetString(), StringComparison.Ordinal);
        Assert.True(errors.TryGetProperty("description", out _));
        Assert.True(errors.TryGetProperty("timeoutMs", out _));
        Assert.True(errors.TryGetProperty("retryPolicy", out _));
    }

    [Fact]
    public async Task Malformed_json_returns_400()
    {
        var client = factory.CreateClientForTenant(Guid.CreateVersion7());
        using var content = new StringContent("{\"url\": ", Encoding.UTF8, "application/json");

        var response = await client.PostAsync("/v1/endpoints", content, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.DoesNotContain("JsonReaderException", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Oversized_chunked_body_without_content_length_is_also_rejected()
    {
        var client = factory.CreateClientForTenant(Guid.CreateVersion7());
        var body = JsonSerializer.Serialize(new { url = "https://api.example.com/hooks", description = new string('x', 20_000) });
        using var content = new StreamContent(new MemoryStream(Encoding.UTF8.GetBytes(body)));
        content.Headers.ContentType = new("application/json");
        using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/endpoints") { Content = content };
        request.Headers.TransferEncodingChunked = true;

        var response = await client.SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
    }

    [Fact]
    public async Task Oversized_body_returns_413_before_it_is_parsed()
    {
        var client = factory.CreateClientForTenant(Guid.CreateVersion7());
        var body = JsonSerializer.Serialize(new { url = "https://api.example.com/hooks", description = new string('x', 20_000) });
        using var content = new StringContent(body, Encoding.UTF8, "application/json");

        var response = await client.PostAsync("/v1/endpoints", content, Ct);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Requests_without_a_tenant_are_rejected_with_401()
    {
        var client = factory.CreateClient();

        var response = await client.GetAsync("/v1/endpoints", Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Another_tenant_gets_404_for_every_operation_and_sees_nothing_in_lists()
    {
        var owner = factory.CreateClientForTenant(Guid.CreateVersion7());
        var intruder = factory.CreateClientForTenant(Guid.CreateVersion7());
        var created = await (await owner.PostAsJsonAsync("/v1/endpoints", NewEndpoint(), Ct)).Content.ReadFromJsonAsync<EndpointResponse>(Ct);
        var path = $"/v1/endpoints/{created!.Id}";

        Assert.Equal(HttpStatusCode.NotFound, (await intruder.GetAsync(path, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await intruder.PatchAsJsonAsync(path, new { enabled = false }, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await intruder.DeleteAsync(path, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await intruder.PostAsJsonAsync($"{path}/subscriptions", new { eventType = "invoice.paid" }, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await intruder.GetAsync($"{path}/subscriptions", Ct)).StatusCode);
        var intruderList = await intruder.GetFromJsonAsync<Page<EndpointResponse>>("/v1/endpoints", Ct);
        Assert.Empty(intruderList!.Data);

        // The owner's endpoint is untouched.
        var stillThere = await owner.GetFromJsonAsync<EndpointResponse>(path, Ct);
        Assert.True(stillThere!.Enabled);
    }

    [Fact]
    public async Task List_pages_newest_first_without_gaps_or_duplicates()
    {
        var client = factory.CreateClientForTenant(Guid.CreateVersion7());
        var ids = new List<string>();
        for (var i = 0; i < 5; i++)
        {
            var r = await client.PostAsJsonAsync("/v1/endpoints", NewEndpoint($"https://api.example.com/hooks/{i}"), Ct);
            ids.Add((await r.Content.ReadFromJsonAsync<EndpointResponse>(Ct))!.Id);
        }

        var seen = new List<string>();
        string? cursor = null;
        var pages = 0;
        do
        {
            var url = cursor is null ? "/v1/endpoints?limit=2" : $"/v1/endpoints?limit=2&cursor={cursor}";
            var page = await client.GetFromJsonAsync<Page<EndpointResponse>>(url, Ct);
            seen.AddRange(page!.Data.Select(e => e.Id));
            cursor = page.NextCursor;
            pages++;
        }
        while (cursor is not null && pages < 10);

        Assert.Equal(3, pages);
        Assert.Equal(Enumerable.Reverse(ids), seen);
    }

    [Theory]
    [InlineData("/v1/endpoints?limit=0", "limit")]
    [InlineData("/v1/endpoints?limit=101", "limit")]
    [InlineData("/v1/endpoints?cursor=not-a-cursor", "cursor")]
    public async Task Invalid_paging_parameters_return_400(string url, string field)
    {
        var client = factory.CreateClientForTenant(Guid.CreateVersion7());

        var response = await client.GetAsync(url, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await ReadJson(response)).GetProperty("errors").TryGetProperty(field, out _));
    }

    [Fact]
    public async Task Patch_changes_only_the_supplied_fields()
    {
        var client = factory.CreateClientForTenant(Guid.CreateVersion7());
        var created = await (await client.PostAsJsonAsync("/v1/endpoints", NewEndpoint(), Ct)).Content.ReadFromJsonAsync<EndpointResponse>(Ct);

        var response = await client.PatchAsJsonAsync($"/v1/endpoints/{created!.Id}", new { enabled = false, timeoutMs = 20_000 }, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var updated = await response.Content.ReadFromJsonAsync<EndpointResponse>(Ct);
        Assert.False(updated!.Enabled);
        Assert.Equal(20_000, updated.TimeoutMs);
        Assert.Equal(created.Url, updated.Url);
        Assert.Equal(created.Description, updated.Description);
        Assert.Equal(created.RetryPolicy, updated.RetryPolicy);
        Assert.True(updated.UpdatedAt >= created.UpdatedAt);
    }

    [Fact]
    public async Task Patch_with_an_invalid_url_is_rejected_and_changes_nothing()
    {
        var client = factory.CreateClientForTenant(Guid.CreateVersion7());
        var created = await (await client.PostAsJsonAsync("/v1/endpoints", NewEndpoint(), Ct)).Content.ReadFromJsonAsync<EndpointResponse>(Ct);

        var response = await client.PatchAsJsonAsync($"/v1/endpoints/{created!.Id}", new { url = "http://10.0.0.5/hooks", enabled = false }, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var unchanged = await client.GetFromJsonAsync<EndpointResponse>($"/v1/endpoints/{created.Id}", Ct);
        Assert.Equal(created with { SigningSecret = null }, unchanged);
    }

    [Fact]
    public async Task Delete_hides_the_endpoint_but_keeps_the_row_for_history()
    {
        var client = factory.CreateClientForTenant(Guid.CreateVersion7());
        var created = await (await client.PostAsJsonAsync("/v1/endpoints", NewEndpoint(), Ct)).Content.ReadFromJsonAsync<EndpointResponse>(Ct);
        var path = $"/v1/endpoints/{created!.Id}";

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync(path, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(path, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync(path, Ct)).StatusCode);
        Assert.Empty((await client.GetFromJsonAsync<Page<EndpointResponse>>("/v1/endpoints", Ct))!.Data);

        await using var admin = new NpgsqlConnection(factory.Database.AdminConnectionString);
        await admin.OpenAsync(Ct);
        await using var cmd = new NpgsqlCommand("SELECT deleted_at IS NOT NULL AND NOT enabled FROM webhooks.endpoints WHERE id = $1", admin);
        cmd.Parameters.AddWithValue(Guid.ParseExact(created.Id[3..], "N"));
        Assert.Equal(true, await cmd.ExecuteScalarAsync(Ct));
    }

    [Fact]
    public async Task Malformed_or_unknown_ids_return_404()
    {
        var client = factory.CreateClientForTenant(Guid.CreateVersion7());

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/v1/endpoints/not-an-id", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/v1/endpoints/ep_{Guid.CreateVersion7():N}", Ct)).StatusCode);
    }

    [Fact]
    public async Task Subscriptions_can_be_created_listed_and_deleted_and_duplicates_conflict()
    {
        var client = factory.CreateClientForTenant(Guid.CreateVersion7());
        var endpoint = await (await client.PostAsJsonAsync("/v1/endpoints", NewEndpoint(), Ct)).Content.ReadFromJsonAsync<EndpointResponse>(Ct);
        var path = $"/v1/endpoints/{endpoint!.Id}/subscriptions";

        var first = await client.PostAsJsonAsync(path, new { eventType = "order.shipped" }, Ct);
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        var sub = await first.Content.ReadFromJsonAsync<SubscriptionResponse>(Ct);
        Assert.StartsWith("sub_", sub!.Id, StringComparison.Ordinal);
        Assert.Equal(endpoint.Id, sub.EndpointId);
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync(path, new { eventType = "invoice.paid" }, Ct)).StatusCode);

        var duplicate = await client.PostAsJsonAsync(path, new { eventType = "order.shipped" }, Ct);
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.Equal("application/problem+json", duplicate.Content.Headers.ContentType?.MediaType);

        var invalid = await client.PostAsJsonAsync(path, new { eventType = "Order Shipped" }, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);

        var list = await client.GetFromJsonAsync<List<SubscriptionResponse>>(path, Ct);
        Assert.Equal(["invoice.paid", "order.shipped"], list!.Select(s => s.EventType));

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"{path}/{sub.Id}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"{path}/{sub.Id}", Ct)).StatusCode);
        Assert.Single((await client.GetFromJsonAsync<List<SubscriptionResponse>>(path, Ct))!);
    }

    [Fact]
    public async Task Concurrent_identical_subscriptions_produce_exactly_one()
    {
        var client = factory.CreateClientForTenant(Guid.CreateVersion7());
        var endpoint = await (await client.PostAsJsonAsync("/v1/endpoints", NewEndpoint(), Ct)).Content.ReadFromJsonAsync<EndpointResponse>(Ct);
        var path = $"/v1/endpoints/{endpoint!.Id}/subscriptions";

        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => client.PostAsJsonAsync(path, new { eventType = "invoice.paid" }, Ct)));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
        Assert.All(responses.Where(r => r.StatusCode != HttpStatusCode.Created), r => Assert.Equal(HttpStatusCode.Conflict, r.StatusCode));
        Assert.Single((await client.GetFromJsonAsync<List<SubscriptionResponse>>(path, Ct))!);
    }

    [Theory]
    [InlineData("/health/live")]
    [InlineData("/health/ready")]
    public async Task Health_endpoints_report_healthy(string path)
    {
        var response = await factory.CreateClient().GetAsync(path, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", await response.Content.ReadAsStringAsync(Ct));
    }

    private static async Task<JsonElement> ReadJson(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>(Ct));
}
