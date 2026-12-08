using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using RelayGrid.FailureSimulator.Api;
using RelayGrid.FailureSimulator.Domain;

namespace RelayGrid.IntegrationTests.Simulator;

/// <summary>Every mode, end to end over HTTP against PostgreSQL.</summary>
[Collection(SimulatorCollection.Name)]
public sealed class HookModesTests(SimulatorFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Always_ok_answers_200_with_the_sequence_number_and_no_tenant_header_is_needed()
    {
        var scenario = await NewClient().CreateScenarioAsync(new { name = "ok", mode = "always_ok" });
        var anonymous = factory.CreateClient();

        var first = await anonymous.SendHookAsync(scenario);
        var second = await anonymous.SendHookAsync(scenario);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(new HookResponse(scenario.Id, 1, 200), await first.Content.ReadFromJsonAsync<HookResponse>(Ct));
        Assert.Equal(new HookResponse(scenario.Id, 2, 200), await second.Content.ReadFromJsonAsync<HookResponse>(Ct));
        Assert.False(first.Headers.Contains("Retry-After"));
    }

    [Fact]
    public async Task Always_fail_answers_its_status_with_retry_after()
    {
        var scenario = await NewClient().CreateScenarioAsync(new { name = "down", mode = "always_fail", @params = new { status = 503, retryAfterSeconds = 7 } });

        var responses = await SendSequentiallyAsync(scenario, 3);

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.ServiceUnavailable, r.StatusCode));
        Assert.All(responses, r => Assert.Equal(TimeSpan.FromSeconds(7), r.Headers.RetryAfter?.Delta));
    }

    [Fact]
    public async Task Fail_first_n_fails_n_times_then_succeeds()
    {
        var client = NewClient();
        var scenario = await client.CreateScenarioAsync(new { name = "recovering", mode = "fail_first_n", @params = new { n = 3, status = 500, retryAfterSeconds = 1 } });

        var responses = await SendSequentiallyAsync(scenario, 5);

        Assert.Equal([500, 500, 500, 200, 200], responses.Select(r => (int)r.StatusCode));
        Assert.Equal([true, true, true, false, false], responses.Select(r => r.Headers.Contains("Retry-After")));
        var page = await client.GetRequestsAsync(scenario);
        Assert.True(page.Summary.MatchesExpected);
        Assert.Equal("200", page.Summary.NextExpectedOutcome);
    }

    [Fact]
    public async Task Fail_first_n_stays_exact_under_concurrent_requests()
    {
        var client = NewClient();
        var scenario = await client.CreateScenarioAsync(new { name = "race", mode = "fail_first_n", @params = new { n = 5, status = 503 } });
        var hookClient = factory.CreateClient();

        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tasks = Enumerable.Range(0, 30).Select(_ => Task.Run(async () =>
        {
            await start.Task;
            var response = await hookClient.SendHookAsync(scenario);
            return (Status: (int)response.StatusCode, Body: (await response.Content.ReadFromJsonAsync<HookResponse>(Ct))!);
        }, Ct)).ToList();
        start.SetResult();
        var results = await Task.WhenAll(tasks);

        Assert.Equal(5, results.Count(r => r.Status == 503));
        Assert.Equal(25, results.Count(r => r.Status == 200));
        Assert.Equal(Enumerable.Range(1, 30), results.Select(r => r.Body.Sequence).Order());
        Assert.All(results, r => Assert.Equal(r.Body.Sequence <= 5 ? 503 : 200, r.Status));

        var fetched = await client.GetFromJsonAsync<ScenarioResponse>($"/v1/simulator/scenarios/{scenario.Id}", Ct);
        Assert.Equal(30, fetched!.ReceivedCount);
        var page = await client.GetRequestsAsync(scenario, "?limit=100");
        Assert.Equal(30, page.Data.Count);
        Assert.True(page.Summary.MatchesExpected);
    }

    [Fact]
    public async Task Seeded_flaky_is_reproducible_over_http()
    {
        var client = NewClient();
        var scenario = await client.CreateScenarioAsync(new { name = "flaky", mode = "flaky_percent", @params = new { percent = 50, status = 500, seed = 42 } });

        var responses = await SendSequentiallyAsync(scenario, 20);

        // Same pinned pattern as the unit test: the seed fixes which request numbers fail.
        Assert.Equal([500, 200, 200, 200, 200, 200, 500, 500, 500, 200, 500, 500, 200, 200, 200, 500, 200, 200, 500, 500], responses.Select(r => (int)r.StatusCode));
        var page = await client.GetRequestsAsync(scenario, "?limit=100");
        Assert.True(page.Summary.MatchesExpected);
        Assert.Equal(new Dictionary<string, int> { ["200"] = 11, ["500"] = 9 }, page.Summary.ActualOutcomes);
    }

    [Fact]
    public async Task Unseeded_flaky_reports_actual_outcomes_without_an_expectation()
    {
        var client = NewClient();
        var always = await client.CreateScenarioAsync(new { name = "all", mode = "flaky_percent", @params = new { percent = 100, status = 502 } });
        var random = await client.CreateScenarioAsync(new { name = "random", mode = "flaky_percent", @params = new { percent = 50 } });

        Assert.All(await SendSequentiallyAsync(always, 5), r => Assert.Equal(HttpStatusCode.BadGateway, r.StatusCode));
        var randomStatuses = (await SendSequentiallyAsync(random, 10)).Select(r => (int)r.StatusCode).ToList();

        Assert.All(randomStatuses, s => Assert.Contains(s, new[] { 200, 500 }));
        var summary = (await client.GetRequestsAsync(random)).Summary;
        Assert.Null(summary.ExpectedOutcomes);
        Assert.Null(summary.MatchesExpected);
        Assert.Equal(10, summary.ActualOutcomes.Values.Sum());
    }

    [Fact]
    public async Task Slow_waits_before_answering_200_and_records_the_delay()
    {
        var client = NewClient();
        var scenario = await client.CreateScenarioAsync(new { name = "slow", mode = "slow", @params = new { delayMs = 400 } });

        var stopwatch = Stopwatch.StartNew();
        var response = await client.SendHookAsync(scenario);
        stopwatch.Stop();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(stopwatch.ElapsedMilliseconds >= 390, $"Answered after {stopwatch.ElapsedMilliseconds} ms.");
        var request = Assert.Single((await client.GetRequestsAsync(scenario)).Data);
        Assert.Equal("200", request.Outcome);
        Assert.True(request.RespondedAfterMs >= 390, $"Recorded {request.RespondedAfterMs} ms.");
    }

    [Fact]
    public async Task Timeout_holds_until_the_client_gives_up_and_records_no_response()
    {
        var client = NewClient();
        var scenario = await client.CreateScenarioAsync(new { name = "black hole", mode = "timeout" });

        using var clientTimeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        clientTimeout.CancelAfter(TimeSpan.FromMilliseconds(500));
        var stopwatch = Stopwatch.StartNew();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.SendHookAsync(scenario, ct: clientTimeout.Token));
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(5));

        // The server notices the disconnect and finishes the record asynchronously.
        var request = await WaitForAsync(client, scenario, r => r.Outcome != Outcomes.Pending);
        Assert.Equal(Outcomes.NoResponse, request.Outcome);
        Assert.Null(request.RespondedStatus);
        Assert.InRange(request.RespondedAfterMs!.Value, 400, 10_000);
        var summary = (await client.GetRequestsAsync(scenario)).Summary;
        Assert.True(summary.MatchesExpected);
        Assert.Equal(0, summary.Pending);
    }

    [Fact]
    public async Task Timeout_that_the_client_waits_out_answers_200_and_is_flagged_as_unexpected()
    {
        var client = NewClient();
        var scenario = await client.CreateScenarioAsync(new { name = "short hold", mode = "timeout", @params = new { holdMs = 300 } });

        var response = await client.SendHookAsync(scenario);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var page = await client.GetRequestsAsync(scenario);
        Assert.Equal("200", Assert.Single(page.Data).Outcome);
        Assert.Equal(Outcomes.NoResponse, page.Data[0].ExpectedOutcome);
        Assert.False(page.Summary.MatchesExpected);
    }

    [Fact]
    public async Task A_held_request_shows_as_pending_while_it_waits()
    {
        var client = NewClient();
        var scenario = await client.CreateScenarioAsync(new { name = "slow", mode = "slow", @params = new { delayMs = 3000 } });

        var inFlight = client.SendHookAsync(scenario);
        var pending = await WaitForAsync(client, scenario, _ => true);
        Assert.Equal(Outcomes.Pending, pending.Outcome);
        Assert.Equal(1, (await client.GetRequestsAsync(scenario)).Summary.Pending);

        Assert.Equal(HttpStatusCode.OK, (await inFlight).StatusCode);
        Assert.Equal("200", Assert.Single((await client.GetRequestsAsync(scenario)).Data).Outcome);
    }

    [Fact]
    public async Task Status_sequence_answers_in_order_then_repeats_the_last()
    {
        var client = NewClient();
        var scenario = await client.CreateScenarioAsync(new { name = "sequence", mode = "status_sequence", @params = new { statuses = new[] { 500, 429, 204, 410 }, retryAfterSeconds = 3 } });

        var responses = await SendSequentiallyAsync(scenario, 6);

        Assert.Equal([500, 429, 204, 410, 410, 410], responses.Select(r => (int)r.StatusCode));
        Assert.Equal([true, true, false, true, true, true], responses.Select(r => r.Headers.Contains("Retry-After")));
        Assert.Equal(0, responses[2].Content.Headers.ContentLength ?? (await responses[2].Content.ReadAsByteArrayAsync(Ct)).Length);
        Assert.True((await client.GetRequestsAsync(scenario)).Summary.MatchesExpected);
    }

    [Theory]
    [InlineData("/hooks/scn_0193f1c2a7b84c3d9e0f112233445566")]
    [InlineData("/hooks/not-a-scenario")]
    [InlineData("/hooks/ep_0193f1c2a7b84c3d9e0f112233445566")]
    public async Task Unknown_scenarios_return_404(string path)
    {
        using var content = new ByteArrayContent(SimulatorTestClient.SampleBody);

        var response = await factory.CreateClient().PostAsync(path, content, Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Bodies_are_measured_but_never_stored_and_oversized_ones_get_413()
    {
        var client = NewClient();
        var scenario = await client.CreateScenarioAsync(new { name = "sizes", mode = "always_ok" });

        Assert.Equal(HttpStatusCode.OK, (await client.SendHookAsync(scenario, new byte[300 * 1024])).StatusCode);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await client.SendHookAsync(scenario, new byte[(512 * 1024) + 1])).StatusCode);

        var recorded = Assert.Single((await client.GetRequestsAsync(scenario)).Data);
        Assert.Equal(300 * 1024, recorded.BodyBytes);
        var columns = await factory.CountAdminAsync(
            "SELECT count(*) FROM information_schema.columns WHERE table_schema = 'simulator' AND table_name = 'received_requests' AND (column_name LIKE '%body%' AND column_name <> 'body_bytes' OR data_type IN ('bytea', 'text', 'json', 'jsonb'))");
        Assert.Equal(0, columns);
    }

    private HttpClient NewClient() => factory.CreateClientForTenant(Guid.CreateVersion7());

    private async Task<List<HttpResponseMessage>> SendSequentiallyAsync(ScenarioResponse scenario, int count)
    {
        var client = factory.CreateClient();
        var responses = new List<HttpResponseMessage>();
        for (var i = 0; i < count; i++)
        {
            responses.Add(await client.SendHookAsync(scenario));
        }

        return responses;
    }

    private static async Task<ReceivedRequestResponse> WaitForAsync(HttpClient client, ScenarioResponse scenario, Func<ReceivedRequestResponse, bool> condition)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (DateTime.UtcNow < deadline)
        {
            var page = await client.GetRequestsAsync(scenario);
            if (page.Data is [var request] && condition(request))
            {
                return request;
            }

            await Task.Delay(50, Ct);
        }

        throw new TimeoutException("The received request did not reach the expected state within 10 seconds.");
    }
}
