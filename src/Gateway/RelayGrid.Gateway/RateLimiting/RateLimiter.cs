using RelayGrid.Gateway.Redis;
using StackExchange.Redis;

namespace RelayGrid.Gateway.RateLimiting;

/// <summary>
/// Decides rate limits in Redis when it is reachable and falls back to <see cref="InProcessTokenBuckets"/> when it is
/// not (ADR-0007). After a failure Redis is skipped for <see cref="RedisOptions.RetryAfterFailure"/> so an outage adds
/// no per-request latency; every fallback decision is logged once per outage and counted as <c>degraded</c>.
/// </summary>
public sealed class RateLimiter(
    RedisConnection redis,
    InProcessTokenBuckets fallback,
    RedisFailureGate gate,
    GatewayMetrics metrics)
{
    public async Task<RateLimitDecision> AcquireAsync(IReadOnlyList<BucketSpec> specs)
    {
        if (gate.ShouldTryRedis() && await redis.TryGetDatabaseAsync() is { } db)
        {
            try
            {
                var decision = await RedisTokenBuckets.AcquireAsync(db, specs);
                gate.Succeeded();
                return decision;
            }
            catch (Exception e) when (RedisFailures.IsTransient(e))
            {
                gate.Failed(e);
            }
        }
        else
        {
            gate.Unavailable();
        }

        metrics.Degraded("rate_limit");
        return fallback.Acquire(specs);
    }
}

/// <summary>Shared "is Redis worth trying right now?" state for the rate limiter and the quota counter.</summary>
public sealed class RedisFailureGate(RedisOptions options, TimeProvider clock, ILogger<RedisFailureGate> logger)
{
    private long _retryAtTicks;
    private int _degraded;

    /// <summary>True while decisions are being made without Redis (exposed by the health check and logs).</summary>
    public bool IsDegraded => Volatile.Read(ref _degraded) == 1;

    public bool ShouldTryRedis() => clock.GetUtcNow().UtcTicks >= Interlocked.Read(ref _retryAtTicks);

    public void Succeeded()
    {
        if (Interlocked.Exchange(ref _degraded, 0) == 1)
        {
            logger.LogInformation("Redis is back; rate limits and quotas are shared across Gateway instances again");
        }
    }

    public void Failed(Exception e)
    {
        Interlocked.Exchange(ref _retryAtTicks, (clock.GetUtcNow() + options.RetryAfterFailure).UtcTicks);
        if (Interlocked.Exchange(ref _degraded, 1) == 0)
        {
            logger.LogWarning(e, "Redis failed; rate limits and quotas are DEGRADED to per-instance in-process counters (effective limit = limit x instances)");
        }
    }

    public void Unavailable()
    {
        if (Interlocked.Exchange(ref _degraded, 1) == 0)
        {
            logger.LogWarning("Redis is not connected; rate limits and quotas are DEGRADED to per-instance in-process counters (effective limit = limit x instances)");
        }
    }
}
