namespace RelayGrid.JobProcessingService.Domain;

/// <summary>A retry schedule: exponential backoff with full jitter, capped (ARCHITECTURE.md §9.2).</summary>
public sealed record RetryPolicy(string Name, int MaxAttempts, TimeSpan BaseDelay, TimeSpan MaxDelay)
{
    public static readonly TimeSpan MinimumDelay = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Delay before the attempt after <paramref name="attemptNumber"/>: random(0, min(cap, base × 2^(n−1))), at least
    /// 1 s. Full jitter spreads retries from many deliveries that failed together (an endpoint outage), which is the
    /// main defence against retry storms. A Retry-After from the receiver raises the delay, but never above the cap.
    /// </summary>
    public TimeSpan NextDelay(int attemptNumber, TimeSpan? retryAfter, Random random)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(attemptNumber, 1);
        ArgumentNullException.ThrowIfNull(random);
        var exponent = Math.Min(attemptNumber - 1, 30); // avoid overflow; the cap applies long before this
        var ceiling = Math.Min(MaxDelay.TotalMilliseconds, BaseDelay.TotalMilliseconds * Math.Pow(2, exponent));
        var delay = TimeSpan.FromMilliseconds(random.NextDouble() * ceiling);
        if (delay < MinimumDelay)
        {
            delay = MinimumDelay;
        }

        if (retryAfter is { } hint && hint > delay)
        {
            delay = hint < MaxDelay ? hint : MaxDelay;
        }

        return delay;
    }
}

public static class RetryPolicies
{
    public const string StandardName = "standard";
    public const string DemoFastName = "demo-fast";

    /// <summary>8 attempts, 30 s base, 1 h cap: roughly 3–4 hours of retries for real endpoints.</summary>
    public static readonly RetryPolicy Standard = new(StandardName, 8, TimeSpan.FromSeconds(30), TimeSpan.FromHours(1));

    /// <summary>5 attempts, 1 s base, 10 s cap: a whole failure-and-recovery story in under 30 s, for demos.</summary>
    public static readonly RetryPolicy DemoFast = new(DemoFastName, 5, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(10));

    public static RetryPolicy Resolve(string? name) => name == DemoFastName ? DemoFast : Standard;
}
