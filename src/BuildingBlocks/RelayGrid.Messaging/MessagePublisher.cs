using System.Text;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using RelayGrid.Contracts;

namespace RelayGrid.Messaging;

/// <summary>Publishes an already-serialised message. Returns only after the broker confirmed it.</summary>
public interface IMessagePublisher
{
    Task PublishAsync(OutgoingMessage message, CancellationToken ct);
}

public sealed record OutgoingMessage(Guid MessageId, string MessageType, string Payload, DateTimeOffset CreatedAt, string? TraceParent = null);

/// <summary>
/// Publisher-confirm publishing (mandatory flag on, so an unroutable message is an error, not a silent drop).
/// A failed publish throws; the outbox row stays unpublished and is retried, which is what makes delivery at-least-once.
/// </summary>
public sealed class RabbitMqPublisher(RabbitMqConnection connection, IOptions<RabbitMqOptions> options) : IMessagePublisher, IAsyncDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private IChannel? _channel;

    public async Task PublishAsync(OutgoingMessage message, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(options.Value.PublishTimeout);
        await _gate.WaitAsync(timeout.Token);
        try
        {
            if (_channel is not { IsOpen: true })
            {
                if (_channel is not null)
                {
                    await _channel.DisposeAsync();
                }

                _channel = await connection.CreateChannelAsync(publisherConfirms: true, timeout.Token);
            }

            var headers = new Dictionary<string, object?> { ["schema-version"] = "1" };
            if (message.TraceParent is not null)
            {
                headers["traceparent"] = message.TraceParent;
            }

            var properties = new BasicProperties
            {
                MessageId = message.MessageId.ToString(),
                Type = message.MessageType,
                ContentType = "application/json",
                DeliveryMode = DeliveryModes.Persistent,
                Timestamp = new AmqpTimestamp(message.CreatedAt.ToUnixTimeSeconds()),
                Headers = headers,
            };
            await _channel.BasicPublishAsync(
                Topology.EventsExchange, message.MessageType, mandatory: true, properties, Encoding.UTF8.GetBytes(message.Payload), timeout.Token);
        }
        catch
        {
            // Drop the channel so the next publish starts clean (a nacked or timed-out channel may be unusable).
            if (_channel is not null)
            {
                await _channel.DisposeAsync();
                _channel = null;
            }

            throw;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_channel is not null)
        {
            await _channel.DisposeAsync();
        }

        _gate.Dispose();
    }
}
