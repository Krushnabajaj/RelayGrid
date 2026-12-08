using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RelayGrid.IntegrationTests.Infrastructure;
using RelayGrid.Policy.Domain;
using RelayGrid.Policy.Services;
using static RelayGrid.IntegrationTests.Gateway.GatewayTestHelpers;

namespace RelayGrid.IntegrationTests.Gateway;

/// <summary>ADR-0009 sandbox tenants: bootstrap without accounts, per-address limit, Simulator-only destinations, expiry, audit.</summary>
public sealed class SandboxTests(WebhookServiceFactory webhook, RedisFixture redis, DownstreamStub stub) : IAsyncLifetime
{
    private GatewayFactory _gateway = null!;

    public async ValueTask InitializeAsync() => _gateway = await GatewayFactory.CreateAsync(webhook.Database, redis, stub);

    public async ValueTask DisposeAsync() => await _gateway.DisposeAsync();

    private async Task<(string Key, Guid TenantId, HttpClient Client)> CreateSandboxAsync(GatewayFactory? gateway = null)
    {
        gateway ??= _gateway;
        var response = await gateway.CreateClient(apiKey: null, clientIp: UniqueIp()).PostAsync("/v1/sandbox", null, Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await response.JsonAsync();
        var key = body.GetProperty("apiKey").GetString()!;
        return (key, Guid.Parse(body.GetProperty("tenantId").GetString()!), gateway.CreateClient(key));
    }

    [Fact]
    public async Task Sandbox_creation_returns_tenant_key_and_expiry_without_any_account()
    {
        var response = await _gateway.CreateClient(apiKey: null, clientIp: UniqueIp()).PostAsync("/v1/sandbox", null, Ct);
        var body = await response.JsonAsync();

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.True(Guid.TryParse(body.GetProperty("tenantId").GetString(), out _));
        Assert.True(ApiKeyFormat.TryParse(body.GetProperty("apiKey").GetString(), out _, out _));
        Assert.InRange(body.GetProperty("expiresAt").GetDateTimeOffset() - DateTimeOffset.UtcNow, TimeSpan.FromHours(23.9), TimeSpan.FromHours(24));
        var policy = body.GetProperty("policy");
        Assert.Equal("sandbox", policy.GetProperty("tenantKind").GetString());
        Assert.Equal("simulator_only", policy.GetProperty("allowedDestinations").GetString());
        Assert.True(policy.GetProperty("burst").GetInt32() <= 20);
        Assert.Equal("http://localhost:5103", body.GetProperty("allowedDestinationBaseUrl").GetString());
        Assert.StartsWith("\"sandbox-create\";q=5;w=3600", response.Header("RateLimit-Policy"), StringComparison.Ordinal);

        var me = await _gateway.CreateClient(body.GetProperty("apiKey").GetString()).GetAsync("/v1/policy", Ct);
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        Assert.Equal(body.GetProperty("tenantId").GetString(), (await me.JsonAsync()).GetProperty("tenantId").GetString());
    }

    [Fact]
    public async Task Sandbox_creation_is_limited_per_client_address()
    {
        await using var gateway = await GatewayFactory.CreateAsync(webhook.Database, redis, stub, new Dictionary<string, string?> { ["Gateway:SandboxCreationsPerHour"] = "2" });
        var ip = UniqueIp();
        var client = gateway.CreateClient(apiKey: null, clientIp: ip);

        var first = await client.PostAsync("/v1/sandbox", null, Ct);
        var second = await client.PostAsync("/v1/sandbox", null, Ct);
        var third = await client.PostAsync("/v1/sandbox", null, Ct);
        var elsewhere = await gateway.CreateClient(apiKey: null, clientIp: UniqueIp()).PostAsync("/v1/sandbox", null, Ct);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Created, second.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, third.StatusCode);
        Assert.InRange(int.Parse(third.Header("Retry-After"), CultureInfo.InvariantCulture), 1700, 1800); // one creation per 30 min
        Assert.Equal("\"sandbox-create\";q=2;w=3600", third.Header("RateLimit-Policy"));
        Assert.Equal("sandbox-create", (await third.JsonAsync()).GetProperty("policy").GetString());
        Assert.Equal(HttpStatusCode.Created, elsewhere.StatusCode);
    }

    [Fact]
    public async Task Sandbox_tenants_can_only_register_simulator_destinations()
    {
        var (_, _, client) = await CreateSandboxAsync();

        async Task<(HttpStatusCode Status, bool Forwarded)> Send(HttpMethod method, string path, string json)
        {
            var correlationId = NewCorrelationId();
            var response = await client.SendAsync(method, path, new StringContent(json, Encoding.UTF8, "application/json"), correlationId);
            return (response.StatusCode, stub.ReceivedWith(correlationId).Count > 0);
        }

        Assert.Equal((HttpStatusCode.Forbidden, false), await Send(HttpMethod.Post, "/v1/endpoints", """{"url":"https://api.example.com/hooks"}"""));
        Assert.Equal((HttpStatusCode.Forbidden, false), await Send(HttpMethod.Post, "/v1/endpoints", """{"url":"http://169.254.169.254/latest/meta-data"}"""));
        Assert.Equal((HttpStatusCode.Forbidden, false), await Send(HttpMethod.Post, "/v1/endpoints", """{"url":"http://localhost:5103@evil.example/x"}"""));
        Assert.Equal((HttpStatusCode.Forbidden, false), await Send(HttpMethod.Post, "/v1/endpoints", """{"url":"http://localhost:5103/hooks/a","URL":"https://evil.example"}"""));
        Assert.Equal((HttpStatusCode.Forbidden, false), await Send(HttpMethod.Post, "/v1/endpoints", """{"url":12345}"""));
        Assert.Equal((HttpStatusCode.Forbidden, false), await Send(HttpMethod.Patch, "/v1/endpoints/ep_0199f6a0000070008000000000000001", """{"url":"https://evil.example"}"""));
        Assert.Equal((HttpStatusCode.BadRequest, false), await Send(HttpMethod.Post, "/v1/endpoints", """{"url": """));
        Assert.Equal((HttpStatusCode.BadRequest, false), await Send(HttpMethod.Post, "/v1/endpoints", """["http://localhost:5103/"]"""));

        Assert.Equal((HttpStatusCode.Accepted, true), await Send(HttpMethod.Post, "/v1/endpoints", """{"url":"http://localhost:5103/hooks/sc_1","description":"demo"}"""));
        Assert.Equal((HttpStatusCode.OK, true), await Send(HttpMethod.Patch, "/v1/endpoints/ep_0199f6a0000070008000000000000001", """{"enabled":false}"""));
        // Subscriptions carry no URL and pass through.
        Assert.Equal((HttpStatusCode.Accepted, true), await Send(HttpMethod.Post, "/v1/endpoints/ep_0199f6a0000070008000000000000001/subscriptions", """{"eventType":"a.b"}"""));
    }

    [Fact]
    public async Task Forbidden_destination_returns_a_clear_problem_and_the_body_reaches_the_service_intact_when_allowed()
    {
        var (_, _, client) = await CreateSandboxAsync();

        var forbidden = await client.PostAsJsonAsync("/v1/endpoints", new { url = "https://api.example.com/hooks" }, Ct);
        var problem = await forbidden.JsonAsync();
        const string Allowed = """{"url":"http://localhost:5103/hooks/sc_2",  "timeoutMs": 5000}""";
        var correlationId = NewCorrelationId();
        await client.SendAsync(HttpMethod.Post, "/v1/endpoints", new StringContent(Allowed, Encoding.UTF8, "application/json"), correlationId);

        Assert.Equal("Destination not allowed for sandbox tenants", problem.GetProperty("title").GetString());
        Assert.Contains("http://localhost:5103", problem.GetProperty("detail").GetString(), StringComparison.Ordinal);
        Assert.Equal(Allowed, Assert.Single(stub.ReceivedWith(correlationId)).Body);
    }

    [Fact]
    public async Task Standard_tenants_are_not_limited_to_the_simulator()
    {
        var tenant = await _gateway.CreateTenantAsync();
        var correlationId = NewCorrelationId();

        var response = await _gateway.CreateClient(tenant.Key.Plaintext).SendAsync(HttpMethod.Post, "/v1/endpoints", new { url = "https://api.example.com/hooks" }, correlationId);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Single(stub.ReceivedWith(correlationId));
    }

    [Fact]
    public async Task Expired_sandboxes_stop_working_and_are_purged_with_their_keys_and_audit_rows()
    {
        await using var gateway = await GatewayFactory.CreateAsync(webhook.Database, redis, stub, new Dictionary<string, string?> { ["Policy:SandboxLifetime"] = "00:00:01" });
        var (_, tenantId, client) = await CreateSandboxAsync(gateway);
        Assert.True(await gateway.WithDbAsync(db => db.AuditLog.AnyAsync(a => a.TenantId == tenantId, Ct)));

        await Task.Delay(1200, Ct);
        var expired = await client.GetAsync("/v1/policy", Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, expired.StatusCode);
        Assert.Contains("expired", (await expired.JsonAsync()).GetProperty("detail").GetString(), StringComparison.Ordinal);

        int purged;
        await using (var scope = gateway.Services.CreateAsyncScope())
        {
            purged = await scope.ServiceProvider.GetRequiredService<TenantService>().PurgeExpiredSandboxesAsync(Ct);
        }

        Assert.True(purged >= 1);
        Assert.False(await gateway.WithDbAsync(db => db.Tenants.AnyAsync(t => t.Id == tenantId, Ct)));
        Assert.False(await gateway.WithDbAsync(db => db.ApiKeys.AnyAsync(k => k.TenantId == tenantId, Ct)));
        Assert.False(await gateway.WithDbAsync(db => db.TenantPolicies.AnyAsync(p => p.TenantId == tenantId, Ct)));
        Assert.False(await gateway.WithDbAsync(db => db.AuditLog.AnyAsync(a => a.TenantId == tenantId, Ct)));
    }

    [Fact]
    public async Task Purge_leaves_live_sandboxes_and_standard_tenants_alone()
    {
        var (_, sandboxId, client) = await CreateSandboxAsync();
        var standard = await _gateway.CreateTenantAsync();

        await using (var scope = _gateway.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<TenantService>().PurgeExpiredSandboxesAsync(Ct);
        }

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/v1/policy", Ct)).StatusCode);
        Assert.True(await _gateway.WithDbAsync(db => db.Tenants.AnyAsync(t => t.Id == sandboxId, Ct)));
        Assert.True(await _gateway.WithDbAsync(db => db.Tenants.AnyAsync(t => t.Id == standard.Tenant.Id, Ct)));
    }

    [Fact]
    public async Task Key_and_policy_changes_and_sandbox_creation_are_audited_without_secrets()
    {
        const string Ip = "198.51.100.77";
        var created = await _gateway.CreateClient(apiKey: null, clientIp: Ip).PostAsync("/v1/sandbox", null, Ct);
        var sandbox = await created.JsonAsync();
        var firstKey = sandbox.GetProperty("apiKey").GetString()!;
        var tenantId = Guid.Parse(sandbox.GetProperty("tenantId").GetString()!);
        var principal = sandbox.GetProperty("key").GetProperty("id").GetString()!;
        var client = _gateway.CreateClient(firstKey, Ip);

        var second = await (await client.PostAsJsonAsync("/v1/api-keys", new { name = "second" }, Ct)).JsonAsync();
        var secondId = second.GetProperty("key").GetProperty("id").GetString()!;
        var rotated = await (await client.PostAsync($"/v1/api-keys/{secondId}:rotate", null, Ct)).JsonAsync();
        await client.DeleteAsync($"/v1/api-keys/{secondId}", Ct);
        await using (var scope = _gateway.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<TenantService>()
                .UpdatePolicyAsync(tenantId, new PolicyChange(null, 10, null, null), AuditContext.Cli, Ct);
        }

        var page = await (await client.GetAsync("/v1/audit-log?limit=100", Ct)).JsonAsync();
        var entries = page.GetProperty("data").EnumerateArray().ToList();
        var actions = entries.Select(e => e.GetProperty("action").GetString()).ToList();

        // Newest first.
        Assert.Equal(
            ["policy.updated", "api_key.revoked", "api_key.rotated", "api_key.created", "api_key.created", "api_key.created", "policy.created", "sandbox.created"],
            actions);
        var revoked = entries[1];
        Assert.Equal(principal, revoked.GetProperty("actor").GetString());
        Assert.Equal(secondId, revoked.GetProperty("targetId").GetString());
        Assert.Equal("anonymous", entries[^1].GetProperty("actor").GetString());
        Assert.Equal("cli", entries[0].GetProperty("actor").GetString());
        Assert.Equal(20, entries[0].GetProperty("details").GetProperty("before").GetProperty("burst").GetInt32());
        Assert.Equal(10, entries[0].GetProperty("details").GetProperty("after").GetProperty("burst").GetInt32());

        var raw = page.GetRawText();
        foreach (var secret in new[] { firstKey, second.GetProperty("apiKey").GetString()!, rotated.GetProperty("apiKey").GetString()! })
        {
            Assert.DoesNotContain(secret[16..], raw, StringComparison.Ordinal);
        }

        var ipHashes = await _gateway.WithDbAsync(db => db.AuditLog.Where(a => a.TenantId == tenantId && a.IpHash != null).Select(a => a.IpHash).Distinct().ToListAsync(Ct));
        Assert.Equal([ClientAddress.Hash(IPAddress.Parse(Ip))], ipHashes);
        Assert.DoesNotContain(Ip, raw, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Audit_log_pages_with_a_cursor()
    {
        var (_, _, client) = await CreateSandboxAsync();

        var first = await (await client.GetAsync("/v1/audit-log?limit=2", Ct)).JsonAsync();
        var cursor = first.GetProperty("nextCursor").GetString();
        var second = await (await client.GetAsync($"/v1/audit-log?limit=2&cursor={cursor}", Ct)).JsonAsync();
        var invalid = await client.GetAsync("/v1/audit-log?cursor=nope", Ct);

        Assert.Equal(2, first.GetProperty("data").GetArrayLength());
        Assert.Equal(1, second.GetProperty("data").GetArrayLength()); // sandbox.created, policy.created, api_key.created
        Assert.Equal("sandbox.created", second.GetProperty("data")[0].GetProperty("action").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
    }
}
