using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using RelayGrid.FailureSimulator.Api;
using RelayGrid.Outbound;

namespace RelayGrid.IntegrationTests.Simulator;

/// <summary>Small helpers shared by the simulator tests: create scenarios and send (optionally signed) webhooks.</summary>
internal static class SimulatorTestClient
{
    public const string Secret = "whsec_MfKQ9r8GKYqrTwjUPD8ILPZIo2LaLaSw";

    public static readonly byte[] SampleBody = Encoding.UTF8.GetBytes("""{"type":"invoice.paid","data":{"invoiceId":"inv_1001"}}""");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static async Task<ScenarioResponse> CreateScenarioAsync(this HttpClient client, object request)
    {
        var response = await client.PostAsJsonAsync("/v1/simulator/scenarios", request, Ct);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"Creating the scenario failed: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync(Ct)}");
        }

        return (await response.Content.ReadFromJsonAsync<ScenarioResponse>(Ct))!;
    }

    public static string HookPath(ScenarioResponse scenario) => new Uri(scenario.HookUrl).AbsolutePath;

    /// <summary>Posts <paramref name="body"/> to the scenario's hook, unsigned.</summary>
    public static Task<HttpResponseMessage> SendHookAsync(this HttpClient client, ScenarioResponse scenario, byte[]? body = null, CancellationToken? ct = null) =>
        client.SendAsync(HookRequest(scenario, body ?? SampleBody), ct ?? Ct);

    /// <summary>Posts a correctly signed webhook (optionally with a forged timestamp or signature header).</summary>
    public static Task<HttpResponseMessage> SendSignedHookAsync(
        this HttpClient client, ScenarioResponse scenario, string webhookId, byte[]? body = null, string secret = Secret, DateTimeOffset? sentAt = null, byte[]? signedBody = null)
    {
        body ??= SampleBody;
        var timestamp = (sentAt ?? DateTimeOffset.UtcNow).ToUnixTimeSeconds();
        var request = HookRequest(scenario, body);
        request.Headers.Add(StandardWebhooks.IdHeader, webhookId);
        request.Headers.Add(StandardWebhooks.TimestampHeader, timestamp.ToString(CultureInfo.InvariantCulture));
        request.Headers.Add(StandardWebhooks.SignatureHeader, StandardWebhooks.Sign(secret, webhookId, timestamp, signedBody ?? body));
        return client.SendAsync(request, Ct);
    }

    public static HttpRequestMessage HookRequest(ScenarioResponse scenario, byte[] body)
    {
        var content = new ByteArrayContent(body);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        return new HttpRequestMessage(HttpMethod.Post, HookPath(scenario)) { Content = content };
    }

    public static async Task<ReceivedRequestsPage> GetRequestsAsync(this HttpClient client, ScenarioResponse scenario, string query = "") =>
        (await client.GetFromJsonAsync<ReceivedRequestsPage>($"/v1/simulator/scenarios/{scenario.Id}/requests{query}", Ct))!;
}
