namespace RelayGrid.Gateway.RateLimiting;

/// <summary>
/// The fallback used while Redis is unreachable: the same <see cref="TokenBucket"/> rules, held in this process only.
/// During an outage the effective limit is therefore <c>limit × gateway instances</c> (ADR-0007, documented trade-off).
/// </summary>
public sealed class InProcessTokenBuckets(TimeProvider clock)
{
    /// <summary>Above this many buckets, full (idle) ones are dropped: a full bucket is the same as a missing one.</summary>
    public const int TrimThreshold = 10_000;

    private readonly Dictionary<string, BucketState> _states = new(StringComparer.Ordinal);
    private readonly Lock _gate = new();

    public RateLimitDecision Acquire(IReadOnlyList<BucketSpec> specs)
    {
        var now = NowMicros();
        lock (_gate)
        {
            var current = new BucketState?[specs.Count];
            for (var i = 0; i < specs.Count; i++)
            {
                current[i] = _states.TryGetValue(specs[i].Key, out var s) ? s : null;
            }

            var (allowed, outcomes, newStates) = TokenBucket.Acquire(specs, current, now);
            for (var i = 0; i < specs.Count; i++)
            {
                _states[specs[i].Key] = newStates[i];
            }

            if (_states.Count > TrimThreshold)
            {
                Trim(now, specs);
            }

            return new RateLimitDecision(allowed, outcomes, Degraded: true);
        }
    }

    internal int Count
    {
        get
        {
            lock (_gate)
            {
                return _states.Count;
            }
        }
    }

    private long NowMicros() => (clock.GetUtcNow() - DateTimeOffset.UnixEpoch).Ticks / 10;

    private void Trim(long now, IReadOnlyList<BucketSpec> specs)
    {
        // Every configured bucket (the slowest is sandbox creation, 5 per hour) refills completely within an hour,
        // so a bucket idle that long is full, which is the same as absent.
        var cutoff = now - (3600 * TokenBucket.MicrosPerSecond);
        foreach (var (key, state) in _states.ToList())
        {
            if (state.TimestampMicros < cutoff && !specs.Any(s => s.Key == key))
            {
                _states.Remove(key);
            }
        }
    }
}
