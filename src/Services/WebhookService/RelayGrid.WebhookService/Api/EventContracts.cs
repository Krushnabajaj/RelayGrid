using System.Text.Json;
using RelayGrid.WebhookService.Domain;

namespace RelayGrid.WebhookService.Api;

public sealed record CreateEventRequest(string? EventType, JsonElement? Payload, DateTimeOffset? OccurredAt);

/// <summary>Returned by <c>POST /v1/events</c>. 202 means stored and scheduled, not delivered.</summary>
public sealed record EventAcceptedResponse(string Id, string EventType, DateTimeOffset AcceptedAt, IReadOnlyList<AcceptedDelivery> Deliveries);

public sealed record AcceptedDelivery(string Id, string EndpointId);

public sealed record EventResponse(
    string Id,
    string EventType,
    string Status,
    JsonElement Payload,
    int PayloadBytes,
    string? IdempotencyKey,
    DateTimeOffset OccurredAt,
    DateTimeOffset AcceptedAt,
    bool IsSample,
    IReadOnlyList<DeliverySummary> Deliveries);

public sealed record EventListItem(string Id, string EventType, int PayloadBytes, DateTimeOffset OccurredAt, DateTimeOffset AcceptedAt, bool IsSample);

public sealed record DeliverySummary(
    string Id,
    string EndpointId,
    string State,
    int AttemptCount,
    int? LastStatusCode,
    DateTimeOffset CreatedAt,
    DateTimeOffset? CompletedAt)
{
    public static DeliverySummary From(Delivery d) => new(
        PrefixedId.Format(PrefixedId.Delivery, d.Id),
        PrefixedId.Format(PrefixedId.Endpoint, d.EndpointId),
        DeliveryStates.ToName(d.State),
        d.AttemptCount,
        d.LastStatusCode,
        d.CreatedAt,
        d.CompletedAt);
}
