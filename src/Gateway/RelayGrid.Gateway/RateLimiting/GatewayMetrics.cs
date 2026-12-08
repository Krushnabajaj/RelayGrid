using System.Diagnostics.Metrics;

namespace RelayGrid.Gateway.RateLimiting;

/// <summary>Gateway metrics (ARCHITECTURE §11). Exported once the OpenTelemetry setup lands (M4); visible to dotnet-counters today.</summary>
public sealed class GatewayMetrics : IDisposable
{
    public const string MeterName = "RelayGrid.Gateway";

    private readonly Meter _meter = new(MeterName);
    private readonly Counter<long> _rejected;
    private readonly Counter<long> _degraded;

    public GatewayMetrics()
    {
        _rejected = _meter.CreateCounter<long>("relaygrid.ratelimit.rejected", description: "Requests refused with 429, by policy.");
        _degraded = _meter.CreateCounter<long>("relaygrid.ratelimit.degraded", description: "Rate-limit or quota decisions made in-process because Redis was unavailable.");
    }

    public void Rejected(string policy) => _rejected.Add(1, new KeyValuePair<string, object?>("policy", policy));

    public void Degraded(string operation) => _degraded.Add(1, new KeyValuePair<string, object?>("operation", operation));

    public void Dispose() => _meter.Dispose();
}
