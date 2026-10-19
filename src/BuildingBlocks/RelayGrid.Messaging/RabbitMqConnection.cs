using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using RelayGrid.Contracts;

namespace RelayGrid.Messaging;

/// <summary>
/// One AMQP connection per process, created lazily so a service can start (and accept events) while the broker is
/// down. RabbitMQ.Client's automatic recovery restores channels and consumers after a network blip; a failed
/// initial connect is retried by whoever asks for a channel next.
/// </summary>
public sealed class RabbitMqConnection(IOptions<RabbitMqOptions> options, ILogger<RabbitMqConnection> logger) : IAsyncDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private IConnection? _connection;

    public bool IsOpen => _connection is { IsOpen: true };

    /// <summary>Connects if not yet connected (used by the health check, so "not connected yet" isn't reported as an outage).</summary>
    public async Task<bool> TryConnectAsync(TimeSpan timeout, CancellationToken ct)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeout);
            await GetConnectionAsync(cts.Token);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            return false;
        }
    }

    public Task<IChannel> CreateChannelAsync(bool publisherConfirms, CancellationToken ct) => CreateChannelAsync(publisherConfirms, 1, ct);

    /// <param name="consumerConcurrency">How many deliveries this channel's consumer may handle at once (1 = in order).</param>
    public async Task<IChannel> CreateChannelAsync(bool publisherConfirms, ushort consumerConcurrency, CancellationToken ct)
    {
        var connection = await GetConnectionAsync(ct);
        return await connection.CreateChannelAsync(
            new CreateChannelOptions(
                publisherConfirmationsEnabled: publisherConfirms,
                publisherConfirmationTrackingEnabled: publisherConfirms,
                consumerDispatchConcurrency: consumerConcurrency),
            ct);
    }

    private async Task<IConnection> GetConnectionAsync(CancellationToken ct)
    {
        if (_connection is { IsOpen: true } open)
        {
            return open;
        }

        await _gate.WaitAsync(ct);
        try
        {
            if (_connection is { IsOpen: true } existing)
            {
                return existing;
            }

            if (_connection is not null)
            {
                await _connection.DisposeAsync();
                _connection = null;
            }

            var o = options.Value;
            var factory = new ConnectionFactory
            {
                HostName = o.Host,
                Port = o.Port,
                UserName = o.Username,
                Password = o.Password,
                VirtualHost = o.VirtualHost,
                ClientProvidedName = o.ClientName,
                AutomaticRecoveryEnabled = true,
                TopologyRecoveryEnabled = true,
                NetworkRecoveryInterval = TimeSpan.FromSeconds(5),
                RequestedConnectionTimeout = TimeSpan.FromSeconds(5),
            };
            var connection = await factory.CreateConnectionAsync(ct);
            await DeclareTopologyAsync(connection, ct);
            logger.LogInformation("Connected to RabbitMQ at {Host}:{Port} as {Client}", o.Host, o.Port, o.ClientName);
            _connection = connection;
            return connection;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Idempotent declaration of the whole topology. Work queues are quorum queues with a delivery limit, so a
    /// message that keeps failing is dead-lettered instead of being redelivered forever.
    /// </summary>
    internal static async Task DeclareTopologyAsync(IConnection connection, CancellationToken ct)
    {
        await using var channel = await connection.CreateChannelAsync(cancellationToken: ct);
        await channel.ExchangeDeclareAsync(Topology.EventsExchange, ExchangeType.Topic, durable: true, autoDelete: false, cancellationToken: ct);
        await channel.ExchangeDeclareAsync(Topology.DeadLetterExchange, ExchangeType.Fanout, durable: true, autoDelete: false, cancellationToken: ct);
        await channel.QueueDeclareAsync(Topology.DeadLetterQueue, durable: true, exclusive: false, autoDelete: false,
            arguments: new Dictionary<string, object?> { ["x-queue-type"] = "quorum" }, cancellationToken: ct);
        await channel.QueueBindAsync(Topology.DeadLetterQueue, Topology.DeadLetterExchange, routingKey: string.Empty, cancellationToken: ct);

        (string Queue, string RoutingKey)[] workQueues =
        [
            (Topology.JobsDeliveryRequestedQueue, DeliveryRequestedV1.Type),
            (Topology.JobsDeliveryCancelRequestedQueue, DeliveryCancelRequestedV1.Type),
            (Topology.WebhooksAttemptCompletedQueue, DeliveryAttemptCompletedV1.Type),
        ];
        foreach (var (queue, routingKey) in workQueues)
        {
            await channel.QueueDeclareAsync(queue, durable: true, exclusive: false, autoDelete: false,
                arguments: new Dictionary<string, object?>
                {
                    ["x-queue-type"] = "quorum",
                    ["x-dead-letter-exchange"] = Topology.DeadLetterExchange,
                    ["x-delivery-limit"] = Topology.DeliveryLimit,
                },
                cancellationToken: ct);
            await channel.QueueBindAsync(queue, Topology.EventsExchange, routingKey, cancellationToken: ct);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_connection is not null)
        {
            await _connection.DisposeAsync();
        }

        _gate.Dispose();
    }
}
