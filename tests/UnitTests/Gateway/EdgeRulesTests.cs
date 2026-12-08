using Microsoft.AspNetCore.Http;
using RelayGrid.Gateway.Edge;
using RelayGrid.Gateway.RateLimiting;
using RelayGrid.Policy.Domain;

namespace RelayGrid.UnitTests.Gateway;

public sealed class EdgeRulesTests
{
    [Theory]
    [InlineData("POST", "/v1/sandbox", null, true)]
    [InlineData("GET", "/v1/api-keys", Scopes.KeysManage, false)]
    [InlineData("POST", "/v1/api-keys", Scopes.KeysManage, false)]
    [InlineData("POST", "/v1/api-keys/key_1:rotate", Scopes.KeysManage, false)]
    [InlineData("DELETE", "/v1/api-keys/key_1", Scopes.KeysManage, false)]
    [InlineData("GET", "/v1/policy", Scopes.PoliciesRead, false)]
    [InlineData("GET", "/v1/audit-log", Scopes.PoliciesRead, false)]
    [InlineData("POST", "/v1/events", Scopes.EventsWrite, false)]
    [InlineData("GET", "/v1/events", Scopes.EventsRead, false)]
    [InlineData("GET", "/v1/events/evt_1", Scopes.EventsRead, false)]
    [InlineData("POST", "/v1/endpoints", Scopes.EndpointsManage, false)]
    [InlineData("GET", "/v1/endpoints/ep_1/subscriptions", Scopes.EndpointsManage, false)]
    [InlineData("DELETE", "/v1/endpoints/ep_1", Scopes.EndpointsManage, false)]
    [InlineData("POST", "/v1/endpoints/ep_1/secret:rotate", Scopes.EndpointsManage, false)]
    [InlineData("GET", "/v1/deliveries/dlv_1", Scopes.EventsRead, false)]
    [InlineData("GET", "/v1/stats/overview", Scopes.EventsRead, false)]
    [InlineData("GET", "/v1/stats/queue", Scopes.EventsRead, false)]
    [InlineData("GET", "/v1/event-types", Scopes.EventsRead, false)]
    [InlineData("GET", "/v1/deliveries", Scopes.EventsRead, false)]
    [InlineData("POST", "/v1/deliveries/dlv_1:replay", Scopes.DeliveriesReplay, false)]
    [InlineData("POST", "/v1/deliveries/dlv_1:cancel", Scopes.DeliveriesReplay, false)]
    [InlineData("POST", "/v1/simulator/scenarios", Scopes.EndpointsManage, false)]
    [InlineData("GET", "/v1/jobs/job_1", Scopes.EventsRead, false)]
    [InlineData("POST", "/v1/jobs/job_1:cancel", Scopes.DeliveriesReplay, false)]
    [InlineData("GET", "/v1/workers", Scopes.EventsRead, false)]
    public void Each_route_requires_its_documented_scope(string method, string path, string? scope, bool anonymous)
    {
        var requirement = RouteScopes.Resolve(method, new PathString(path));

        Assert.NotNull(requirement);
        Assert.Equal(scope, requirement.Scope);
        Assert.Equal(anonymous, requirement.Anonymous);
    }

    [Theory]
    [InlineData("GET", "/v1/sandbox")]
    [InlineData("POST", "/v1/policy")]
    [InlineData("POST", "/v1/events/evt_1")]
    [InlineData("POST", "/v1/deliveries/dlv_1")]
    [InlineData("POST", "/v1/deliveries/:replay")]
    [InlineData("GET", "/v1/simulator")]
    [InlineData("GET", "/v1/unknown")]
    [InlineData("GET", "/v2/events")]
    [InlineData("GET", "/internal/v1/deliveries/dlv_1/dispatch")]
    [InlineData("GET", "/v1/internal/v1/deliveries/dlv_1/dispatch")]
    [InlineData("POST", "/v1/stats/overview")]
    public void Unlisted_routes_are_denied_by_default(string method, string path)
    {
        Assert.Null(RouteScopes.Resolve(method, new PathString(path)));
    }

    [Fact]
    public void Only_event_ingestion_counts_against_the_daily_quota()
    {
        Assert.True(RouteScopes.Resolve("POST", new PathString("/v1/events"))!.IsEventIngestion);
        Assert.False(RouteScopes.Resolve("GET", new PathString("/v1/events"))!.IsEventIngestion);
    }

    [Theory]
    [InlineData("http://localhost:5103/hooks/sc_1", true)]
    [InlineData("http://localhost:5103", true)]
    [InlineData("HTTP://LOCALHOST:5103/hooks", true)]
    [InlineData("https://localhost:5103/hooks", false)] // scheme differs
    [InlineData("http://localhost:5104/hooks", false)]
    [InlineData("http://127.0.0.1:5103/hooks", false)]
    [InlineData("http://localhost:5103@evil.example/hooks", false)] // user info trick: the host is evil.example
    [InlineData("http://user@localhost:5103/hooks", false)]
    [InlineData("http://localhost.evil.example:5103/hooks", false)]
    [InlineData("https://api.example.com/hooks", false)]
    [InlineData("not a url", false)]
    [InlineData(null, false)]
    public void Sandbox_destinations_must_be_under_the_simulator_base_url(string? url, bool allowed)
    {
        Assert.Equal(allowed, SandboxDestinationGuard.IsSimulatorUrl(url, "http://localhost:5103"));
    }

    [Fact]
    public void Simulator_base_path_is_respected()
    {
        Assert.True(SandboxDestinationGuard.IsSimulatorUrl("https://sim.example.com/hooks/a", "https://sim.example.com/hooks"));
        Assert.False(SandboxDestinationGuard.IsSimulatorUrl("https://sim.example.com/hooksevil", "https://sim.example.com/hooks"));
        Assert.False(SandboxDestinationGuard.IsSimulatorUrl("https://sim.example.com/admin", "https://sim.example.com/hooks/"));
        Assert.False(SandboxDestinationGuard.IsSimulatorUrl("https://sim.example.com/hooks", ""));
    }

    [Theory]
    [InlineData("abc-123_X.y", true)]
    [InlineData("", false)]
    [InlineData("has space", false)]
    [InlineData("new\nline", false)]
    [InlineData("é", false)]
    public void Correlation_ids_are_accepted_only_when_they_are_safe_tokens(string value, bool accepted)
    {
        Assert.Equal(accepted, CorrelationMiddleware.IsAcceptable(value));
    }

    [Fact]
    public void Correlation_ids_longer_than_128_characters_are_replaced()
    {
        Assert.True(CorrelationMiddleware.IsAcceptable(new string('a', 128)));
        Assert.False(CorrelationMiddleware.IsAcceptable(new string('a', 129)));
    }

    [Fact]
    public void Rate_limit_headers_follow_draft_11_syntax()
    {
        var tenant = new BucketSpec("tenant", "t", 2, 20);
        var key = new BucketSpec("key-write", "k", 20, 40);
        var decision = new RateLimitDecision(true, [new BucketOutcome(tenant, true, 19.5, 0, 250_000), new BucketOutcome(key, true, 39, 0, 50_000)], false);
        var response = new DefaultHttpContext().Response;

        RateLimitHeaders.Apply(response, decision, new QuotaDecision(true, 10, 500, 3600, false));

        Assert.Equal("\"tenant\";q=20;w=10, \"key-write\";q=40;w=2, \"daily-events\";q=500;w=86400", response.Headers["RateLimit-Policy"].ToString());
        Assert.Equal("\"tenant\";r=19;t=1, \"key-write\";r=39;t=1, \"daily-events\";r=490;t=3600", response.Headers["RateLimit"].ToString());
    }

    [Fact]
    public void Daily_quota_resets_at_utc_midnight()
    {
        Assert.Equal(3600, DailyEventQuota.SecondsUntilMidnight(new DateTimeOffset(2026, 10, 20, 23, 0, 0, TimeSpan.Zero)));
        Assert.Equal(86400, DailyEventQuota.SecondsUntilMidnight(new DateTimeOffset(2026, 10, 20, 0, 0, 0, TimeSpan.Zero)));
        Assert.EndsWith(":20261020", DailyEventQuota.Key(Guid.Empty, new DateTimeOffset(2026, 10, 21, 1, 0, 0, TimeSpan.FromHours(5))), StringComparison.Ordinal);
    }
}
