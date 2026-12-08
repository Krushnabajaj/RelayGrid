using Microsoft.Extensions.Diagnostics.HealthChecks;
using StackExchange.Redis;

namespace RelayGrid.Gateway.Redis;

/// <summary>
/// Reported as Degraded, never Unhealthy (SERVICE_CATALOG): without Redis the Gateway still serves traffic with
/// per-instance rate limits, so taking it out of rotation would turn a partial failure into a total one.
/// </summary>
internal sealed class RedisHealthCheck(RedisConnection redis) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            var multiplexer = await redis.GetAsync();
            if (multiplexer.IsConnected)
            {
                await multiplexer.GetDatabase().PingAsync();
                return HealthCheckResult.Healthy("Connected to Redis; rate limits are shared across instances.");
            }
        }
        catch (Exception e) when (RedisFailures.IsTransient(e))
        {
            return new HealthCheckResult(context.Registration.FailureStatus, "Redis is not answering; rate limits and quotas are per-instance (degraded).", e);
        }

        return new HealthCheckResult(context.Registration.FailureStatus, "Not connected to Redis; rate limits and quotas are per-instance (degraded).");
    }
}
