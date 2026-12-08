using RelayGrid.Policy.Domain;
using RelayGrid.Policy.Services;
using StackExchange.Redis;

namespace RelayGrid.Gateway.Redis;

/// <summary>Broadcasts "drop your cached copy of this key" to every Gateway instance over Redis pub/sub.</summary>
public sealed class RedisKeyRevocationBus(RedisConnection redis) : IKeyRevocationBus
{
    public static readonly RedisChannel Channel = RedisChannel.Literal("relaygrid:api-keys:invalidate");

    public async Task PublishAsync(string prefix, CancellationToken ct)
    {
        var multiplexer = await redis.GetAsync();
        await multiplexer.GetSubscriber().PublishAsync(Channel, prefix);
    }
}

/// <summary>
/// Listens for invalidations from other instances. If Redis is down at start-up it keeps trying; after a reconnect it
/// flushes the whole key cache, because invalidations sent meanwhile were lost.
/// </summary>
public sealed class KeyRevocationSubscriber(RedisConnection redis, ApiKeyAuthenticator authenticator, ILogger<KeyRevocationSubscriber> logger) : BackgroundService
{
    public static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        redis.Restored += authenticator.InvalidateAll;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var multiplexer = await redis.GetAsync();
                await multiplexer.GetSubscriber().SubscribeAsync(RedisKeyRevocationBus.Channel, (_, message) =>
                {
                    if (ApiKeyFormat.IsValidPrefix(message))
                    {
                        authenticator.Invalidate(message!);
                    }
                });
                logger.LogInformation("Subscribed to API key invalidations");
                return; // StackExchange.Redis re-establishes the subscription after reconnects.
            }
            catch (Exception e) when (RedisFailures.IsTransient(e))
            {
                logger.LogWarning("Could not subscribe to API key invalidations ({Error}); retrying in {Delay}. Cached keys expire within the cache TTL meanwhile", e.Message, RetryDelay);
                await Task.Delay(RetryDelay, stoppingToken);
            }
        }
    }
}
