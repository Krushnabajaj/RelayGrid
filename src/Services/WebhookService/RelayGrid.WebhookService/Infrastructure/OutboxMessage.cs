using System.Text.Json;

namespace RelayGrid.WebhookService.Infrastructure;

/// <summary>
/// A message waiting to be published to RabbitMQ (transactional outbox, ADR-0005). It is written in the same
/// transaction as the business change, so a message exists if and only if the change committed. The relay that
/// publishes it is RG-012.
/// </summary>
public sealed class OutboxMessage
{
    private OutboxMessage()
    {
    }

    public Guid Id { get; private set; }

    public string MessageType { get; private set; } = string.Empty;

    public string Payload { get; private set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? PublishedAt { get; private set; }

    public int PublishAttempts { get; private set; }

    public static OutboxMessage Create<T>(T message, DateTimeOffset now)
        where T : IIntegrationMessage => new()
        {
            Id = message.MessageId,
            MessageType = message.MessageType,
            Payload = JsonSerializer.Serialize(message, IntegrationMessages.JsonOptions),
            CreatedAt = now,
        };
}
