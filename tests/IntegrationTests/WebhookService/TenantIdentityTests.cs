using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using RelayGrid.IntegrationTests.Infrastructure;
using RelayGrid.Security.Identity;
using RelayGrid.WebhookService.Api;

namespace RelayGrid.IntegrationTests.WebhookService;

/// <summary>
/// How a service learns the tenant (SECURITY.md §2): a valid Gateway identity token for this service's audience, or,
/// only with DevAuth:Enabled, the development header. Everything else is 401.
/// </summary>
public sealed class TenantIdentityTests(WebhookServiceFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_valid_token_scopes_every_request_to_its_tenant()
    {
        var tenant = Guid.CreateVersion7();
        var created = await factory.CreateClientForTenant(tenant).PostAsJsonAsync("/v1/endpoints", new { url = "https://hooks.example.com/identity" }, Ct);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var endpoint = await created.Content.ReadFromJsonAsync<EndpointResponse>(Ct);

        Assert.Equal(HttpStatusCode.OK, (await factory.CreateClientForTenant(tenant).GetAsync($"/v1/endpoints/{endpoint!.Id}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await factory.CreateClientForTenant(Guid.CreateVersion7()).GetAsync($"/v1/endpoints/{endpoint.Id}", Ct)).StatusCode);
    }

    [Fact]
    public async Task A_token_for_another_service_is_rejected()
    {
        var response = await Send(TestIdentity.Issue(Guid.CreateVersion7(), "job-service"));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task An_expired_token_is_rejected()
    {
        var tenMinutesAgo = new TestIdentity.FixedClock(DateTimeOffset.UtcNow.AddMinutes(-10));

        var response = await Send(TestIdentity.Issue(Guid.CreateVersion7(), "webhook-service", tenMinutesAgo));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task A_forged_token_is_rejected_even_with_a_valid_development_header()
    {
        var token = TestIdentity.Issue(Guid.CreateVersion7(), "webhook-service");
        var forged = token[..^4] + (token.EndsWith("AAAA", StringComparison.Ordinal) ? "BBBB" : "AAAA");

        var response = await Send(forged, devTenant: Guid.CreateVersion7());

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Without_DevAuth_the_development_header_is_refused_but_tokens_work()
    {
        await using var strict = factory.WithWebHostBuilder(b => b.UseSetting("DevAuth:Enabled", "false"));
        var tenant = Guid.CreateVersion7();

        var header = strict.CreateClient();
        header.DefaultRequestHeaders.Add(TenantFilter.HeaderName, tenant.ToString());
        Assert.Equal(HttpStatusCode.Unauthorized, (await header.GetAsync("/v1/endpoints", Ct)).StatusCode);

        var token = strict.CreateClient();
        token.DefaultRequestHeaders.Add(InternalIdentityDefaults.HeaderName, TestIdentity.Issue(tenant, "webhook-service"));
        Assert.Equal(HttpStatusCode.OK, (await token.GetAsync("/v1/endpoints", Ct)).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await strict.CreateClient().GetAsync("/v1/endpoints", Ct)).StatusCode);
    }

    private async Task<HttpResponseMessage> Send(string token, Guid? devTenant = null)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add(InternalIdentityDefaults.HeaderName, token);
        if (devTenant is { } tenant)
        {
            client.DefaultRequestHeaders.Add(TenantFilter.HeaderName, tenant.ToString());
        }

        return await client.GetAsync("/v1/endpoints", Ct);
    }
}
