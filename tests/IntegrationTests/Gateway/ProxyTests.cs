using System.Net;
using System.Net.Http.Json;
using System.Text;
using RelayGrid.IntegrationTests.Infrastructure;
using RelayGrid.Policy.Domain;
using RelayGrid.Security.Identity;
using static RelayGrid.IntegrationTests.Gateway.GatewayTestHelpers;

namespace RelayGrid.IntegrationTests.Gateway;

/// <summary>Forwarding through YARP to a stub service: the identity token, the dev tenant header, header hygiene, limits.</summary>
public sealed class ProxyTests(WebhookServiceFactory webhook, RedisFixture redis, DownstreamStub stub) : IAsyncLifetime
{
    private GatewayFactory _gateway = null!;

    public async ValueTask InitializeAsync() => _gateway = await GatewayFactory.CreateAsync(webhook.Database, redis, stub);

    public async ValueTask DisposeAsync() => await _gateway.DisposeAsync();

    private static InternalIdentityVerifier Verifier(string audience) => new(
        IdentityKeys.LoadPublic(GatewayFactory.IdentityKeyPair.PublicPem), new InternalIdentityOptions { Audience = audience }, TimeProvider.System);

    [Fact]
    public async Task Service_receives_a_valid_identity_token_and_the_dev_tenant_and_no_client_forged_or_secret_headers()
    {
        var tenant = await _gateway.CreateTenantAsync();
        var correlationId = NewCorrelationId();
        var forgedTenant = Guid.CreateVersion7().ToString();
        var forgedToken = new InternalIdentityIssuer(IdentityKeys.LoadPrivate(IdentityKeys.Generate().PrivatePem), new InternalIdentityOptions(), TimeProvider.System)
            .Issue(new InternalIdentity(Guid.Parse(forgedTenant), "key_forged", Scopes.All), "webhook-service");

        var response = await _gateway.CreateClient(tenant.Key.Plaintext).SendAsync(HttpMethod.Get, "/v1/events?limit=5", correlationId: correlationId, headers: new Dictionary<string, string>
        {
            ["X-RelayGrid-Dev-Tenant"] = forgedTenant,
            ["X-RelayGrid-Identity"] = forgedToken,
            ["X-Api-Key"] = tenant.Key.Plaintext,
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(correlationId, response.Header("X-Correlation-Id"));
        var received = Assert.Single(stub.ReceivedWith(correlationId));
        Assert.Equal("/v1/events?limit=5", received.Path);
        Assert.Equal(tenant.Tenant.Id.ToString(), received.Header("X-RelayGrid-Dev-Tenant"));
        Assert.NotEqual(forgedToken, received.Header("X-RelayGrid-Identity"));
        Assert.Null(received.Header("Authorization"));
        Assert.Null(received.Header("X-Api-Key"));
        Assert.DoesNotContain(received.Headers.Values, v => v.Contains(tenant.Key.Plaintext[16..], StringComparison.Ordinal));

        var verified = await Verifier("webhook-service").VerifyAsync(received.Header("X-RelayGrid-Identity"));
        Assert.True(verified.IsValid, verified.Error);
        Assert.Equal(tenant.Tenant.Id, verified.Identity!.TenantId);
        Assert.Equal(KeyIds.Format(tenant.Key.Key.Id), verified.Identity.Principal);
        Assert.Equal(Scopes.All.Order(), verified.Identity.Scopes.Order());
        Assert.False(verified.Identity.IsSandbox);
    }

    [Theory]
    [InlineData("/v1/endpoints", "webhook-service")]
    [InlineData("/v1/deliveries", "webhook-service")]
    [InlineData("/v1/deliveries/dlv_0199f6a0000070008000000000000001", "webhook-service")]
    [InlineData("/v1/stats/overview", "webhook-service")]
    [InlineData("/v1/stats/queue", "job-service")]
    [InlineData("/v1/simulator/scenarios", "simulator")]
    [InlineData("/v1/jobs", "job-service")]
    [InlineData("/v1/workers", "job-service")]
    public async Task Each_service_gets_a_token_addressed_to_it_only(string path, string audience)
    {
        var tenant = await _gateway.CreateTenantAsync();
        var correlationId = NewCorrelationId();

        await _gateway.CreateClient(tenant.Key.Plaintext).SendAsync(HttpMethod.Get, path, correlationId: correlationId);

        var token = Assert.Single(stub.ReceivedWith(correlationId)).Header("X-RelayGrid-Identity");
        Assert.True((await Verifier(audience).VerifyAsync(token)).IsValid);
        var other = audience == "simulator" ? "webhook-service" : "simulator";
        Assert.Equal("wrong_audience", (await Verifier(other).VerifyAsync(token)).Error);
    }

    [Theory]
    [InlineData("/v1/endpoints/ep_0199f6a0000070008000000000000001/secret:rotate")]
    [InlineData("/v1/deliveries/dlv_0199f6a0000070008000000000000001:replay")]
    [InlineData("/v1/deliveries/dlv_0199f6a0000070008000000000000001:cancel")]
    public async Task Action_routes_are_forwarded_to_the_webhook_service_with_their_path_intact(string path)
    {
        var tenant = await _gateway.CreateTenantAsync();
        var correlationId = NewCorrelationId();

        var response = await _gateway.CreateClient(tenant.Key.Plaintext).SendAsync(HttpMethod.Post, path, new { }, correlationId);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var received = Assert.Single(stub.ReceivedWith(correlationId));
        Assert.Equal(path, received.Path);
        Assert.True((await Verifier("webhook-service").VerifyAsync(received.Header("X-RelayGrid-Identity"))).IsValid);
    }

    [Theory]
    [InlineData("/internal/v1/deliveries/0199f6a0-0000-7000-8000-000000000001/dispatch")]
    [InlineData("/INTERNAL/v1/deliveries/0199f6a0-0000-7000-8000-000000000001/dispatch")]
    [InlineData("/v1/../internal/v1/deliveries/0199f6a0-0000-7000-8000-000000000001/dispatch")]
    [InlineData("/v1/internal/v1/deliveries/0199f6a0-0000-7000-8000-000000000001/dispatch")]
    public async Task Internal_service_apis_are_never_routed_even_with_a_valid_key_and_an_internal_token(string path)
    {
        var tenant = await _gateway.CreateTenantAsync();
        var correlationId = NewCorrelationId();

        var response = await _gateway.CreateClient(tenant.Key.Plaintext).SendAsync(HttpMethod.Get, path, correlationId: correlationId,
            headers: new Dictionary<string, string> { ["X-RelayGrid-Internal-Token"] = "guessed-token" });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(stub.ReceivedWith(correlationId));
    }

    [Fact]
    public async Task Client_supplied_internal_tokens_are_stripped_before_forwarding()
    {
        var tenant = await _gateway.CreateTenantAsync();
        var correlationId = NewCorrelationId();

        await _gateway.CreateClient(tenant.Key.Plaintext).SendAsync(HttpMethod.Get, "/v1/deliveries", correlationId: correlationId,
            headers: new Dictionary<string, string> { ["X-RelayGrid-Internal-Token"] = "guessed-token" });

        Assert.Null(Assert.Single(stub.ReceivedWith(correlationId)).Header("X-RelayGrid-Internal-Token"));
    }

    [Fact]
    public async Task A_proxy_route_outside_v1_is_a_startup_error()
    {
        await using var gateway = await GatewayFactory.CreateAsync(webhook.Database, redis, stub, new Dictionary<string, string?>
        {
            ["ReverseProxy:Routes:internal:ClusterId"] = "webhook-service",
            ["ReverseProxy:Routes:internal:Match:Path"] = "/internal/{**rest}",
        });

        var error = await Assert.ThrowsAnyAsync<Exception>(async () => await gateway.CreateClient().GetAsync("/health/live", Ct));

        Assert.Contains("must match a path under /v1/", error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Sandbox_tenants_are_marked_as_such_in_the_token()
    {
        var sandbox = await (await _gateway.CreateClient(apiKey: null, clientIp: UniqueIp()).PostAsync("/v1/sandbox", null, Ct)).JsonAsync();
        var correlationId = NewCorrelationId();

        await _gateway.CreateClient(sandbox.GetProperty("apiKey").GetString()).SendAsync(HttpMethod.Get, "/v1/events", correlationId: correlationId);

        var verified = await Verifier("webhook-service").VerifyAsync(Assert.Single(stub.ReceivedWith(correlationId)).Header("X-RelayGrid-Identity"));
        Assert.True(verified.Identity!.IsSandbox);
    }

    [Fact]
    public async Task Correlation_id_is_generated_when_absent_echoed_and_forwarded()
    {
        var tenant = await _gateway.CreateTenantAsync();
        var client = _gateway.CreateClient(tenant.Key.Plaintext);

        var proxied = await client.GetAsync("/v1/endpoints", Ct);
        var own = await client.GetAsync("/v1/policy", Ct);
        var unsafeId = await client.SendAsync(HttpMethod.Get, "/v1/policy", correlationId: "has spaces and ; semicolons");

        var generated = proxied.Header("X-Correlation-Id");
        Assert.Matches("^[0-9a-f]{32}$", generated);
        Assert.Single(stub.ReceivedWith(generated));
        Assert.Matches("^[0-9a-f]{32}$", own.Header("X-Correlation-Id"));
        Assert.NotEqual(generated, own.Header("X-Correlation-Id"));
        Assert.Matches("^[0-9a-f]{32}$", unsafeId.Header("X-Correlation-Id"));
    }

    [Fact]
    public async Task Problem_responses_include_the_correlation_id()
    {
        var response = await _gateway.CreateClient(apiKey: null).SendAsync(HttpMethod.Get, "/v1/policy", correlationId: "corr-123");

        Assert.Equal("corr-123", (await response.JsonAsync()).GetProperty("correlationId").GetString());
    }

    [Fact]
    public async Task Dev_tenant_header_is_not_forwarded_when_the_transition_aid_is_off()
    {
        await using var gateway = await GatewayFactory.CreateAsync(webhook.Database, redis, stub, new Dictionary<string, string?> { ["Gateway:ForwardDevTenantHeader"] = "false" });
        var tenant = await gateway.CreateTenantAsync();
        var correlationId = NewCorrelationId();

        await gateway.CreateClient(tenant.Key.Plaintext).SendAsync(HttpMethod.Get, "/v1/events", correlationId: correlationId,
            headers: new Dictionary<string, string> { ["X-RelayGrid-Dev-Tenant"] = Guid.CreateVersion7().ToString() });

        var received = Assert.Single(stub.ReceivedWith(correlationId));
        Assert.Null(received.Header("X-RelayGrid-Dev-Tenant"));
        Assert.NotNull(received.Header("X-RelayGrid-Identity"));
    }

    [Fact]
    public async Task Production_refuses_to_start_with_the_dev_tenant_header_enabled()
    {
        await using var gateway = await GatewayFactory.CreateAsync(webhook.Database, redis, stub,
            new Dictionary<string, string?> { ["Gateway:ForwardDevTenantHeader"] = "true" }, environment: "Production");

        var error = Assert.ThrowsAny<Exception>(() => gateway.CreateClient());

        Assert.Contains("ForwardDevTenantHeader", error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Oversized_bodies_are_refused_at_the_gateway_with_413_and_never_forwarded()
    {
        var tenant = await _gateway.CreateTenantAsync();
        var client = _gateway.CreateClient(tenant.Key.Plaintext);

        async Task<(HttpStatusCode Status, bool Forwarded)> Post(string path, int bytes, bool chunked = false)
        {
            var correlationId = NewCorrelationId();
            var json = "{\"eventType\":\"a.b\",\"payload\":\"" + new string('x', bytes) + "\"}";
            HttpContent content = chunked
                ? new StreamContent(new MemoryStream(Encoding.UTF8.GetBytes(json)))
                : new StringContent(json, Encoding.UTF8, "application/json");
            content.Headers.ContentType = new("application/json");
            if (chunked)
            {
                content.Headers.ContentLength = null;
            }

            var response = await client.SendAsync(HttpMethod.Post, path, content, correlationId);
            return (response.StatusCode, stub.ReceivedWith(correlationId).Count > 0);
        }

        Assert.Equal((HttpStatusCode.Accepted, true), await Post("/v1/events", 200 * 1024));
        Assert.Equal((HttpStatusCode.RequestEntityTooLarge, false), await Post("/v1/events", 300 * 1024));
        Assert.Equal((HttpStatusCode.Accepted, true), await Post("/v1/endpoints", 15 * 1024));
        Assert.Equal((HttpStatusCode.RequestEntityTooLarge, false), await Post("/v1/endpoints", 20 * 1024));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await Post("/v1/events", 300 * 1024, chunked: true)).Status);
    }

    [Fact]
    public async Task Sandbox_event_bodies_are_limited_by_the_tenant_policy()
    {
        var sandbox = await (await _gateway.CreateClient(apiKey: null, clientIp: UniqueIp()).PostAsync("/v1/sandbox", null, Ct)).JsonAsync();
        var client = _gateway.CreateClient(sandbox.GetProperty("apiKey").GetString());

        var response = await client.PostAsJsonAsync("/v1/events", new { eventType = "a.b", payload = new string('x', 100 * 1024) }, Ct);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Contains("65536", (await response.JsonAsync()).GetProperty("detail").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Unreachable_service_returns_502_problem_details()
    {
        await using var gateway = await GatewayFactory.CreateAsync(webhook.Database, redis, stub,
            new Dictionary<string, string?> { ["ReverseProxy:Clusters:job-service:Destinations:primary:Address"] = "http://127.0.0.1:1" });
        var tenant = await gateway.CreateTenantAsync();

        var response = await gateway.CreateClient(tenant.Key.Plaintext).GetAsync("/v1/jobs", Ct);

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Service_responses_pass_through_unchanged()
    {
        var tenant = await _gateway.CreateTenantAsync();

        var response = await _gateway.CreateClient(tenant.Key.Plaintext).SendAsync(HttpMethod.Get, "/v1/deliveries/dlv_1",
            headers: new Dictionary<string, string> { [DownstreamStub.StatusHeader] = "404" });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("/v1/deliveries/dlv_1", (await response.JsonAsync()).GetProperty("path").GetString());
    }

    [Fact]
    public async Task Health_endpoints_and_the_openapi_document_are_served()
    {
        var client = _gateway.CreateClient(apiKey: null);

        Assert.Equal("Healthy", await client.GetStringAsync("/health/live", Ct));
        Assert.Equal("Healthy", await client.GetStringAsync("/health/ready", Ct));
        var openApi = await client.GetStringAsync("/openapi/v1.json", Ct);
        Assert.Contains("/v1/sandbox", openApi, StringComparison.Ordinal);
        Assert.Contains("/v1/api-keys/{id}:rotate", openApi, StringComparison.Ordinal);
        Assert.Contains("X-Api-Key", openApi, StringComparison.Ordinal);
        Assert.DoesNotContain("/v1/endpoints", openApi, StringComparison.Ordinal); // proxied routes are documented by their service
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/scalar", Ct)).StatusCode);
    }
}
