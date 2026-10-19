using System.Diagnostics;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using RelayGrid.Contracts;
using RelayGrid.Messaging.Inbox;
using RelayGrid.Observability;

namespace RelayGrid.Messaging.Consuming;

/// <summary>Handles one message type inside the consumer's transaction. Changes are saved and committed by the caller.</summary>
public interface IMessageHandler<in TMessage>
    where TMessage : IIntegrationMessage
{
    Task HandleAsync(TMessage message, CancellationToken ct);
}

/// <param name="Concurrency">
/// Messages handled at once. 1 keeps queue order; raise it only for handlers that don't depend on order and are safe
/// to run concurrently (the inbox still makes each message count once).
/// </param>
public sealed record ConsumerOptions<TMessage>(string Queue, string ConsumerName, ushort Concurrency = 1);

/// <summary>
/// Consumes one queue. For each message, in a single database transaction: record it in the inbox (or skip it as a
/// duplicate), run the handler, save, commit. Only then is the message acknowledged.
/// <list type="bullet">
/// <item>Malformed message: rejected without requeue → dead-letter queue (poison message).</item>
/// <item>Handler failure: requeued; after <see cref="Topology.DeliveryLimit"/> deliveries the quorum queue dead-letters it.</item>
/// </list>
/// </summary>
public sealed class MessageConsumer<TContext, TMessage, THandler>(
    RabbitMqConnection connection,
    IServiceScopeFactory scopes,
    ConsumerOptions<TMessage> consumer,
    IOptions<RabbitMqOptions> rabbit,
    TimeProvider clock,
    ILogger<MessageConsumer<TContext, TMessage, THandler>> logger) : BackgroundService
    where TContext : DbContext
    where TMessage : class, IIntegrationMessage
    where THandler : IMessageHandler<TMessage>
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var failures = 0;
        while (!stoppingToken.IsCancellationRequested)
        {
            IChannel? channel = null;
            try
            {
                channel = await connection.CreateChannelAsync(publisherConfirms: false, consumer.Concurrency, stoppingToken);
                await channel.BasicQosAsync(0, Math.Max(rabbit.Value.Prefetch, consumer.Concurrency), global: false, stoppingToken);
                var basicConsumer = new AsyncEventingBasicConsumer(channel);
                basicConsumer.ReceivedAsync += (_, delivery) => OnReceivedAsync(channel, delivery, stoppingToken);
                await channel.BasicConsumeAsync(consumer.Queue, autoAck: false, consumerTag: $"{consumer.ConsumerName}-{Environment.MachineName}-{Guid.NewGuid():N}", basicConsumer, stoppingToken);
                logger.LogInformation("Consuming {Queue} as {Consumer}", consumer.Queue, consumer.ConsumerName);
                failures = 0;

                // Automatic recovery restores the consumer after network failures; only a closed channel ends this wait.
                while (channel.IsOpen && !stoppingToken.IsCancellationRequested)
                {
                    await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                failures++;
                var delay = TimeSpan.FromSeconds(Math.Min(Math.Pow(2, failures), 30));
                logger.LogWarning(ex, "Consumer for {Queue} unavailable (attempt {Failures}); retrying in {Delay}", consumer.Queue, failures, delay);
                await Task.Delay(delay, stoppingToken).ContinueWith(_ => { }, CancellationToken.None);
            }
            finally
            {
                if (channel is not null)
                {
                    await channel.DisposeAsync();
                }
            }
        }
    }

    private async Task OnReceivedAsync(IChannel channel, BasicDeliverEventArgs delivery, CancellationToken ct)
    {
        // A consumer span that continues the producer's trace; whatever the handler writes (jobs, outbox rows) inherits it.
        using var activity = TraceContext.StartFrom($"process {consumer.Queue}", ActivityKind.Consumer, ReadHeader(delivery.BasicProperties, "traceparent"));
        activity?.SetTag("messaging.system", "rabbitmq");
        activity?.SetTag("messaging.destination.name", consumer.Queue);
        activity?.SetTag("messaging.message.id", delivery.BasicProperties.MessageId);

        TMessage? message;
        try
        {
            message = JsonSerializer.Deserialize<TMessage>(delivery.Body.Span, MessageJson.Options);
        }
        catch (JsonException ex)
        {
            logger.LogError(ex, "Poison message {MessageId} on {Queue}: not valid {Type}; dead-lettering", delivery.BasicProperties.MessageId, consumer.Queue, typeof(TMessage).Name);
            Count("poison", activity);
            await channel.BasicNackAsync(delivery.DeliveryTag, multiple: false, requeue: false, ct);
            return;
        }

        if (message is null || message.MessageId == Guid.Empty)
        {
            logger.LogError("Poison message {MessageId} on {Queue}: empty or missing messageId; dead-lettering", delivery.BasicProperties.MessageId, consumer.Queue);
            Count("poison", activity);
            await channel.BasicNackAsync(delivery.DeliveryTag, multiple: false, requeue: false, ct);
            return;
        }

        try
        {
            var processed = await ProcessAsync(message, ct);
            await channel.BasicAckAsync(delivery.DeliveryTag, multiple: false, ct);
            Count(processed ? "processed" : "duplicate", activity);
            if (!processed)
            {
                logger.LogInformation("Duplicate message {MessageId} ({Type}) skipped by {Consumer}", message.MessageId, message.MessageType, consumer.ConsumerName);
            }
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            Count("failed", activity);
            activity?.SetStatus(ActivityStatusCode.Error, ex.Message);
            logger.LogWarning(ex, "Handling {MessageId} ({Type}) failed; requeueing (redelivered: {Redelivered})", message.MessageId, message.MessageType, delivery.Redelivered);
            await channel.BasicNackAsync(delivery.DeliveryTag, multiple: false, requeue: true, CancellationToken.None);
        }
    }

    private void Count(string result, Activity? activity)
    {
        activity?.SetTag("relaygrid.consume.result", result);
        RelayGridTelemetry.MessagesConsumed.Add(1, new("messaging.destination.name", consumer.Queue), new("result", result));
    }

    private static string? ReadHeader(IReadOnlyBasicProperties properties, string name) =>
        properties.Headers?.TryGetValue(name, out var value) == true
            ? value switch
            {
                byte[] bytes => System.Text.Encoding.UTF8.GetString(bytes),
                string text => text,
                _ => null,
            }
            : null;

    /// <returns>False when the message had already been processed (duplicate).</returns>
    internal async Task<bool> ProcessAsync(TMessage message, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TContext>();
        var handler = scope.ServiceProvider.GetRequiredService<THandler>();
        var inbox = db.Model.FindEntityType(typeof(InboxMessage))?.GetSchemaQualifiedTableName()
            ?? throw new InvalidOperationException($"{typeof(TContext).Name} does not map {nameof(InboxMessage)}; call modelBuilder.AddInbox().");

        await using var tx = await db.Database.BeginTransactionAsync(ct);
#pragma warning disable EF1002 // The table name comes from the EF model; values are parameters.
        var inserted = await db.Database.ExecuteSqlRawAsync(
            $"INSERT INTO {inbox} (consumer, message_id, processed_at) VALUES ({{0}}, {{1}}, {{2}}) ON CONFLICT DO NOTHING",
            [consumer.ConsumerName, message.MessageId, clock.GetUtcNow()],
            ct);
#pragma warning restore EF1002
        if (inserted == 0)
        {
            await tx.RollbackAsync(ct);
            return false;
        }

        await handler.HandleAsync(message, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        scope.ServiceProvider.GetRequiredService<AfterCommit>().Run();
        return true;
    }
}
