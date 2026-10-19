using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using RelayGrid.Contracts;
using RelayGrid.JobProcessingService.Delivery;
using RelayGrid.JobProcessingService.Domain;

namespace RelayGrid.UnitTests.JobProcessingService;

public sealed class RetryAndClassificationTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 20, 9, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(1, 30)]
    [InlineData(2, 60)]
    [InlineData(3, 120)]
    [InlineData(8, 3600)]   // capped at 1 h
    [InlineData(30, 3600)]
    public void Standard_backoff_stays_within_full_jitter_bounds(int attempt, double maxSeconds)
    {
        var random = new Random(42);
        for (var i = 0; i < 500; i++)
        {
            var delay = RetryPolicies.Standard.NextDelay(attempt, null, random);
            Assert.InRange(delay.TotalSeconds, 1, maxSeconds);
        }
    }

    [Fact]
    public void Jitter_actually_spreads_retries()
    {
        var random = new Random(7);
        var delays = Enumerable.Range(0, 200).Select(_ => RetryPolicies.Standard.NextDelay(5, null, random).TotalSeconds).ToList();

        Assert.True(delays.Max() - delays.Min() > 200, "delays for the same attempt should be spread over most of the window");
    }

    [Fact]
    public void Retry_after_raises_the_delay_but_never_above_the_cap()
    {
        var zero = new FixedRandom(0);
        Assert.Equal(TimeSpan.FromSeconds(1), RetryPolicies.DemoFast.NextDelay(1, null, zero));               // floor
        Assert.Equal(TimeSpan.FromSeconds(7), RetryPolicies.DemoFast.NextDelay(1, TimeSpan.FromSeconds(7), zero));
        Assert.Equal(TimeSpan.FromSeconds(10), RetryPolicies.DemoFast.NextDelay(1, TimeSpan.FromMinutes(5), zero)); // cap
    }

    [Fact]
    public void Unknown_policy_names_fall_back_to_standard()
    {
        Assert.Same(RetryPolicies.DemoFast, RetryPolicies.Resolve("demo-fast"));
        Assert.Same(RetryPolicies.Standard, RetryPolicies.Resolve("weird"));
        Assert.Same(RetryPolicies.Standard, RetryPolicies.Resolve(null));
    }

    [Theory]
    [InlineData(200, AttemptDisposition.Success, null)]
    [InlineData(204, AttemptDisposition.Success, null)]
    [InlineData(301, AttemptDisposition.NonRetryable, "redirect")]
    [InlineData(400, AttemptDisposition.NonRetryable, "http_status")]
    [InlineData(401, AttemptDisposition.NonRetryable, "http_status")]
    [InlineData(404, AttemptDisposition.NonRetryable, "http_status")]
    [InlineData(410, AttemptDisposition.NonRetryable, "http_status")]
    [InlineData(408, AttemptDisposition.Retryable, "http_status")]
    [InlineData(425, AttemptDisposition.Retryable, "http_status")]
    [InlineData(429, AttemptDisposition.Retryable, "http_status")]
    [InlineData(500, AttemptDisposition.Retryable, "http_status")]
    [InlineData(503, AttemptDisposition.Retryable, "http_status")]
    public void Classifies_receiver_statuses(int status, AttemptDisposition expected, string? kind)
    {
        var result = AttemptResult.FromStatus((HttpStatusCode)status, null, Now, null, TimeSpan.FromMilliseconds(80));

        Assert.Equal(expected, result.Disposition);
        Assert.Equal(status, result.StatusCode);
        Assert.Equal(kind, result.ErrorKind);
    }

    [Fact]
    public void Reads_retry_after_as_seconds_or_date()
    {
        var bySeconds = AttemptResult.FromStatus(HttpStatusCode.TooManyRequests, new RetryConditionHeaderValue(TimeSpan.FromSeconds(12)), Now, null, TimeSpan.Zero);
        var byDate = AttemptResult.FromStatus(HttpStatusCode.ServiceUnavailable, new RetryConditionHeaderValue(Now.AddSeconds(90)), Now, null, TimeSpan.Zero);

        Assert.Equal(TimeSpan.FromSeconds(12), bySeconds.RetryAfter);
        Assert.Equal(TimeSpan.FromSeconds(90), byDate.RetryAfter);
    }

    [Fact]
    public void Envelope_splices_the_stored_payload_verbatim_and_is_valid_json()
    {
        var spec = new DeliveryDispatchSpecV1(
            Guid.CreateVersion7(), Guid.CreateVersion7(), 0, Guid.Parse("0199f6a0-0000-7000-8000-0000000000aa"), "invoice.paid", Now,
            "{ \"b\": 1,  \"a\": [2, 3] }", Guid.CreateVersion7(), "https://x.example", true, 10_000, ["whsec_x"]);

        var body = Encoding.UTF8.GetString(WebhookDeliveryExecutor.BuildBody(spec));

        Assert.Contains("\"data\":{ \"b\": 1,  \"a\": [2, 3] }", body, StringComparison.Ordinal);
        using var json = JsonDocument.Parse(body);
        Assert.Equal($"evt_{spec.EventId:N}", json.RootElement.GetProperty("id").GetString());
        Assert.Equal("invoice.paid", json.RootElement.GetProperty("type").GetString());
        Assert.Equal(Now, json.RootElement.GetProperty("occurredAt").GetDateTimeOffset());
    }

    private sealed class FixedRandom(double value) : Random
    {
        public override double NextDouble() => value;
    }
}
