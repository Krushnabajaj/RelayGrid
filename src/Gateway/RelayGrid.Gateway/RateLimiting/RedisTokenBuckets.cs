using System.Globalization;
using StackExchange.Redis;

namespace RelayGrid.Gateway.RateLimiting;

/// <summary>
/// Token buckets in Redis, shared by every Gateway instance (ADR-0007). One atomic Lua script per request: it reads
/// Redis server TIME (so Gateway clocks don't matter), refills and checks every bucket, and charges all of them only
/// if all have a token, exactly like <see cref="TokenBucket.Acquire"/>. State per bucket is a hash {tokens, ts}
/// that expires once the bucket would be full again.
/// </summary>
public static class RedisTokenBuckets
{
    // KEYS[i]: bucket keys. ARGV: cost, then (rate, burst) per key. Returns the overall decision and the server time,
    // then per key: allowed (0/1), tokens left (string), µs until a token is available, µs until the bucket is full.
    // Numbers are formatted with string.format because Lua 5.1's tostring keeps only 14 significant digits, which
    // would corrupt microsecond timestamps.
    internal const string Script = """
        local cost = tonumber(ARGV[1])
        local t = redis.call('TIME')
        local now = tonumber(t[1]) * 1000000 + tonumber(t[2])
        local n = #KEYS
        local tokens = {}
        local all = 1
        for i = 1, n do
          local rate = tonumber(ARGV[2 * i])
          local burst = tonumber(ARGV[2 * i + 1])
          local s = redis.call('HMGET', KEYS[i], 'tokens', 'ts')
          local v = tonumber(s[1])
          local ts = tonumber(s[2])
          if v == nil or ts == nil then
            v = burst
          else
            local elapsed = now - ts
            if elapsed < 0 then elapsed = 0 end
            v = math.min(burst, v + elapsed * rate / 1000000)
          end
          tokens[i] = v
          if v < cost then all = 0 end
        end
        local result = { all, string.format('%.0f', now) }
        for i = 1, n do
          local rate = tonumber(ARGV[2 * i])
          local burst = tonumber(ARGV[2 * i + 1])
          local v = tokens[i]
          local after = v
          if all == 1 then after = v - cost end
          local retry = 0
          if v < cost then retry = math.ceil((cost - v) * 1000000 / rate) end
          local full = math.ceil((burst - after) * 1000000 / rate)
          redis.call('HSET', KEYS[i], 'tokens', string.format('%.17g', after), 'ts', string.format('%.0f', now))
          redis.call('PEXPIRE', KEYS[i], string.format('%.0f', math.ceil(full / 1000) + 1000))
          local ok = 0
          if v >= cost then ok = 1 end
          table.insert(result, ok)
          table.insert(result, string.format('%.17g', after))
          table.insert(result, retry)
          table.insert(result, full)
        end
        return result
        """;

    public const string KeyPrefix = "rg:rl:";

    public static async Task<RateLimitDecision> AcquireAsync(IDatabaseAsync db, IReadOnlyList<BucketSpec> specs, double cost = 1)
    {
        var keys = new RedisKey[specs.Count];
        var args = new RedisValue[1 + (2 * specs.Count)];
        args[0] = cost;
        for (var i = 0; i < specs.Count; i++)
        {
            keys[i] = KeyPrefix + specs[i].Key;
            args[1 + (2 * i)] = specs[i].RatePerSecond.ToString("R", CultureInfo.InvariantCulture);
            args[2 + (2 * i)] = specs[i].Burst;
        }

        var raw = (RedisResult[])(await db.ScriptEvaluateAsync(Script, keys, args))!;
        var allowed = (long)raw[0] == 1;
        var outcomes = new BucketOutcome[specs.Count];
        for (var i = 0; i < specs.Count; i++)
        {
            var o = 2 + (4 * i);
            outcomes[i] = new BucketOutcome(
                specs[i],
                (long)raw[o] == 1,
                double.Parse((string)raw[o + 1]!, CultureInfo.InvariantCulture),
                (long)raw[o + 2],
                (long)raw[o + 3]);
        }

        return new RateLimitDecision(allowed, outcomes, Degraded: false);
    }
}
