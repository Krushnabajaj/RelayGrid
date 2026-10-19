using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace RelayGrid.Observability;

/// <summary>
/// RelayGrid's own spans and metrics (ARCHITECTURE.md §11). Metric tags are kept low-cardinality (no tenant, delivery
/// or endpoint ids: those go on spans and logs), so the series count stays far below hosted free-tier limits.
/// </summary>
public static class RelayGridTelemetry
{
    public const string Name = "RelayGrid";

    public static readonly ActivitySource Source = new(Name, "1.0.0");

    public static readonly Meter Meter = new(Name, "1.0.0");

    public static readonly Counter<long> EventsAccepted =
        Meter.CreateCounter<long>("relaygrid.events.accepted", "{event}", "Events durably accepted (replays of an idempotency key are not counted).");

    public static readonly Counter<long> DeliveryAttempts =
        Meter.CreateCounter<long>("relaygrid.delivery.attempts", "{attempt}", "Delivery attempts by outcome and HTTP status class.");

    // Bucket boundaries fit each unit. With OpenTelemetry's defaults (0, 5, 10, 25, …) every sub-5 value lands in the
    // first bucket, so a percentile is only an interpolated guess inside it: a 30 ms claim lag showed as 4.75 s.
    public static readonly Histogram<double> DeliveryDuration =
        Meter.CreateHistogram("relaygrid.delivery.duration", "ms", "Time from sending a webhook to receiving the response (or giving up).",
            tags: null, advice: new InstrumentAdvice<double> { HistogramBucketBoundaries = [1, 2, 5, 10, 25, 50, 100, 250, 500, 1000, 2500, 5000, 10000, 30000] });

    public static readonly Histogram<double> ClaimLag =
        Meter.CreateHistogram("relaygrid.jobs.claim_lag", "s", "How late a job was claimed relative to when it became due.",
            tags: null, advice: new InstrumentAdvice<double> { HistogramBucketBoundaries = [0.005, 0.01, 0.025, 0.05, 0.1, 0.25, 0.5, 1, 2.5, 5, 10, 30, 60, 300] });

    public static readonly Counter<long> MessagesPublished =
        Meter.CreateCounter<long>("relaygrid.messages.published", "{message}", "Outbox messages confirmed by the broker.");

    public static readonly Counter<long> MessagesConsumed =
        Meter.CreateCounter<long>("relaygrid.messages.consumed", "{message}", "Messages consumed, by result (processed, duplicate, poison, failed).");

    /// <summary>"2xx", "4xx", … or "none" when there was no HTTP response (timeout, network, blocked).</summary>
    public static string StatusClass(int? statusCode) => statusCode is { } s ? $"{s / 100}xx" : "none";
}

/// <summary>W3C trace-context helpers for carrying a trace across async hops (outbox rows, messages, job rows).</summary>
public static class TraceContext
{
    /// <summary>The current span as a W3C <c>traceparent</c> value, or null.</summary>
    public static string? CurrentTraceParent() =>
        Activity.Current is { IdFormat: ActivityIdFormat.W3C } activity ? activity.Id : null;

    public static ActivityContext? Parse(string? traceParent) =>
        traceParent is not null && ActivityContext.TryParse(traceParent, null, out var context) ? context : null;

    /// <summary>Starts a span that continues <paramref name="traceParent"/> (or a new trace if there is none).</summary>
    public static Activity? StartFrom(string name, ActivityKind kind, string? traceParent) =>
        Parse(traceParent) is { } parent
            ? RelayGridTelemetry.Source.StartActivity(name, kind, parent)
            : RelayGridTelemetry.Source.StartActivity(name, kind);

    /// <summary>
    /// Starts a new root span linked to <paramref name="traceParent"/>. Used for work that happens long after the
    /// original request (a retry hours later), so one trace doesn't grow without bound.
    /// </summary>
    public static Activity? StartLinked(string name, ActivityKind kind, string? traceParent) =>
        Parse(traceParent) is { } linked
            ? RelayGridTelemetry.Source.StartActivity(name, kind, parentContext: default, links: [new ActivityLink(linked)])
            : RelayGridTelemetry.Source.StartActivity(name, kind);
}
