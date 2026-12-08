namespace RelayGrid.Policy.Services;

/// <summary>
/// Tells every Gateway instance to drop its cached copy of a key after it is revoked or rotated. The Gateway
/// implements it with Redis pub/sub; without one, each instance's cache TTL (≤ 30 s) bounds the delay.
/// </summary>
public interface IKeyRevocationBus
{
    Task PublishAsync(string prefix, CancellationToken ct);
}

/// <summary>Single-instance default: the local cache is already evicted by the caller, so there is nothing to send.</summary>
internal sealed class LocalOnlyRevocationBus : IKeyRevocationBus
{
    public Task PublishAsync(string prefix, CancellationToken ct) => Task.CompletedTask;
}
