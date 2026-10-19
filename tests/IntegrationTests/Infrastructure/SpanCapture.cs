using System.Collections.Concurrent;
using System.Diagnostics;
using RelayGrid.Observability;

namespace RelayGrid.IntegrationTests.Infrastructure;

/// <summary>Captures RelayGrid spans finished in this process (all in-memory hosts share it), for trace assertions.</summary>
public sealed class SpanCapture : IDisposable
{
    private readonly ConcurrentQueue<CapturedSpan> _spans = new();
    private readonly ActivityListener _listener;

    public SpanCapture()
    {
        _listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == RelayGridTelemetry.Name,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity => _spans.Enqueue(new CapturedSpan(
                activity.DisplayName,
                activity.TraceId.ToHexString(),
                activity.ParentSpanId.ToHexString(),
                activity.Links.Select(l => l.Context.TraceId.ToHexString()).ToList(),
                activity.TagObjects.ToDictionary(t => t.Key, t => t.Value?.ToString()))),
        };
        ActivitySource.AddActivityListener(_listener);
    }

    public IEnumerable<CapturedSpan> InTrace(string traceId) => _spans.Where(s => s.TraceId == traceId);

    public void Dispose() => _listener.Dispose();
}

public sealed record CapturedSpan(string Name, string TraceId, string ParentSpanId, IReadOnlyList<string> LinkedTraces, IReadOnlyDictionary<string, string?> Tags);
