using System.Runtime.ExceptionServices;
using System.Text;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using RelayGrid.Contracts;

namespace RelayGrid.Messaging;

/// <summary>Publishes already-serialised messages. A message counts as published only after the broker confirmed it.</summary>
public interface IMessagePublisher
{
    Task PublishAsync(OutgoingMessage message, CancellationToken ct);

    /// <summary>
    /// Publishes <paramref name="messages"/> in order. Result <c>i</c> is <c>null</c> when message <c>i</c> was confirmed
    /// and the reason otherwise; a result shorter than the input means the remaining messages were not attempted.
    /// This default publishes one at a time and stops at the first failure.
    /// </summary>
    async Task<IReadOnlyList<Exception?>> PublishBatchAsync(IReadOnlyList<OutgoingMessage> messages, CancellationToken ct)
    {
        var results = new List<Exception?>(messages.Count);
        foreach (var message in messages)
        {
            try
            {
                await PublishAsync(message, ct);
                results.Add(null);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                results.Add(ex);
                break;
            }
        }

        return results;
    }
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
        var result = (await PublishBatchAsync([message], ct))[0];
        if (result is not null)
        {
            ExceptionDispatchInfo.Throw(result);
        }
    }

    /// <summary>
    /// Sends the whole batch before awaiting any confirm, so the broker confirms the messages together. Awaiting each
    /// confirm in turn costs a round trip plus a quorum-queue write per message, which capped the outbox at about
    /// 60 messages a second (docs/PERFORMANCE_RESULTS.md). The frames still leave in call order on one channel.
    /// </summary>
    public async Task<IReadOnlyList<Exception?>> PublishBatchAsync(IReadOnlyList<OutgoingMessage> messages, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(options.Value.PublishTimeout);
        await _gate.WaitAsync(timeout.Token);
        try
        {
            if (_channel is not { IsOpen: true })
            {
                await DropChannelAsync();
                _channel = await connection.CreateChannelAsync(publisherConfirms: true, timeout.Token);
            }

            var pending = new ValueTask[messages.Count];
            var results = new Exception?[messages.Count];
            for (var i = 0; i < messages.Count; i++)
            {
                try
                {
                    pending[i] = Send(_channel, messages[i], timeout.Token);
                }
                catch (Exception ex)
                {
                    results[i] = ex;
                }
            }

            for (var i = 0; i < messages.Count; i++)
            {
                if (results[i] is not null)
                {
                    continue;
                }

                try
                {
                    await pending[i];
                }
                catch (Exception ex)
                {
                    results[i] = ex;
                }
            }

            if (results.Any(r => r is not null))
            {
                // A nacked or timed-out channel may be unusable; the next publish starts clean.
                await DropChannelAsync();
            }

            return results;
        }
        catch
        {
            await DropChannelAsync();
            throw;
        }
        finally
        {
            _gate.Release();
        }
    }

    private static ValueTask Send(IChannel channel, OutgoingMessage message, CancellationToken ct)
    {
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
        return channel.BasicPublishAsync(Topology.EventsExchange, message.MessageType, mandatory: true, properties, Encoding.UTF8.GetBytes(message.Payload), ct);
    }

    private async Task DropChannelAsync()
    {
        if (_channel is not null)
        {
            await _channel.DisposeAsync();
            _channel = null;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await DropChannelAsync();
        _gate.Dispose();
    }
}
