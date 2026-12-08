using StackExchange.Redis;

namespace RelayGrid.Gateway.Redis;

/// <summary>
/// One answer to "did Redis just fail us?" for every Redis caller in the Gateway, so each falls back the same way.
/// Besides the driver's own exceptions and timeouts, a command can surface as a <see cref="TaskCanceledException"/>
/// (an <see cref="OperationCanceledException"/>) in the seconds around a reconnect: a sandbox request arriving right
/// after "Redis connection restored" produced a 500 instead of a fallback decision (2026-10-24). No Redis call here
/// takes the request's own cancellation token, so a cancellation can only come from the driver.
/// </summary>
internal static class RedisFailures
{
    public static bool IsTransient(Exception e) => e is RedisException or TimeoutException or OperationCanceledException;
}
