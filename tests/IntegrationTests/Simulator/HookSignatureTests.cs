using System.Net;
using System.Text.Json;
using RelayGrid.Outbound;

namespace RelayGrid.IntegrationTests.Simulator;

/// <summary>SECURITY.md §4: the simulator verifies Standard Webhooks signatures and rejects invalid or stale ones with 401.</summary>
[Collection(SimulatorCollection.Name)]
public sealed class HookSignatureTests(SimulatorFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_correctly_signed_webhook_is_accepted_and_recorded_as_valid()
    {
        var client = NewClient();
        var scenario = await client.CreateScenarioAsync(new { name = "signed", mode = "always_ok", signingSecret = SimulatorTestClient.Secret });

        var response = await factory.CreateClient().SendSignedHookAsync(scenario, "dlv_0001");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var request = Assert.Single((await client.GetRequestsAsync(scenario)).Data);
        Assert.True(request.SignatureValid);
        Assert.Equal("dlv_0001", request.WebhookId);
        Assert.Equal(1, request.Sequence);
    }

    [Fact]
    public async Task A_generated_secret_works_for_signing()
    {
        var client = NewClient();
        var scenario = await client.CreateScenarioAsync(new { name = "generated", mode = "always_ok", verifySignature = true });

        var response = await factory.CreateClient().SendSignedHookAsync(scenario, "dlv_gen", secret: scenario.SigningSecret!);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Tampered_unsigned_stale_and_wrong_key_requests_get_401_and_do_not_use_up_failures()
    {
        var client = NewClient();
        var scenario = await client.CreateScenarioAsync(new
        {
            name = "strict", mode = "fail_first_n", @params = new { n = 1, status = 503 }, signingSecret = SimulatorTestClient.Secret,
        });
        var sender = factory.CreateClient();
        var tamperedBody = SimulatorTestClient.SampleBody.Select(b => b == (byte)'1' ? (byte)'9' : b).ToArray();

        HttpResponseMessage[] rejected =
        [
            await sender.SendSignedHookAsync(scenario, "dlv_tampered", body: tamperedBody, signedBody: SimulatorTestClient.SampleBody),
            await sender.SendHookAsync(scenario),
            await sender.SendSignedHookAsync(scenario, "dlv_stale", sentAt: DateTimeOffset.UtcNow.AddMinutes(-6)),
            await sender.SendSignedHookAsync(scenario, "dlv_future", sentAt: DateTimeOffset.UtcNow.AddMinutes(6)),
            await sender.SendSignedHookAsync(scenario, "dlv_wrong_key", secret: StandardWebhooks.GenerateSecret()),
        ];

        Assert.All(rejected, r => Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode));
        using (var problem = JsonDocument.Parse(await rejected[2].Content.ReadAsStringAsync(Ct)))
        {
            Assert.Contains("5 minutes", problem.RootElement.GetProperty("detail").GetString(), StringComparison.Ordinal);
        }

        // The 401s were recorded but did not count: the first *valid* request still gets the one configured failure.
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await sender.SendSignedHookAsync(scenario, "dlv_ok_1")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await sender.SendSignedHookAsync(scenario, "dlv_ok_2")).StatusCode);

        var page = await client.GetRequestsAsync(scenario);
        Assert.Equal(7, page.Summary.Received);
        Assert.Equal(5, page.Summary.RejectedSignatures);
        Assert.Equal(2, page.Summary.Counted);
        Assert.True(page.Summary.MatchesExpected);
        var rejectedRows = page.Data.Where(r => r.SignatureValid == false).ToList();
        Assert.Equal(5, rejectedRows.Count);
        Assert.All(rejectedRows, r => Assert.Equal(("401", (int?)null, (string?)null), (r.Outcome, r.Sequence, r.ExpectedOutcome)));
    }

    [Fact]
    public async Task Rotation_style_headers_with_several_signatures_are_accepted()
    {
        var client = NewClient();
        var scenario = await client.CreateScenarioAsync(new { name = "rotation", mode = "always_ok", signingSecret = SimulatorTestClient.Secret });
        var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var request = SimulatorTestClient.HookRequest(scenario, SimulatorTestClient.SampleBody);
        var oldSecret = StandardWebhooks.Sign(StandardWebhooks.GenerateSecret(), "dlv_rot", timestamp, SimulatorTestClient.SampleBody);
        var current = StandardWebhooks.Sign(SimulatorTestClient.Secret, "dlv_rot", timestamp, SimulatorTestClient.SampleBody);
        request.Headers.Add(StandardWebhooks.IdHeader, "dlv_rot");
        request.Headers.Add(StandardWebhooks.TimestampHeader, timestamp.ToString(System.Globalization.CultureInfo.InvariantCulture));
        request.Headers.Add(StandardWebhooks.SignatureHeader, $"{oldSecret} {current}");

        var response = await factory.CreateClient().SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Scenarios_without_verification_accept_unsigned_requests_and_record_null_validity()
    {
        var client = NewClient();
        var scenario = await client.CreateScenarioAsync(new { name = "open", mode = "always_ok" });

        Assert.Equal(HttpStatusCode.OK, (await factory.CreateClient().SendHookAsync(scenario)).StatusCode);

        var request = Assert.Single((await client.GetRequestsAsync(scenario)).Data);
        Assert.Null(request.SignatureValid);
        Assert.Null(request.WebhookId);
    }

    private HttpClient NewClient() => factory.CreateClientForTenant(Guid.CreateVersion7());
}
