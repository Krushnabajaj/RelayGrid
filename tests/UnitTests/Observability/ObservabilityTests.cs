using System.Diagnostics;
using RelayGrid.Observability;

namespace RelayGrid.UnitTests.Observability;

public sealed class ObservabilityTests
{
    [Theory]
    [InlineData("req-123", true)]
    [InlineData("0af7651916cd43dd8448eb211c80319c", true)]
    [InlineData("order:7731.retry_2", true)]
    [InlineData("", false)]
    [InlineData("has space", false)]
    [InlineData("line\nbreak", false)]
    [InlineData("<script>", false)]
    public void Only_plain_short_correlation_ids_are_accepted(string value, bool valid) =>
        Assert.Equal(valid, ObservabilityExtensions.IsValidCorrelationId(value));

    [Fact]
    public void Correlation_ids_over_64_characters_are_rejected() =>
        Assert.False(ObservabilityExtensions.IsValidCorrelationId(new string('a', 65)));

    [Fact]
    public void Spans_continue_or_link_a_carried_trace()
    {
        using var listener = new ActivityListener
        {
            ShouldListenTo = s => s.Name == RelayGridTelemetry.Name,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
        };
        ActivitySource.AddActivityListener(listener);
        const string carried = "00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01";

        using (var child = TraceContext.StartFrom("child", ActivityKind.Consumer, carried))
        {
            Assert.Equal("0af7651916cd43dd8448eb211c80319c", child!.TraceId.ToHexString());
            Assert.Equal("b7ad6b7169203331", child.ParentSpanId.ToHexString());
            Assert.Equal(child.Id, TraceContext.CurrentTraceParent());
        }

        using (var linked = TraceContext.StartLinked("retry", ActivityKind.Internal, carried))
        {
            Assert.NotEqual("0af7651916cd43dd8448eb211c80319c", linked!.TraceId.ToHexString()); // a new trace…
            Assert.Equal("0af7651916cd43dd8448eb211c80319c", Assert.Single(linked.Links).Context.TraceId.ToHexString()); // …linked to the old one
        }

        using var fresh = TraceContext.StartFrom("fresh", ActivityKind.Internal, "garbage");
        Assert.NotNull(fresh); // malformed carried context starts a new trace instead of failing
    }

    [Theory]
    [InlineData(200, "2xx")]
    [InlineData(503, "5xx")]
    [InlineData(null, "none")]
    public void Status_class_keeps_metric_cardinality_low(int? status, string expected) =>
        Assert.Equal(expected, RelayGridTelemetry.StatusClass(status));

    [Fact]
    public void Histograms_resolve_the_small_values_they_mostly_record()
    {
        // A 30 ms claim lag and a 3 ms local delivery must fall in their own buckets, not the first default (0–5) one.
        Assert.Contains(RelayGridTelemetry.ClaimLag.Advice!.HistogramBucketBoundaries!, b => b is > 0.025 and <= 0.05);
        Assert.Contains(RelayGridTelemetry.DeliveryDuration.Advice!.HistogramBucketBoundaries!, b => b is > 2 and <= 5);
    }
}
