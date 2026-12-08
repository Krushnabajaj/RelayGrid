using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using RelayGrid.IntegrationTests.Infrastructure;
using RelayGrid.JobProcessingService.Api;
using RelayGrid.Outbound;
using RelayGrid.WebhookService.Api;

namespace RelayGrid.IntegrationTests.EndToEnd;

/// <summary>
/// RG-018, the vertical slice end to end. The real Webhook Service and Job Service run against a private database and
/// RabbitMQ virtual host and deliver signed webhooks over a real socket to a scripted receiver on localhost:
/// API → transaction + outbox → RabbitMQ → job → lease → dispatch spec → signed POST → result → RabbitMQ → delivery state.
/// DNS is faked, so nothing ever leaves this machine.
/// </summary>
public sealed class DeliveryPipelineTests(WebhookServiceFactory shared) : IAsyncLifetime
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private Pipeline _pipeline = null!;

    public async ValueTask InitializeAsync() => _pipeline = await Pipeline.StartAsync(shared);

    public ValueTask DisposeAsync() => _pipeline.DisposeAsync();

    [Fact]
    public async Task A_webhook_that_fails_twice_is_retried_with_backoff_and_then_delivered_signed()
    {
        var url = _pipeline.Stub.Route("flaky", 503, 500, 200);
        var (endpoint, deliveryId) = await _pipeline.SendAsync(url, payload: new { invoiceId = "inv_1001", amount = 4200 });

        var detail = await _pipeline.WaitForStateAsync(deliveryId, "succeeded", TimeSpan.FromSeconds(60));

        Assert.Equal(3, detail.Delivery.AttemptCount);
        Assert.Equal([503, 500, 200], detail.Attempts.Select(a => a.StatusCode));
        Assert.Equal(["retryable", "retryable", "success"], detail.Attempts.Select(a => a.Outcome));
        Assert.True(detail.Attempts[1].StartedAt > detail.Attempts[0].FinishedAt, "retries happen after a backoff, not in a tight loop");

        var received = _pipeline.Stub.For("flaky");
        Assert.Equal(3, received.Count);
        Assert.All(received, r =>
        {
            Assert.Equal(deliveryId, r.WebhookId);                                        // stable across retries: receivers dedupe on it
            Assert.True(StandardWebhooks.Verify(endpoint.SigningSecret!, r.WebhookId, r.Timestamp, r.Signature, Encoding.UTF8.GetBytes(r.Body), DateTimeOffset.UtcNow));
            Assert.StartsWith("RelayGrid-Webhooks/", r.UserAgent, StringComparison.Ordinal);
            using var body = JsonDocument.Parse(r.Body);
            Assert.Equal("invoice.paid", body.RootElement.GetProperty("type").GetString());
            Assert.Equal("inv_1001", body.RootElement.GetProperty("data").GetProperty("invoiceId").GetString());
        });

        var jobs = await _pipeline.Jobs.CreateClientForTenant(_pipeline.Tenant).GetFromJsonAsync<JobPage>("/v1/jobs?state=succeeded", Ct);
        var job = Assert.Single(jobs!.Data);
        Assert.Equal(3, job.AttemptCount);
        var workers = await _pipeline.Jobs.CreateClientForTenant(_pipeline.Tenant).GetFromJsonAsync<List<WorkerResponse>>("/v1/workers", Ct);
        Assert.Contains(workers!, w => w.Healthy);
        var queue = await _pipeline.Jobs.CreateClientForTenant(_pipeline.Tenant).GetFromJsonAsync<QueueStatsResponse>("/v1/stats/queue", Ct);
        Assert.Equal(1, queue!.SucceededLast24h);
        Assert.Equal(0, queue.DueNow + queue.Running + queue.WaitingForRetry);
    }

    [Fact]
    public async Task Exhausted_retries_dead_letter_and_a_replay_delivers_after_the_receiver_recovers()
    {
        var url = _pipeline.Stub.Route("down", 500);
        var (_, deliveryId) = await _pipeline.SendAsync(url);

        var dead = await _pipeline.WaitForStateAsync(deliveryId, "dead_lettered", TimeSpan.FromSeconds(90));
        Assert.Equal(5, dead.Attempts.Count); // demo-fast: 5 attempts
        Assert.All(dead.Attempts, a => Assert.Equal(500, a.StatusCode));

        _pipeline.Stub.SetStatuses("down", 200);
        var replay = await _pipeline.Client.PostAsync($"/v1/deliveries/{deliveryId}:replay", null, Ct);
        Assert.Equal(HttpStatusCode.Accepted, replay.StatusCode);

        var recovered = await _pipeline.WaitForStateAsync(deliveryId, "succeeded", TimeSpan.FromSeconds(30));
        Assert.Equal(1, recovered.Delivery.ReplayGeneration);
        Assert.Equal(6, recovered.Attempts.Count);
        Assert.Equal(1, recovered.Attempts[^1].ReplayGeneration);
        Assert.Equal(200, recovered.Attempts[^1].StatusCode);
    }

    [Fact]
    public async Task A_non_retryable_response_fails_after_one_attempt()
    {
        var url = _pipeline.Stub.Route("gone", 410);
        var (_, deliveryId) = await _pipeline.SendAsync(url);

        var detail = await _pipeline.WaitForStateAsync(deliveryId, "failed", TimeSpan.FromSeconds(30));

        var attempt = Assert.Single(detail.Attempts);
        Assert.Equal("non_retryable", attempt.Outcome);
        Assert.Equal(410, attempt.StatusCode);
        Assert.Single(_pipeline.Stub.For("gone"));
    }

    [Fact]
    public async Task A_slow_receiver_times_out_and_the_retry_succeeds()
    {
        var url = _pipeline.Stub.Route("slow", TimeSpan.FromSeconds(4), 200);
        var (_, deliveryId) = await _pipeline.SendAsync(url, timeoutMs: 1000);

        var detail = await _pipeline.WaitForStateAsync(deliveryId, "succeeded", TimeSpan.FromSeconds(45));

        Assert.Equal("timeout", detail.Attempts[0].ErrorKind);
        Assert.Equal("retryable", detail.Attempts[0].Outcome);
        Assert.InRange(detail.Attempts[0].DurationMs, 900, 3000);
        Assert.Equal(200, detail.Attempts[^1].StatusCode);
    }

    [Fact]
    public async Task A_hostname_that_resolves_to_a_private_address_is_blocked_at_connect_time()
    {
        // Registration accepts the hostname (it isn't an IP literal); the connect-time guard sees 10.0.0.5 and refuses.
        var (_, deliveryId) = await _pipeline.SendAsync("https://internal.example.test/hooks/payroll");

        var detail = await _pipeline.WaitForStateAsync(deliveryId, "failed", TimeSpan.FromSeconds(30));

        var attempt = Assert.Single(detail.Attempts);
        Assert.Equal("blocked", attempt.Outcome);
        Assert.Equal("destination_blocked", attempt.ErrorKind);
        Assert.Contains("10.0.0.5", attempt.ErrorMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Cancelling_a_retrying_delivery_stops_further_attempts()
    {
        var url = _pipeline.Stub.Route("cancel-me", 503);
        var (_, deliveryId) = await _pipeline.SendAsync(url, retryPolicy: "standard"); // ≥ 1 s backoff, typically much longer
        await _pipeline.WaitForStateAsync(deliveryId, "retrying", TimeSpan.FromSeconds(30));

        var cancel = await _pipeline.Client.PostAsync($"/v1/deliveries/{deliveryId}:cancel", null, Ct);
        Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);

        var jobs = _pipeline.Jobs.CreateClientForTenant(_pipeline.Tenant);
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while ((await jobs.GetFromJsonAsync<JobPage>("/v1/jobs?state=cancelled", Ct))!.Data.Count == 0)
        {
            Assert.True(DateTime.UtcNow < deadline, "job was not cancelled");
            await Task.Delay(100, Ct);
        }

        var requestsAfterCancel = _pipeline.Stub.For("cancel-me").Count;
        await Task.Delay(1500, Ct);
        Assert.Equal(requestsAfterCancel, _pipeline.Stub.For("cancel-me").Count);
        Assert.Equal("cancelled", (await _pipeline.GetAsync(deliveryId)).Delivery.State);
    }

    [Fact]
    public async Task Shutdown_lets_an_in_flight_attempt_finish_within_the_drain_timeout()
    {
        var url = _pipeline.Stub.Route("drain-ok", TimeSpan.FromMilliseconds(1500), 200);
        await _pipeline.SendAsync(url);
        await WaitUntilAsync(() => _pipeline.Stub.For("drain-ok").Count == 1, "the attempt never reached the receiver");

        await _pipeline.Jobs.DisposeAsync(); // SIGTERM equivalent: stop claiming, drain (3 s in tests)

        var (state, outcome, kind) = await LatestJobAsync();
        Assert.Equal("succeeded", state);
        Assert.Equal("success", outcome);
        Assert.Null(kind);
    }

    [Fact]
    public async Task Shutdown_cancels_attempts_that_outlive_the_drain_and_releases_them_for_retry()
    {
        var url = _pipeline.Stub.Route("drain-slow", TimeSpan.FromSeconds(10), 200);
        await _pipeline.SendAsync(url, timeoutMs: 15_000);
        await WaitUntilAsync(() => _pipeline.Stub.For("drain-slow").Count == 1, "the attempt never reached the receiver");

        await _pipeline.Jobs.DisposeAsync(); // the attempt needs 10 s; the drain allows 3 s

        var (state, outcome, kind) = await LatestJobAsync();
        Assert.Equal("queued", state);          // released for another attempt, not lost and not stuck "running"
        Assert.Equal("unknown", outcome);      // the receiver may or may not have processed it
        Assert.Equal("worker_shutdown", kind);
    }

    [Fact]
    public async Task One_event_is_one_trace_from_the_api_call_through_the_broker_to_the_delivery_attempt()
    {
        using var spans = new SpanCapture();
        var url = _pipeline.Stub.Route("traced", 200);
        var endpoint = await (await _pipeline.Client.PostAsJsonAsync("/v1/endpoints", new { url, retryPolicy = "demo-fast" }, Ct)).Content.ReadFromJsonAsync<EndpointResponse>(Ct);
        await _pipeline.Client.PostAsJsonAsync($"/v1/endpoints/{endpoint!.Id}/subscriptions", new { eventType = "invoice.paid" }, Ct);

        var response = await _pipeline.Client.PostAsJsonAsync("/v1/events", new { eventType = "invoice.paid", payload = new { id = 7 } }, Ct);
        var traceId = response.Headers.GetValues("X-Correlation-Id").Single();  // defaults to the request's trace id
        var deliveryId = (await response.Content.ReadFromJsonAsync<EventAcceptedResponse>(Ct))!.Deliveries.Single().Id;
        var detail = await _pipeline.WaitForStateAsync(deliveryId, "succeeded", TimeSpan.FromSeconds(30));

        Assert.Matches("^[0-9a-f]{32}$", traceId);
        Assert.Equal(traceId, Assert.Single(detail.Attempts).TraceId); // the dashboard can link the attempt to the original request
        await WaitUntilAsync(() => spans.InTrace(traceId).Any(s => s.Name == "process webhooks.delivery-attempt-completed"), "result consumption span missing");
        var names = spans.InTrace(traceId).Select(s => s.Name).ToHashSet();
        Assert.Contains("publish delivery.requested", names);                 // Webhook Service outbox relay
        Assert.Contains("process jobs.delivery-requested", names);            // Job Service consumer
        Assert.Contains("deliver webhook", names);                            // the attempt
        Assert.Contains("publish delivery.attempt-completed", names);         // Job Service outbox relay
        Assert.Contains("process webhooks.delivery-attempt-completed", names); // back in the Webhook Service
        var deliver = spans.InTrace(traceId).Single(s => s.Name == "deliver webhook");
        Assert.Equal("success", deliver.Tags["relaygrid.outcome"]);
        Assert.Equal(deliveryId, deliver.Tags["relaygrid.delivery_id"]);
    }

    [Fact]
    public async Task Secrets_tokens_and_payloads_never_appear_in_logs()
    {
        const string payloadMarker = "PAYLOAD-MARKER-6f1c2e";
        var url = _pipeline.Stub.Route("quiet", 500, 200);
        var (endpoint, deliveryId) = await _pipeline.SendAsync(url, payload: new { secretNote = payloadMarker });
        await _pipeline.WaitForStateAsync(deliveryId, "succeeded", TimeSpan.FromSeconds(30));

        var logs = LogCapture.Instance.Entries.ToList();
        var deliveryGuid = Guid.ParseExact(deliveryId[4..], "N").ToString();
        Assert.Contains(logs, l => l.Contains(deliveryGuid, StringComparison.Ordinal)); // the attempts were logged…
        Assert.DoesNotContain(logs, l => l.Contains(endpoint.SigningSecret!, StringComparison.Ordinal));
        Assert.DoesNotContain(logs, l => l.Contains(endpoint.SigningSecret![6..], StringComparison.Ordinal)); // not even the key part
        Assert.DoesNotContain(logs, l => l.Contains(TestEnvironment.InternalToken, StringComparison.Ordinal));
        Assert.DoesNotContain(logs, l => l.Contains(payloadMarker, StringComparison.Ordinal));
    }

    private async Task<(string State, string Outcome, string? ErrorKind)> LatestJobAsync()
    {
        await using var connection = new Npgsql.NpgsqlConnection(_pipeline.Environment.Database.ConnectionStringFor("jobs", _pipeline.Environment.DatabaseName));
        await connection.OpenAsync(Ct);
        await using var cmd = new Npgsql.NpgsqlCommand(
            "SELECT j.state, e.outcome, e.error_kind FROM jobs.jobs j JOIN jobs.job_executions e ON e.job_id = j.id ORDER BY e.finished_at DESC LIMIT 1", connection);
        await using var reader = await cmd.ExecuteReaderAsync(Ct);
        Assert.True(await reader.ReadAsync(Ct), "no execution recorded");
        return (reader.GetString(0), reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetString(2));
    }

    [Fact]
    public async Task A_burst_of_events_is_delivered_exactly_once_each()
    {
        // Exercises the batched outbox publish and the concurrent delivery.requested consumer together.
        var url = _pipeline.Stub.Route("burst", 200);
        var (_, first) = await _pipeline.SendAsync(url);
        var expected = new HashSet<string> { first };
        for (var i = 1; i < 60; i++)
        {
            var accepted = await (await _pipeline.Client.PostAsJsonAsync("/v1/events", new { eventType = "invoice.paid", payload = new { i } }, Ct))
                .Content.ReadFromJsonAsync<EventAcceptedResponse>(Ct);
            expected.Add(accepted!.Deliveries.Single().Id);
        }

        await WaitUntilAsync(() => _pipeline.Stub.For("burst").Count >= 60, "not every event was delivered");
        await Task.Delay(500, Ct); // a duplicate would arrive right behind the originals

        var received = _pipeline.Stub.For("burst");
        Assert.Equal(60, received.Count);
        Assert.Equal(expected.Order(), received.Select(r => r.WebhookId).Order());
    }

    [Fact]
    public async Task The_failure_simulator_verifies_each_signed_retry_and_reports_what_it_expected()
    {
        // RG-017 + RG-018 against the real Simulator over a real socket: fail twice with 503, then accept.
        await using var simulator = await SimulatorHost.StartAsync(_pipeline.Environment);
        var scenarios = simulator.CreateClientForTenant(_pipeline.Tenant);

        // The endpoint comes first so the scenario can verify signatures with the endpoint's own secret.
        var endpoint = (await (await _pipeline.Client.PostAsJsonAsync("/v1/endpoints", new { url = $"{simulator.BaseUrl}/hooks/pending", retryPolicy = "demo-fast" }, Ct))
            .Content.ReadFromJsonAsync<EndpointResponse>(Ct))!;
        var created = await scenarios.PostAsJsonAsync("/v1/simulator/scenarios",
            new { name = "Fails twice", mode = "fail_first_n", @params = new { n = 2, status = 503 }, signingSecret = endpoint.SigningSecret }, Ct);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var scenario = JsonDocument.Parse(await created.Content.ReadAsStringAsync(Ct));
        var scenarioId = scenario.RootElement.GetProperty("id").GetString();
        var hookUrl = scenario.RootElement.GetProperty("hookUrl").GetString();
        Assert.True(scenario.RootElement.GetProperty("verifySignature").GetBoolean());

        (await _pipeline.Client.PatchAsJsonAsync($"/v1/endpoints/{endpoint.Id}", new { url = hookUrl }, Ct)).EnsureSuccessStatusCode();
        (await _pipeline.Client.PostAsJsonAsync($"/v1/endpoints/{endpoint.Id}/subscriptions", new { eventType = "invoice.paid" }, Ct)).EnsureSuccessStatusCode();
        var accepted = await (await _pipeline.Client.PostAsJsonAsync("/v1/events", new { eventType = "invoice.paid", payload = new { invoiceId = "inv_2001" } }, Ct))
            .Content.ReadFromJsonAsync<EventAcceptedResponse>(Ct);

        var detail = await _pipeline.WaitForStateAsync(accepted!.Deliveries.Single().Id, "succeeded", TimeSpan.FromSeconds(60));
        Assert.Equal([503, 503, 200], detail.Attempts.Select(a => a.StatusCode));

        using var report = JsonDocument.Parse(await scenarios.GetStringAsync($"/v1/simulator/scenarios/{scenarioId}/requests", Ct));
        var summary = report.RootElement.GetProperty("summary");
        Assert.Equal(3, summary.GetProperty("received").GetInt32());
        Assert.Equal(0, summary.GetProperty("rejectedSignatures").GetInt32());
        Assert.True(summary.GetProperty("matchesExpected").GetBoolean());
        Assert.All(report.RootElement.GetProperty("data").EnumerateArray(), r => Assert.True(r.GetProperty("signatureValid").GetBoolean()));
    }

    private static async Task WaitUntilAsync(Func<bool> condition, string message)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, message);
            await Task.Delay(50, Ct);
        }
    }

    private sealed class Pipeline : IAsyncDisposable
    {
        private static readonly Dictionary<string, IPAddress> Dns = new()
        {
            ["localhost"] = IPAddress.Loopback,
            ["internal.example.test"] = IPAddress.Parse("10.0.0.5"),
        };

        public required WebhookServiceHost Webhooks { get; init; }

        public required JobServiceHostWithClients Jobs { get; init; }

        public required StubReceiver Stub { get; init; }

        public required TestEnvironment Environment { get; init; }

        public Guid Tenant { get; } = Guid.CreateVersion7();

        public HttpClient Client => _client ??= Webhooks.CreateClientForTenant(Tenant);

        private HttpClient? _client;

        public static async Task<Pipeline> StartAsync(WebhookServiceFactory shared)
        {
            var environment = await TestEnvironment.CreateIsolatedAsync(shared.Database, shared.Broker, "pipeline");
            var webhooks = new WebhookServiceHost(() => environment);
            await webhooks.MigrateAsync();
            var jobs = new JobServiceHostWithClients(environment, webhooks, Dns);
            await jobs.MigrateAsync();
            return new Pipeline { Webhooks = webhooks, Jobs = jobs, Stub = await StubReceiver.StartAsync(), Environment = environment };
        }

        public async Task<(EndpointResponse Endpoint, string DeliveryId)> SendAsync(string url, object? payload = null, int? timeoutMs = null, string retryPolicy = "demo-fast")
        {
            var endpointResponse = await Client.PostAsJsonAsync("/v1/endpoints", new { url, retryPolicy, timeoutMs }, Ct);
            Assert.True(endpointResponse.IsSuccessStatusCode, await endpointResponse.Content.ReadAsStringAsync(Ct));
            var endpoint = (await endpointResponse.Content.ReadFromJsonAsync<EndpointResponse>(Ct))!;
            (await Client.PostAsJsonAsync($"/v1/endpoints/{endpoint.Id}/subscriptions", new { eventType = "invoice.paid" }, Ct)).EnsureSuccessStatusCode();
            var accepted = await (await Client.PostAsJsonAsync("/v1/events", new { eventType = "invoice.paid", payload = payload ?? new { id = 1 } }, Ct))
                .Content.ReadFromJsonAsync<EventAcceptedResponse>(Ct);
            return (endpoint, accepted!.Deliveries.Single().Id);
        }

        public async Task<DeliveryDetailResponse> GetAsync(string deliveryId) =>
            (await Client.GetFromJsonAsync<DeliveryDetailResponse>($"/v1/deliveries/{deliveryId}", Ct))!;

        public async Task<DeliveryDetailResponse> WaitForStateAsync(string deliveryId, string state, TimeSpan timeout)
        {
            var deadline = DateTime.UtcNow + timeout;
            while (true)
            {
                var detail = await GetAsync(deliveryId);
                if (detail.Delivery.State == state)
                {
                    return detail;
                }

                Assert.True(
                    DateTime.UtcNow < deadline,
                    $"delivery {deliveryId} is {detail.Delivery.State} after {timeout}, expected {state}; attempts: {string.Join(", ", detail.Attempts.Select(a => $"{a.Outcome}/{a.StatusCode}/{a.ErrorKind}"))}");
                await Task.Delay(100, Ct);
            }
        }

        public async ValueTask DisposeAsync()
        {
            _client?.Dispose();
            await Stub.DisposeAsync();
            await Jobs.DisposeAsync();
            await Webhooks.DisposeAsync();
        }
    }
}

/// <summary>Adds the dev tenant header helper to the Job Service host.</summary>
public sealed class JobServiceHostWithClients(TestEnvironment environment, WebhookServiceHost webhooks, IReadOnlyDictionary<string, IPAddress> dns)
    : IAsyncDisposable
{
    private readonly JobServiceHost _host = new(environment, webhooks, dns);

    public Task MigrateAsync() => _host.MigrateAsync();

    /// <summary>A client that calls as <paramref name="tenantId"/> with a Gateway-signed identity token.</summary>
    public HttpClient CreateClientForTenant(Guid tenantId) => _host.CreateDefaultClient(new TestIdentity.Handler(tenantId, "job-service"));

    public ValueTask DisposeAsync() => _host.DisposeAsync();
}
