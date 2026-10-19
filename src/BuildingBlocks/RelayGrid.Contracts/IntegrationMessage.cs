using System.Text.Json;

namespace RelayGrid.Contracts;

/// <summary>
/// Every message between services carries these fields. Contracts are versioned by <see cref="SchemaVersion"/> and
/// only ever gain fields; a breaking change becomes a new message type (for example <c>…V2</c>).
/// </summary>
public interface IIntegrationMessage
{
    Guid MessageId { get; }

    string MessageType { get; }

    int SchemaVersion { get; }

    DateTimeOffset OccurredAt { get; }

    Guid TenantId { get; }
}

public static class MessageJson
{
    /// <summary>camelCase JSON, the same shape the public API uses.</summary>
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);
}

/// <summary>RabbitMQ topology names (one place, so producers and consumers can't drift apart).</summary>
public static class Topology
{
    /// <summary>Topic exchange; the routing key is the message type.</summary>
    public const string EventsExchange = "relaygrid.events";

    /// <summary>Fanout exchange that receives poison messages and messages that exceeded the delivery limit.</summary>
    public const string DeadLetterExchange = "relaygrid.dead-letter";

    public const string DeadLetterQueue = "relaygrid.dead-letter";

    public const string JobsDeliveryRequestedQueue = "jobs.delivery-requested";

    public const string JobsDeliveryCancelRequestedQueue = "jobs.delivery-cancel-requested";

    public const string WebhooksAttemptCompletedQueue = "webhooks.delivery-attempt-completed";

    /// <summary>A message that fails this many times is moved to the dead-letter queue instead of looping forever.</summary>
    public const int DeliveryLimit = 5;
}
