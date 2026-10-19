using RelayGrid.WebhookService.Domain;

namespace RelayGrid.UnitTests.WebhookService;

public sealed class WebhookEndpointTests
{
    private static readonly Guid Tenant = Guid.CreateVersion7();
    private static readonly Uri Url = new("https://api.example.com/hooks");
    private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 10, 19, 12, 0, 0, TimeSpan.Zero).AddTicks(1234567);

    private static WebhookEndpoint NewEndpoint() =>
        WebhookEndpoint.Create(Tenant, Url, "  billing  ", WebhookEndpoint.DefaultTimeoutMs, RetryPolicyName.Standard, Now);

    [Fact]
    public void Create_sets_defaults_and_truncates_time_to_microseconds()
    {
        var endpoint = NewEndpoint();

        Assert.True(endpoint.Enabled);
        Assert.Equal("billing", endpoint.Description);
        Assert.Equal(0, endpoint.CreatedAt.Ticks % 10);
        Assert.Equal(TimeSpan.Zero, endpoint.CreatedAt.Offset);
        Assert.Equal(endpoint.CreatedAt, endpoint.UpdatedAt);
        Assert.Equal(7, endpoint.Id.Version);
    }

    [Theory]
    [InlineData(999)]
    [InlineData(30_001)]
    public void Create_rejects_out_of_range_timeouts(int timeoutMs) =>
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            WebhookEndpoint.Create(Tenant, Url, null, timeoutMs, RetryPolicyName.Standard, Now));

    [Fact]
    public void Create_requires_a_tenant() =>
        Assert.Throws<ArgumentException>(() =>
            WebhookEndpoint.Create(Guid.Empty, Url, null, WebhookEndpoint.DefaultTimeoutMs, RetryPolicyName.Standard, Now));

    [Fact]
    public void Update_changes_only_supplied_fields_and_empty_description_clears()
    {
        var endpoint = NewEndpoint();
        endpoint.Update(url: null, description: "", enabled: false, timeoutMs: null, retryPolicy: RetryPolicyName.DemoFast, Now.AddMinutes(1));

        Assert.Equal(Url.AbsoluteUri, endpoint.Url);
        Assert.Null(endpoint.Description);
        Assert.False(endpoint.Enabled);
        Assert.Equal(WebhookEndpoint.DefaultTimeoutMs, endpoint.TimeoutMs);
        Assert.Equal(RetryPolicyName.DemoFast, endpoint.RetryPolicy);
        Assert.True(endpoint.UpdatedAt > endpoint.CreatedAt);
    }

    [Fact]
    public void Delete_is_idempotent_and_blocks_further_updates()
    {
        var endpoint = NewEndpoint();
        endpoint.Delete(Now.AddMinutes(1));
        var deletedAt = endpoint.DeletedAt;
        endpoint.Delete(Now.AddMinutes(2));

        Assert.Equal(deletedAt, endpoint.DeletedAt);
        Assert.False(endpoint.Enabled);
        Assert.Throws<InvalidOperationException>(() =>
            endpoint.Update(null, "x", null, null, null, Now.AddMinutes(3)));
    }

    [Fact]
    public void Subscription_copies_tenant_and_endpoint()
    {
        var endpoint = NewEndpoint();
        var subscription = Subscription.Create(endpoint, "invoice.paid", Now);

        Assert.Equal(endpoint.TenantId, subscription.TenantId);
        Assert.Equal(endpoint.Id, subscription.EndpointId);
        Assert.Throws<ArgumentException>(() => Subscription.Create(endpoint, "Not Valid", Now));
    }

    [Theory]
    [InlineData("standard", RetryPolicyName.Standard)]
    [InlineData("demo-fast", RetryPolicyName.DemoFast)]
    public void Retry_policy_names_round_trip(string name, RetryPolicyName policy)
    {
        Assert.True(RetryPolicies.TryParse(name, out var parsed));
        Assert.Equal(policy, parsed);
        Assert.Equal(name, RetryPolicies.ToName(policy));
        Assert.False(RetryPolicies.TryParse("Standard", out _));
    }
}
