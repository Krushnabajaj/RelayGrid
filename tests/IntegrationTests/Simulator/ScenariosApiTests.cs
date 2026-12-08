using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Npgsql;
using RelayGrid.FailureSimulator.Api;

namespace RelayGrid.IntegrationTests.Simulator;

[Collection(SimulatorCollection.Name)]
public sealed class ScenariosApiTests(SimulatorFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Create_returns_201_with_location_hook_url_and_24_hour_expiry()
    {
        var client = factory.CreateClientForTenant(Guid.CreateVersion7());

        var response = await client.PostAsJsonAsync("/v1/simulator/scenarios",
            new { name = "Billing outage", mode = "fail_first_n", @params = new { n = 3, status = 503, retryAfterSeconds = 2 } }, Ct);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = (await response.Content.ReadFromJsonAsync<ScenarioResponse>(Ct))!;
        Assert.Matches("^scn_[0-9a-f]{32}$", created.Id);
        Assert.Equal($"/v1/simulator/scenarios/{created.Id}", response.Headers.Location?.OriginalString);
        Assert.Equal($"{SimulatorFactory.PublicBaseUrl}/hooks/{created.Id}", created.HookUrl);
        Assert.Equal("fail_first_n", created.Mode);
        Assert.Equal(3, created.Params.N);
        Assert.Equal(503, created.Params.Status);
        Assert.Equal(2, created.Params.RetryAfterSeconds);
        Assert.False(created.VerifySignature);
        Assert.Null(created.SigningSecret);
        Assert.Equal(TimeSpan.FromHours(24), created.ExpiresAt - created.CreatedAt);
        Assert.Equal("The first 3 requests get 503, then every request gets 200. Failure responses carry Retry-After: 2.", created.Expected);

        var fetched = await client.GetFromJsonAsync<ScenarioResponse>($"/v1/simulator/scenarios/{created.Id}", Ct);
        Assert.Equivalent(created, fetched, strict: true);
    }

    [Fact]
    public async Task Params_only_contain_what_the_mode_uses_with_defaults_filled_in()
    {
        var client = factory.CreateClientForTenant(Guid.CreateVersion7());

        var created = await client.CreateScenarioAsync(new { name = "Timeouts", mode = "timeout" });
        var json = await client.GetStringAsync($"/v1/simulator/scenarios/{created.Id}", Ct);

        using var document = JsonDocument.Parse(json);
        Assert.Equal("""{"holdMs":35000}""", document.RootElement.GetProperty("params").GetRawText());
    }

    [Fact]
    public async Task Invalid_input_returns_problem_details_naming_each_field()
    {
        var client = factory.CreateClientForTenant(Guid.CreateVersion7());

        var response = await client.PostAsJsonAsync("/v1/simulator/scenarios",
            new { name = "", mode = "fail_first_n", @params = new { n = 50, delayMs = 10 }, signingSecret = "not-a-secret" }, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        var fields = problem.RootElement.GetProperty("errors").EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal);
        Assert.Equal(["name", "params.delayMs", "params.n", "signingSecret"], fields);
    }

    [Fact]
    public async Task Unknown_mode_and_malformed_json_return_400()
    {
        var client = factory.CreateClientForTenant(Guid.CreateVersion7());

        var unknownMode = await client.PostAsJsonAsync("/v1/simulator/scenarios", new { name = "x", mode = "chaos_monkey" }, Ct);
        using var malformed = new StringContent("{\"name\": ", Encoding.UTF8, "application/json");
        var malformedResponse = await client.PostAsync("/v1/simulator/scenarios", malformed, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, unknownMode.StatusCode);
        Assert.Contains("always_ok", await unknownMode.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.BadRequest, malformedResponse.StatusCode);
        Assert.Equal("application/problem+json", malformedResponse.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Management_bodies_over_16_KB_are_refused_with_413()
    {
        var client = factory.CreateClientForTenant(Guid.CreateVersion7());

        var response = await client.PostAsJsonAsync("/v1/simulator/scenarios", new { name = new string('n', 17 * 1024), mode = "always_ok" }, Ct);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
    }

    [Fact]
    public async Task A_generated_signing_secret_is_returned_once_and_never_again()
    {
        var client = factory.CreateClientForTenant(Guid.CreateVersion7());

        var created = await client.CreateScenarioAsync(new { name = "Signed", mode = "always_ok", verifySignature = true });
        var fetched = await client.GetStringAsync($"/v1/simulator/scenarios/{created.Id}", Ct);
        var listed = await client.GetStringAsync("/v1/simulator/scenarios", Ct);

        Assert.True(created.VerifySignature);
        Assert.StartsWith("whsec_", created.SigningSecret, StringComparison.Ordinal);
        Assert.DoesNotContain("whsec_", fetched, StringComparison.Ordinal);
        Assert.DoesNotContain("signingSecret", fetched, StringComparison.Ordinal);
        Assert.DoesNotContain("whsec_", listed, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Requests_without_the_dev_tenant_header_get_401()
    {
        var response = await factory.CreateClient().GetAsync("/v1/simulator/scenarios", Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Another_tenant_gets_404_for_every_operation_and_never_sees_the_scenario_listed()
    {
        var owner = factory.CreateClientForTenant(Guid.CreateVersion7());
        var other = factory.CreateClientForTenant(Guid.CreateVersion7());
        var scenario = await owner.CreateScenarioAsync(new { name = "Private", mode = "always_ok" });
        await owner.SendHookAsync(scenario);

        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/v1/simulator/scenarios/{scenario.Id}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/v1/simulator/scenarios/{scenario.Id}/requests", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.DeleteAsync($"/v1/simulator/scenarios/{scenario.Id}", Ct)).StatusCode);
        var otherList = await other.GetFromJsonAsync<Page<ScenarioResponse>>("/v1/simulator/scenarios", Ct);
        Assert.Empty(otherList!.Data);

        // The owner still has it, untouched.
        var mine = await owner.GetFromJsonAsync<ScenarioResponse>($"/v1/simulator/scenarios/{scenario.Id}", Ct);
        Assert.Equal(1, mine!.ReceivedCount);
    }

    [Theory]
    [InlineData("scn_123")]
    [InlineData("ep_0193f1c2a7b84c3d9e0f112233445566")]
    [InlineData("scn_0193f1c2a7b84c3d9e0f112233445566")]
    public async Task Malformed_or_unknown_ids_return_404(string id)
    {
        var client = factory.CreateClientForTenant(Guid.CreateVersion7());

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/v1/simulator/scenarios/{id}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"/v1/simulator/scenarios/{id}", Ct)).StatusCode);
    }

    [Fact]
    public async Task List_pages_newest_first_with_a_cursor()
    {
        var client = factory.CreateClientForTenant(Guid.CreateVersion7());
        var ids = new List<string>();
        for (var i = 0; i < 5; i++)
        {
            ids.Add((await client.CreateScenarioAsync(new { name = $"s{i}", mode = "always_ok" })).Id);
        }

        var first = await client.GetFromJsonAsync<Page<ScenarioResponse>>("/v1/simulator/scenarios?limit=2", Ct);
        var second = await client.GetFromJsonAsync<Page<ScenarioResponse>>($"/v1/simulator/scenarios?limit=2&cursor={first!.NextCursor}", Ct);
        var third = await client.GetFromJsonAsync<Page<ScenarioResponse>>($"/v1/simulator/scenarios?limit=2&cursor={second!.NextCursor}", Ct);

        ids.Reverse();
        Assert.Equal(ids, first.Data.Concat(second.Data).Concat(third!.Data).Select(s => s.Id));
        Assert.Null(third.NextCursor);
    }

    [Theory]
    [InlineData("?limit=0")]
    [InlineData("?limit=101")]
    [InlineData("?cursor=garbage!")]
    public async Task Invalid_paging_returns_400(string query)
    {
        var client = factory.CreateClientForTenant(Guid.CreateVersion7());

        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync($"/v1/simulator/scenarios{query}", Ct)).StatusCode);
    }

    [Fact]
    public async Task Delete_removes_the_scenario_its_requests_and_its_hook()
    {
        var client = factory.CreateClientForTenant(Guid.CreateVersion7());
        var scenario = await client.CreateScenarioAsync(new { name = "Short-lived", mode = "always_ok" });
        await client.SendHookAsync(scenario);

        var deleted = await client.DeleteAsync($"/v1/simulator/scenarios/{scenario.Id}", Ct);

        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/v1/simulator/scenarios/{scenario.Id}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.SendHookAsync(scenario)).StatusCode);
        Assert.Equal(0, await factory.CountAdminAsync("SELECT count(*) FROM simulator.received_requests WHERE scenario_id = @id", new NpgsqlParameter("id", ScenarioGuid(scenario))));
    }

    [Fact]
    public async Task Expired_scenarios_disappear_immediately_and_the_cleanup_sweep_deletes_them()
    {
        var client = factory.CreateClientForTenant(Guid.CreateVersion7());
        var expired = await client.CreateScenarioAsync(new { name = "Old", mode = "always_ok" });
        var live = await client.CreateScenarioAsync(new { name = "New", mode = "always_ok" });
        Assert.Equal(HttpStatusCode.OK, (await client.SendHookAsync(expired)).StatusCode);

        await factory.ExecuteAdminAsync(
            "UPDATE simulator.scenarios SET expires_at = now() - interval '1 hour' WHERE id = @id", new NpgsqlParameter("id", ScenarioGuid(expired)));

        Assert.Equal(HttpStatusCode.NotFound, (await client.SendHookAsync(expired)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/v1/simulator/scenarios/{expired.Id}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/v1/simulator/scenarios/{expired.Id}/requests", Ct)).StatusCode);
        var listed = await client.GetFromJsonAsync<Page<ScenarioResponse>>("/v1/simulator/scenarios", Ct);
        Assert.Equal([live.Id], listed!.Data.Select(s => s.Id));

        Assert.True(await factory.PurgeExpiredAsync() >= 1);

        Assert.Equal(0, await factory.CountAdminAsync("SELECT count(*) FROM simulator.scenarios WHERE id = @id", new NpgsqlParameter("id", ScenarioGuid(expired))));
        Assert.Equal(0, await factory.CountAdminAsync("SELECT count(*) FROM simulator.received_requests WHERE scenario_id = @id", new NpgsqlParameter("id", ScenarioGuid(expired))));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/v1/simulator/scenarios/{live.Id}", Ct)).StatusCode);
    }

    [Fact]
    public async Task Health_endpoints_report_healthy()
    {
        var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/live", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/ready", Ct)).StatusCode);
    }

    internal static Guid ScenarioGuid(ScenarioResponse scenario) => Guid.ParseExact(scenario.Id["scn_".Length..], "N");
}
