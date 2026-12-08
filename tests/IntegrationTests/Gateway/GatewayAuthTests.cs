using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using RelayGrid.IntegrationTests.Infrastructure;
using RelayGrid.Policy.Domain;
using static RelayGrid.IntegrationTests.Gateway.GatewayTestHelpers;

namespace RelayGrid.IntegrationTests.Gateway;

/// <summary>API key authentication at the edge: the 401/403 matrix, revocation, rotation, and secret hygiene.</summary>
public sealed class GatewayAuthTests(WebhookServiceFactory webhook, RedisFixture redis, DownstreamStub stub) : IAsyncLifetime
{
    private GatewayFactory _gateway = null!;

    public async ValueTask InitializeAsync() => _gateway = await GatewayFactory.CreateAsync(webhook.Database, redis, stub);

    public async ValueTask DisposeAsync() => await _gateway.DisposeAsync();

    [Fact]
    public async Task Missing_key_returns_401_problem_with_a_bearer_challenge()
    {
        var response = await _gateway.CreateClient(apiKey: null).GetAsync("/v1/policy", Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("Bearer realm=\"RelayGrid\"", response.Header("WWW-Authenticate"));
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(401, (await response.JsonAsync()).GetProperty("status").GetInt32());
    }

    [Fact]
    public async Task Invalid_keys_return_401_invalid_token()
    {
        var tenant = await _gateway.CreateTenantAsync();
        var real = tenant.Key.Plaintext;
        string[] candidates =
        [
            "rg_nope",
            ApiKeyFormat.Generate().Plaintext, // well-formed, unknown prefix
            real[..16] + ApiKeyFormat.Generate().Plaintext[16..], // real prefix, wrong secret
            real.ToUpperInvariant(),
        ];

        foreach (var key in candidates)
        {
            var response = await _gateway.CreateClient(key).GetAsync("/v1/policy", Ct);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.Contains("error=\"invalid_token\"", response.Header("WWW-Authenticate"), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Key_is_accepted_as_bearer_token_or_x_api_key()
    {
        var tenant = await _gateway.CreateTenantAsync();

        var bearer = await _gateway.CreateClient(tenant.Key.Plaintext).GetAsync("/v1/policy", Ct);
        var header = await _gateway.CreateClient(apiKey: null).SendAsync(HttpMethod.Get, "/v1/policy", headers: new Dictionary<string, string> { ["X-Api-Key"] = tenant.Key.Plaintext });

        Assert.Equal(HttpStatusCode.OK, bearer.StatusCode);
        Assert.Equal(HttpStatusCode.OK, header.StatusCode);
        Assert.Equal(tenant.Tenant.Id.ToString(), (await header.JsonAsync()).GetProperty("tenantId").GetString());
    }

    [Fact]
    public async Task Conflicting_or_non_bearer_credentials_are_rejected()
    {
        var a = await _gateway.CreateTenantAsync();
        var b = await _gateway.CreateTenantAsync();

        var conflicting = await _gateway.CreateClient(a.Key.Plaintext)
            .SendAsync(HttpMethod.Get, "/v1/policy", headers: new Dictionary<string, string> { ["X-Api-Key"] = b.Key.Plaintext });
        var client = _gateway.CreateClient(apiKey: null);
        client.DefaultRequestHeaders.Authorization = new("Basic", "dXNlcjpwYXNz");
        var basic = await client.GetAsync("/v1/policy", Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, conflicting.StatusCode);
        Assert.Contains("invalid_request", conflicting.Header("WWW-Authenticate"), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Unauthorized, basic.StatusCode);
    }

    [Fact]
    public async Task Scope_matrix_returns_403_for_missing_scopes_and_passes_the_rest()
    {
        var tenant = await _gateway.CreateTenantAsync();
        var full = _gateway.CreateClient(tenant.Key.Plaintext);
        var created = await full.PostAsJsonAsync("/v1/api-keys", new { name = "read-only", scopes = new[] { Scopes.EventsRead } }, Ct);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var readOnly = _gateway.CreateClient((await created.JsonAsync()).GetProperty("apiKey").GetString());

        (HttpMethod Method, string Path, HttpStatusCode Expected, string? MissingScope)[] matrix =
        [
            (HttpMethod.Get, "/v1/events", HttpStatusCode.OK, null),
            (HttpMethod.Get, "/v1/deliveries", HttpStatusCode.OK, null),
            (HttpMethod.Get, "/v1/jobs", HttpStatusCode.OK, null),
            (HttpMethod.Post, "/v1/events", HttpStatusCode.Forbidden, Scopes.EventsWrite),
            (HttpMethod.Post, "/v1/endpoints", HttpStatusCode.Forbidden, Scopes.EndpointsManage),
            (HttpMethod.Get, "/v1/endpoints", HttpStatusCode.Forbidden, Scopes.EndpointsManage),
            (HttpMethod.Post, "/v1/deliveries/dlv_1:replay", HttpStatusCode.Forbidden, Scopes.DeliveriesReplay),
            (HttpMethod.Get, "/v1/api-keys", HttpStatusCode.Forbidden, Scopes.KeysManage),
            (HttpMethod.Get, "/v1/policy", HttpStatusCode.Forbidden, Scopes.PoliciesRead),
            (HttpMethod.Get, "/v1/audit-log", HttpStatusCode.Forbidden, Scopes.PoliciesRead),
        ];

        foreach (var (method, path, expected, missingScope) in matrix)
        {
            var response = await readOnly.SendAsync(method, path, method == HttpMethod.Post ? new { } : null);
            Assert.True(expected == response.StatusCode, $"{method} {path}: expected {expected}, got {response.StatusCode}");
            if (missingScope is not null)
            {
                Assert.Equal($"Bearer realm=\"RelayGrid\", error=\"insufficient_scope\", scope=\"{missingScope}\"", response.Header("WWW-Authenticate"));
                Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
            }
        }

        // The full key passes every scope check.
        Assert.Equal(HttpStatusCode.OK, (await full.GetAsync("/v1/audit-log", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, (await full.PostAsJsonAsync("/v1/events", new { eventType = "a.b", payload = new { } }, Ct)).StatusCode);
    }

    [Fact]
    public async Task Unknown_v1_routes_are_404_at_the_gateway()
    {
        var tenant = await _gateway.CreateTenantAsync();
        var correlationId = NewCorrelationId();

        var response = await _gateway.CreateClient(tenant.Key.Plaintext).SendAsync(HttpMethod.Get, "/v1/internal-things", correlationId: correlationId);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(stub.ReceivedWith(correlationId));
    }

    [Fact]
    public async Task A_key_cannot_mint_a_key_with_scopes_it_does_not_hold()
    {
        var tenant = await _gateway.CreateTenantAsync();
        var full = _gateway.CreateClient(tenant.Key.Plaintext);
        var limited = await (await full.PostAsJsonAsync("/v1/api-keys", new { scopes = new[] { Scopes.KeysManage, Scopes.EventsRead } }, Ct)).JsonAsync();
        var client = _gateway.CreateClient(limited.GetProperty("apiKey").GetString());

        var escalate = await client.PostAsJsonAsync("/v1/api-keys", new { scopes = new[] { Scopes.EventsWrite } }, Ct);
        var unknown = await client.PostAsJsonAsync("/v1/api-keys", new { scopes = new[] { "admin:all" } }, Ct);
        var same = await client.PostAsJsonAsync("/v1/api-keys", new { name = "copy" }, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, escalate.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.Created, same.StatusCode);
        Assert.Equal([Scopes.EventsRead, Scopes.KeysManage], (await same.JsonAsync()).GetProperty("key").GetProperty("scopes").EnumerateArray().Select(s => s.GetString()));
    }

    [Fact]
    public async Task Create_returns_the_secret_once_and_list_shows_prefixes_only()
    {
        var tenant = await _gateway.CreateTenantAsync();
        var client = _gateway.CreateClient(tenant.Key.Plaintext);

        var created = await client.PostAsJsonAsync("/v1/api-keys", new { name = "ci" }, Ct);
        var body = await created.JsonAsync();
        var list = await client.GetStringAsync("/v1/api-keys", Ct);

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var secret = body.GetProperty("apiKey").GetString()!;
        Assert.StartsWith("rg_" + body.GetProperty("key").GetProperty("prefix").GetString() + "_", secret, StringComparison.Ordinal);
        Assert.Equal($"/v1/api-keys/{body.GetProperty("key").GetProperty("id").GetString()}", created.Headers.Location?.OriginalString);
        Assert.Contains(body.GetProperty("key").GetProperty("prefix").GetString()!, list, StringComparison.Ordinal);
        Assert.DoesNotContain(secret[16..], list, StringComparison.Ordinal);
        Assert.DoesNotContain(tenant.Key.Plaintext[16..], list, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Revoked_key_is_rejected_at_once_on_the_same_instance()
    {
        var tenant = await _gateway.CreateTenantAsync();
        var admin = _gateway.CreateClient(tenant.Key.Plaintext);
        var victim = await (await admin.PostAsJsonAsync("/v1/api-keys", new { name = "victim" }, Ct)).JsonAsync();
        var victimClient = _gateway.CreateClient(victim.GetProperty("apiKey").GetString());
        Assert.Equal(HttpStatusCode.OK, (await victimClient.GetAsync("/v1/policy", Ct)).StatusCode); // now cached

        var revoke = await admin.DeleteAsync($"/v1/api-keys/{victim.GetProperty("key").GetProperty("id").GetString()}", Ct);
        var after = await victimClient.GetAsync("/v1/policy", Ct);

        Assert.Equal(HttpStatusCode.NoContent, revoke.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, after.StatusCode);
        Assert.Contains("revoked", (await after.JsonAsync()).GetProperty("detail").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Revocation_reaches_another_gateway_instance_well_within_the_cache_ttl()
    {
        await using var other = await GatewayFactory.CreateAsync(webhook.Database, redis, stub);
        var tenant = await _gateway.CreateTenantAsync();
        var admin = _gateway.CreateClient(tenant.Key.Plaintext);
        var victim = await (await admin.PostAsJsonAsync("/v1/api-keys", new { name = "victim" }, Ct)).JsonAsync();
        var onOther = other.CreateClient(victim.GetProperty("apiKey").GetString());
        Assert.Equal(HttpStatusCode.OK, (await onOther.GetAsync("/v1/policy", Ct)).StatusCode); // cached on the other instance
        await WaitForAsync(() => other.Logs.Lines.Any(l => l.Contains("Subscribed to API key invalidations", StringComparison.Ordinal)));

        var stopwatch = Stopwatch.StartNew();
        await admin.DeleteAsync($"/v1/api-keys/{victim.GetProperty("key").GetProperty("id").GetString()}", Ct);
        HttpStatusCode status;
        do
        {
            status = (await onOther.GetAsync("/v1/policy", Ct)).StatusCode;
            if (status == HttpStatusCode.OK)
            {
                await Task.Delay(50, Ct);
            }
        }
        while (status == HttpStatusCode.OK && stopwatch.Elapsed < TimeSpan.FromSeconds(30));

        Assert.Equal(HttpStatusCode.Unauthorized, status);
        // Pub/sub, not the 30 s TTL, did it.
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(5), $"took {stopwatch.Elapsed}");
    }

    [Fact]
    public async Task Rotation_issues_a_new_key_and_keeps_the_old_one_working_during_the_overlap()
    {
        var tenant = await _gateway.CreateTenantAsync();
        var old = _gateway.CreateClient(tenant.Key.Plaintext);
        var keyId = KeyIds.Format(tenant.Key.Key.Id);

        var rotated = await old.PostAsync($"/v1/api-keys/{keyId}:rotate", null, Ct);
        var body = await rotated.JsonAsync();
        var replacement = _gateway.CreateClient(body.GetProperty("apiKey").GetString());

        Assert.Equal(HttpStatusCode.OK, rotated.StatusCode);
        var expires = body.GetProperty("previousKeyExpiresAt").GetDateTimeOffset();
        Assert.InRange(expires - DateTimeOffset.UtcNow, TimeSpan.FromHours(23.9), TimeSpan.FromHours(24));
        Assert.Equal(HttpStatusCode.OK, (await old.GetAsync("/v1/policy", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await replacement.GetAsync("/v1/policy", Ct)).StatusCode);

        var list = await (await replacement.GetAsync("/v1/api-keys", Ct)).JsonAsync();
        var oldEntry = list.GetProperty("data").EnumerateArray().Single(k => k.GetProperty("id").GetString() == keyId);
        Assert.Equal("rotating", oldEntry.GetProperty("status").GetString());
        Assert.Equal(body.GetProperty("key").GetProperty("id").GetString(), oldEntry.GetProperty("replacedBy").GetString());

        // Rotating the same key twice is refused; rotate the replacement instead.
        Assert.Equal(HttpStatusCode.Conflict, (await replacement.PostAsync($"/v1/api-keys/{keyId}:rotate", null, Ct)).StatusCode);
    }

    [Fact]
    public async Task Rotated_key_stops_working_when_the_overlap_ends()
    {
        await using var gateway = await GatewayFactory.CreateAsync(webhook.Database, redis, stub, new Dictionary<string, string?> { ["Policy:KeyRotationOverlap"] = "00:00:01" });
        var tenant = await gateway.CreateTenantAsync();
        var old = gateway.CreateClient(tenant.Key.Plaintext);

        var body = await (await old.PostAsync($"/v1/api-keys/{KeyIds.Format(tenant.Key.Key.Id)}:rotate", null, Ct)).JsonAsync();
        await Task.Delay(1200, Ct);
        var expired = await old.GetAsync("/v1/policy", Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, expired.StatusCode);
        Assert.Contains("expired", (await expired.JsonAsync()).GetProperty("detail").GetString(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, (await gateway.CreateClient(body.GetProperty("apiKey").GetString()).GetAsync("/v1/policy", Ct)).StatusCode);
    }

    [Fact]
    public async Task Another_tenants_key_ids_are_404()
    {
        var a = await _gateway.CreateTenantAsync();
        var b = await _gateway.CreateTenantAsync();
        var client = _gateway.CreateClient(a.Key.Plaintext);
        var foreign = KeyIds.Format(b.Key.Key.Id);

        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"/v1/api-keys/{foreign}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync($"/v1/api-keys/{foreign}:rotate", null, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync("/v1/api-keys/not-an-id", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _gateway.CreateClient(b.Key.Plaintext).GetAsync("/v1/policy", Ct)).StatusCode);
    }

    [Fact]
    public async Task Plaintext_keys_never_reach_the_database_or_the_logs()
    {
        var tenant = await _gateway.CreateTenantAsync();
        var client = _gateway.CreateClient(tenant.Key.Plaintext);
        var created = await (await client.PostAsJsonAsync("/v1/api-keys", new { name = "probe" }, Ct)).JsonAsync();
        var secondKey = created.GetProperty("apiKey").GetString()!;
        await _gateway.CreateClient(secondKey).GetAsync("/v1/policy", Ct);
        await _gateway.CreateClient(secondKey[..16] + "x" + secondKey[17..]).GetAsync("/v1/policy", Ct); // a failed attempt is logged too
        await client.PostAsync($"/v1/api-keys/{created.GetProperty("key").GetProperty("id").GetString()}:rotate", null, Ct);

        var secrets = new[] { tenant.Key.Plaintext[16..], secondKey[16..] };
        var stored = await _gateway.WithDbAsync(async db =>
        {
            var keys = await db.ApiKeys.AsNoTracking().Where(k => k.TenantId == tenant.Tenant.Id).ToListAsync(Ct);
            var audit = await db.AuditLog.AsNoTracking().Where(a => a.TenantId == tenant.Tenant.Id).ToListAsync(Ct);
            return string.Join('\n', keys.Select(k => $"{k.Prefix} {k.Name} {Convert.ToBase64String(k.SecretHash)} {string.Join(',', k.Scopes)}")
                .Concat(audit.Select(a => $"{a.Actor} {a.Action} {a.TargetId} {a.Details}")));
        });

        foreach (var secret in secrets)
        {
            Assert.DoesNotContain(secret, stored, StringComparison.Ordinal);
            Assert.DoesNotContain(_gateway.Logs.Lines, line => line.Contains(secret, StringComparison.Ordinal));
        }

        Assert.Contains(_gateway.Logs.Lines, line => line.Contains("API key rejected: Invalid", StringComparison.Ordinal));
    }
}
