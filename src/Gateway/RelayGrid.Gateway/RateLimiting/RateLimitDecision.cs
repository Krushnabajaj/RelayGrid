namespace RelayGrid.Gateway.RateLimiting;

/// <summary>A rate-limit decision across one or more buckets, plus whether it was made without Redis.</summary>
public sealed record RateLimitDecision(bool Allowed, IReadOnlyList<BucketOutcome> Outcomes, bool Degraded)
{
    /// <summary>Whole seconds the client should wait (Retry-After), at least 1 when refused.</summary>
    public int RetryAfterSeconds =>
        Allowed ? 0 : (int)Math.Max(1, Math.Ceiling(Outcomes.Max(o => o.RetryAfterMicros) / (double)TokenBucket.MicrosPerSecond));

    /// <summary>The bucket that refused the request (the one that needs the longest wait).</summary>
    public BucketOutcome? Limiting => Allowed ? null : Outcomes.MaxBy(o => o.RetryAfterMicros);
}
