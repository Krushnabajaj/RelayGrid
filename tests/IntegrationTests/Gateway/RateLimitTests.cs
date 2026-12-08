using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using RelayGrid.IntegrationTests.Infrastructure;
using RelayGrid.Policy.Services;
using static RelayGrid.IntegrationTests.Gateway.GatewayTestHelpers;

namespace RelayGrid.IntegrationTests.Gateway;

/// <summary>Token buckets in Redis (ADR-0007): headers, a limit shared by two instances, the Redis-down fallback, quotas.</summary>
public sealed class RateLimitTests(WebhookServiceFactory webhook, RedisFixture redis, DownstreamStub stub) : IAsyncLifetime
{
    // A refill rate so slow that no token comes back during a test: the burst is the whole budget.
    private static readonly PolicyChange ThreeRequests = new(RateLimitPerSec: 0.01, Burst: 3, DailyEventQuota: null, MaxPayloadBytes: null);

    private GatewayFactory _gateway = null!;

    public async ValueTask InitializeAsync() => _gateway = await GatewayFactory.CreateAsync(webhook.Database, redis, stub);

    public async ValueTask DisposeAsync() => await _gateway.DisposeAsync();

    [Fact]
    public async Task Exceeding_the_tenant_limit_returns_429_with_retry_after_and_ratelimit_headers()
    {
        var tenant = await _gateway.CreateTenantAsync(ThreeRequests);
        var client = _gateway.CreateClient(tenant.Key.Plaintext);

        for (var remaining = 2; remaining >= 0; remaining--)
        {
            var ok = await client.GetAsync("/v1/policy", Ct);
            Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
            Assert.Equal("\"tenant\";q=3;w=300", ok.Header("RateLimit-Policy"));
            Assert.StartsWith($"\"tenant\";r={remaining};t=", ok.Header("RateLimit"), StringComparison.Ordinal);
        }

        var limited = await client.GetAsync("/v1/policy", Ct);
        var problem = await limited.JsonAsync();

        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.Equal("application/problem+json", limited.Content.Headers.ContentType?.MediaType);
        var retryAfter = int.Parse(limited.Header("Retry-After"), CultureInfo.InvariantCulture);
        Assert.InRange(retryAfter, 90, 100); // one token at 0.01/s
        Assert.Equal("\"tenant\";q=3;w=300", limited.Header("RateLimit-Policy"));
        Assert.StartsWith("\"tenant\";r=0;t=", limited.Header("RateLimit"), StringComparison.Ordinal);
        Assert.Equal("tenant", problem.GetProperty("policy").GetString());
        Assert.Equal(retryAfter, problem.GetProperty("retryAfterSeconds").GetInt32());
    }

    [Fact]
    public async Task Proxied_responses_carry_the_ratelimit_headers_too()
    {
        var tenant = await _gateway.CreateTenantAsync(ThreeRequests);

        var response = await _gateway.CreateClient(tenant.Key.Plaintext).GetAsync("/v1/events", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.StartsWith("\"tenant\";r=2;", response.Header("RateLimit"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Two_gateway_instances_sharing_redis_enforce_one_global_limit()
    {
        await using var second = await GatewayFactory.CreateAsync(webhook.Database, redis, stub);
        var tenant = await _gateway.CreateTenantAsync(new PolicyChange(0.01, 4, null, null));
        HttpClient[] clients = [_gateway.CreateClient(tenant.Key.Plaintext), second.CreateClient(tenant.Key.Plaintext)];

        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 10; i++)
        {
            statuses.Add((await clients[i % 2].GetAsync("/v1/policy", Ct)).StatusCode);
        }

        // Per-instance buckets would have allowed 8 (4 each).
        Assert.Equal(4, statuses.Count(s => s == HttpStatusCode.OK));
        Assert.Equal(6, statuses.Count(s => s == HttpStatusCode.TooManyRequests));
    }

    [Fact]
    public async Task With_redis_down_the_in_process_fallback_still_limits_and_readiness_reports_degraded()
    {
        // Port 1 on loopback refuses connections: Redis is "down" for this instance only.
        await using var gateway = await GatewayFactory.CreateAsync(webhook.Database, redis, stub, new Dictionary<string, string?> { ["Redis:Connection"] = "127.0.0.1:1" });
        var tenant = await gateway.CreateTenantAsync(ThreeRequests);
        var client = gateway.CreateClient(tenant.Key.Plaintext);

        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 5; i++)
        {
            statuses.Add((await client.GetAsync("/v1/policy", Ct)).StatusCode);
        }

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.TooManyRequests, HttpStatusCode.TooManyRequests], statuses);
        var ready = await client.GetAsync("/health/ready", Ct);
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode); // degraded, not unhealthy: still in rotation
        Assert.Equal("Degraded", await ready.Content.ReadAsStringAsync(Ct));
        Assert.Contains(gateway.Logs.Lines, l => l.Contains("DEGRADED", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Writes_are_also_limited_per_api_key()
    {
        await using var gateway = await GatewayFactory.CreateAsync(webhook.Database, redis, stub, new Dictionary<string, string?>
        {
            ["Gateway:KeyWriteRatePerSec"] = "0.01",
            ["Gateway:KeyWriteBurst"] = "2",
        });
        var tenant = await gateway.CreateTenantAsync(); // tenant bucket: default 100 burst
        var client = gateway.CreateClient(tenant.Key.Plaintext);

        var first = await client.PostAsJsonAsync("/v1/endpoints", new { url = "https://api.example.com/a" }, Ct);
        var second = await client.PostAsJsonAsync("/v1/endpoints", new { url = "https://api.example.com/b" }, Ct);
        var third = await client.PostAsJsonAsync("/v1/endpoints", new { url = "https://api.example.com/c" }, Ct);
        var read = await client.GetAsync("/v1/endpoints", Ct);

        Assert.Equal(HttpStatusCode.Accepted, first.StatusCode); // the stub answers POSTs with 202
        Assert.Contains("\"key-write\";q=2;w=200", first.Header("RateLimit-Policy"), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Accepted, second.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, third.StatusCode);
        Assert.Equal("key-write", (await third.JsonAsync()).GetProperty("policy").GetString());
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
    }

    [Fact]
    public async Task Daily_event_quota_counts_accepted_events_and_returns_429_until_midnight()
    {
        var tenant = await _gateway.CreateTenantAsync(new PolicyChange(null, null, DailyEventQuota: 2, null));
        var client = _gateway.CreateClient(tenant.Key.Plaintext);
        var evt = new { eventType = "invoice.paid", payload = new { id = 1 } };

        // A rejected event (the service answers 400) gives its unit back.
        var rejected = await client.SendAsync(HttpMethod.Post, "/v1/events", evt, headers: new Dictionary<string, string> { [DownstreamStub.StatusHeader] = "400" });
        var first = await client.PostAsJsonAsync("/v1/events", evt, Ct);
        var second = await client.PostAsJsonAsync("/v1/events", evt, Ct);
        var third = await client.PostAsJsonAsync("/v1/events", evt, Ct);
        var reads = await client.GetAsync("/v1/events", Ct);

        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, first.StatusCode);
        Assert.Contains("\"daily-events\";q=2;w=86400", first.Header("RateLimit-Policy"), StringComparison.Ordinal);
        Assert.Contains("\"daily-events\";r=1;", first.Header("RateLimit"), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Accepted, second.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, third.StatusCode);
        var problem = await third.JsonAsync();
        Assert.Equal("Daily event quota exceeded", problem.GetProperty("title").GetString());
        Assert.Equal("daily-events", problem.GetProperty("policy").GetString());
        var retryAfter = int.Parse(third.Header("Retry-After"), CultureInfo.InvariantCulture);
        var untilMidnight = (DateTime.UtcNow.Date.AddDays(1) - DateTime.UtcNow).TotalSeconds;
        Assert.InRange(retryAfter, untilMidnight - 5, untilMidnight + 5);
        Assert.Equal(HttpStatusCode.OK, reads.StatusCode); // the quota applies to ingestion only
    }
}
