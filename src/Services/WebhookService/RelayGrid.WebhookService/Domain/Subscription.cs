namespace RelayGrid.WebhookService.Domain;

/// <summary>Routes events of one type (or <c>*</c>) to an endpoint.</summary>
public sealed class Subscription
{
    public const int MaxPerEndpoint = 100;

    private Subscription()
    {
    }

    public Guid Id { get; private set; }

    public Guid TenantId { get; private set; }

    public Guid EndpointId { get; private set; }

    public string EventType { get; private set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; private set; }

    public static Subscription Create(WebhookEndpoint endpoint, string eventType, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        if (!EventTypeName.IsValid(eventType))
        {
            throw new ArgumentException($"'{eventType}' is not a valid event type name.", nameof(eventType));
        }

        now = DbTime.Truncate(now);
        return new Subscription
        {
            Id = Guid.CreateVersion7(now),
            TenantId = endpoint.TenantId,
            EndpointId = endpoint.Id,
            EventType = eventType,
            CreatedAt = now,
        };
    }
}
