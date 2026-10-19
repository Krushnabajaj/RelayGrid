using System.Text.Json;

namespace RelayGrid.WebhookService.Infrastructure;

/// <summary>
/// Integration message contracts published by the Webhook Service. Versioned by <see cref="IIntegrationMessage.SchemaVersion"/>;
/// fields are only ever added. These move to the shared RelayGrid.Contracts library when the Job Service consumes them (RG-013).
/// </summary>
public interface IIntegrationMessage
{
    Guid MessageId { get; }

    string MessageType { get; }

    int SchemaVersion { get; }

    DateTimeOffset OccurredAt { get; }

    Guid TenantId { get; }
}

public static class IntegrationMessages
{
    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
}

/// <summary>Asks the Job Service to create a delivery job. <c>DedupKey</c> makes job creation idempotent.</summary>
public sealed record DeliveryRequestedV1(
    Guid MessageId,
    DateTimeOffset OccurredAt,
    Guid TenantId,
    Guid DeliveryId,
    Guid EventId,
    Guid EndpointId,
    int ReplayGeneration,
    string RetryPolicy) : IIntegrationMessage
{
    public const string Type = "delivery.requested";

    public string MessageType => Type;

    public int SchemaVersion => 1;

    public string DedupKey => $"delivery:{DeliveryId:N}:gen:{ReplayGeneration}";
}
