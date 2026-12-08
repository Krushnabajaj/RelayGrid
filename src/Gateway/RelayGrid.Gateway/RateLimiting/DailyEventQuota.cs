using System.Collections.Concurrent;
using System.Globalization;
using RelayGrid.Gateway.Redis;
using StackExchange.Redis;

namespace RelayGrid.Gateway.RateLimiting;

/// <summary>Usage of a tenant's daily event quota after a reservation.</summary>
public sealed record QuotaDecision(bool Allowed, long Used, int Limit, int SecondsUntilReset, bool Degraded)
{
    public long Remaining => Math.Max(0, Limit - Used);
}

/// <summary>
/// Daily event quota for <c>POST /v1/events</c> (ADR-0007): a Redis counter per tenant per UTC day
/// (<c>rg:quota:{tenant}:yyyyMMdd</c>, kept 48 h). A request reserves one unit before it is forwarded; if the event
/// is not accepted (non-2xx) the unit is released, so the quota counts accepted events. Falls back to an in-process
/// counter when Redis is unavailable (per instance, like the rate-limit fallback).
/// </summary>
public sealed class DailyEventQuota(RedisConnection redis, RedisFailureGate gate, TimeProvider clock, GatewayMetrics metrics)
{
    private const string Reserve = """
        local used = redis.call('INCR', KEYS[1])
        if used == 1 then redis.call('EXPIRE', KEYS[1], 172800) end
        if used > tonumber(ARGV[1]) then
          redis.call('DECR', KEYS[1])
          return { 0, used - 1 }
        end
        return { 1, used }
        """;

    private readonly ConcurrentDictionary<string, long> _local = new(StringComparer.Ordinal);

    public async Task<QuotaDecision> TryReserveAsync(Guid tenantId, int limit)
    {
        var now = clock.GetUtcNow();
        var key = Key(tenantId, now);
        var reset = SecondsUntilMidnight(now);
        if (gate.ShouldTryRedis() && await redis.TryGetDatabaseAsync() is { } db)
        {
            try
            {
                var raw = (RedisResult[])(await db.ScriptEvaluateAsync(Reserve, [key], [limit]))!;
                gate.Succeeded();
                return new QuotaDecision((long)raw[0] == 1, (long)raw[1], limit, reset, Degraded: false);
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

        metrics.Degraded("quota");
        var used = _local.AddOrUpdate(key, 1, (_, v) => v + 1);
        if (used > limit)
        {
            _local.AddOrUpdate(key, 0, (_, v) => v - 1);
            return new QuotaDecision(false, used - 1, limit, reset, Degraded: true);
        }

        return new QuotaDecision(true, used, limit, reset, Degraded: true);
    }

    /// <summary>Gives back a reservation for an event that was not accepted.</summary>
    public async Task ReleaseAsync(Guid tenantId, bool degraded)
    {
        var key = Key(tenantId, clock.GetUtcNow());
        if (degraded)
        {
            _local.AddOrUpdate(key, 0, (_, v) => Math.Max(0, v - 1));
            return;
        }

        try
        {
            if (await redis.TryGetDatabaseAsync() is { } db)
            {
                await db.StringDecrementAsync(key);
            }
        }
        catch (Exception e) when (RedisFailures.IsTransient(e))
        {
            gate.Failed(e); // The unit stays used: errs on the side of limiting.
        }
    }

    internal static string Key(Guid tenantId, DateTimeOffset now) =>
        $"rg:quota:{{{tenantId}}}:{now.UtcDateTime.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}";

    internal static int SecondsUntilMidnight(DateTimeOffset now)
    {
        var utc = now.UtcDateTime;
        return (int)Math.Ceiling((utc.Date.AddDays(1) - utc).TotalSeconds);
    }
}
