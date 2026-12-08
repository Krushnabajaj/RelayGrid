namespace RelayGrid.Gateway.RateLimiting;

/// <summary>
/// One bucket to charge: <paramref name="Name"/> is the policy name shown in the RateLimit headers, <paramref name="Key"/>
/// identifies whose bucket it is (tenant, API key, client address).
/// </summary>
public sealed record BucketSpec(string Name, string Key, double RatePerSecond, int Burst)
{
    /// <summary>Seconds for an empty bucket to refill completely: the "window" advertised in <c>RateLimit-Policy</c>.</summary>
    public int WindowSeconds => (int)Math.Max(1, Math.Ceiling(Burst / RatePerSecond));
}

/// <summary>Bucket contents after a decision.</summary>
public readonly record struct BucketState(double Tokens, long TimestampMicros);

/// <summary>The outcome for one bucket. <see cref="RetryAfterMicros"/> is 0 unless the request was refused by this bucket.</summary>
public readonly record struct BucketOutcome(BucketSpec Spec, bool Allowed, double Remaining, long RetryAfterMicros, long FullAfterMicros);

/// <summary>
/// Token-bucket arithmetic (ADR-0007), shared by the in-process fallback and mirrored line for line by the Redis Lua
/// script, so both paths make the same decisions. Times are microseconds; tokens are fractional.
/// <list type="bullet">
/// <item>A new bucket starts full (<c>burst</c> tokens).</item>
/// <item>Tokens refill continuously at <c>rate</c> per second, capped at <c>burst</c>.</item>
/// <item>A request costs <c>cost</c> tokens; if any bucket lacks them, nothing is charged (all-or-nothing).</item>
/// </list>
/// </summary>
public static class TokenBucket
{
    public const long MicrosPerSecond = 1_000_000;

    /// <summary>Refills <paramref name="state"/> up to <paramref name="nowMicros"/>. A missing state is a full bucket.</summary>
    public static double Refill(BucketState? state, long nowMicros, double ratePerSecond, int burst)
    {
        if (state is not { } s)
        {
            return burst;
        }

        var elapsed = Math.Max(0, nowMicros - s.TimestampMicros);
        return Math.Min(burst, s.Tokens + (elapsed * ratePerSecond / MicrosPerSecond));
    }

    /// <summary>
    /// Decides one request against several buckets at once. Returns the per-bucket outcomes and the new states to store
    /// (charged only when every bucket had enough tokens).
    /// </summary>
    public static (bool Allowed, BucketOutcome[] Outcomes, BucketState[] NewStates) Acquire(
        IReadOnlyList<BucketSpec> specs, IReadOnlyList<BucketState?> states, long nowMicros, double cost = 1)
    {
        var tokens = new double[specs.Count];
        var allowed = true;
        for (var i = 0; i < specs.Count; i++)
        {
            tokens[i] = Refill(states[i], nowMicros, specs[i].RatePerSecond, specs[i].Burst);
            allowed &= tokens[i] >= cost;
        }

        var outcomes = new BucketOutcome[specs.Count];
        var newStates = new BucketState[specs.Count];
        for (var i = 0; i < specs.Count; i++)
        {
            var spec = specs[i];
            var after = allowed ? tokens[i] - cost : tokens[i];
            var retry = tokens[i] >= cost ? 0 : (long)Math.Ceiling((cost - tokens[i]) * MicrosPerSecond / spec.RatePerSecond);
            var full = (long)Math.Ceiling((spec.Burst - after) * MicrosPerSecond / spec.RatePerSecond);
            outcomes[i] = new BucketOutcome(spec, tokens[i] >= cost, after, retry, full);
            newStates[i] = new BucketState(after, nowMicros);
        }

        return (allowed, outcomes, newStates);
    }
}
