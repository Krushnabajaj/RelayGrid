using StackExchange.Redis;

namespace RelayGrid.Gateway.Redis;

/// <summary>Configuration section <c>Redis</c>.</summary>
public sealed class RedisOptions
{
    public const string Section = "Redis";

    /// <summary>StackExchange.Redis configuration string, e.g. <c>127.0.0.1:6379</c> (an IP, not "localhost": on Windows a refused ::1 attempt costs about 2 s). The password falls back to <c>REDIS_PASSWORD</c>.</summary>
    public string Connection { get; set; } = "127.0.0.1:6379";

    public string Password { get; set; } = string.Empty;

    /// <summary>Per-command timeout. Rate limiting is on the hot path, so this is short; on timeout the fallback decides.</summary>
    public TimeSpan CommandTimeout { get; set; } = TimeSpan.FromMilliseconds(500);

    public TimeSpan ConnectTimeout { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>After a Redis failure, how long to use the in-process fallback before trying Redis again.</summary>
    public TimeSpan RetryAfterFailure { get; set; } = TimeSpan.FromSeconds(5);
}

/// <summary>
/// One shared multiplexer, connected lazily and never fatally: if Redis is down the Gateway still starts, uses its
/// in-process fallbacks, and StackExchange.Redis keeps reconnecting in the background. Commands fail fast while
/// disconnected (no backlog), so a Redis outage costs no request latency.
/// </summary>
public sealed class RedisConnection : IAsyncDisposable
{
    private readonly Lazy<Task<ConnectionMultiplexer>> _multiplexer;

    public RedisConnection(RedisOptions options, ILogger<RedisConnection> logger)
    {
        var config = ConfigurationOptions.Parse(options.Connection);
        if (string.IsNullOrEmpty(config.Password) && options.Password is { Length: > 0 } password)
        {
            config.Password = password;
        }

        config.AbortOnConnectFail = false;
        config.BacklogPolicy = BacklogPolicy.FailFast;
        config.ConnectTimeout = (int)options.ConnectTimeout.TotalMilliseconds;
        config.AsyncTimeout = (int)options.CommandTimeout.TotalMilliseconds;
        config.SyncTimeout = (int)options.CommandTimeout.TotalMilliseconds;
        config.ClientName = "relaygrid-gateway";
        _multiplexer = new Lazy<Task<ConnectionMultiplexer>>(async () =>
        {
            var multiplexer = await ConnectionMultiplexer.ConnectAsync(config);
            multiplexer.ConnectionFailed += (_, e) => logger.LogWarning("Redis connection lost ({FailureType}); rate limits fall back to in-process buckets", e.FailureType);
            multiplexer.ConnectionRestored += (_, _) =>
            {
                logger.LogInformation("Redis connection restored");
                Restored?.Invoke();
            };
            if (!multiplexer.IsConnected)
            {
                logger.LogWarning("Redis is not reachable at start-up; using in-process fallbacks until it is");
            }

            return multiplexer;
        });
    }

    /// <summary>Raised when the connection comes back (pub/sub messages may have been missed meanwhile).</summary>
    public event Action? Restored;

    public async Task<IConnectionMultiplexer> GetAsync() => await _multiplexer.Value;

    /// <summary>The database when connected right now; null otherwise (callers then use their fallback).</summary>
    public async Task<IDatabase?> TryGetDatabaseAsync()
    {
        var multiplexer = await _multiplexer.Value;
        return multiplexer.IsConnected ? multiplexer.GetDatabase() : null;
    }

    public async ValueTask DisposeAsync()
    {
        if (_multiplexer.IsValueCreated)
        {
            await (await _multiplexer.Value).DisposeAsync();
        }
    }
}
