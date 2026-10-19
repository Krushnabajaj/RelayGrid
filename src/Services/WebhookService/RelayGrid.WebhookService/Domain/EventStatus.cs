namespace RelayGrid.WebhookService.Domain;

/// <summary>An event's status, derived from its deliveries rather than stored (ARCHITECTURE.md §8.1).</summary>
public enum EventStatus
{
    NoSubscribers,
    InProgress,
    Delivered,
    PartiallyFailed,
    Failed,
    Cancelled,
}

public static class EventStatuses
{
    public static EventStatus Derive(IReadOnlyCollection<DeliveryState> deliveries)
    {
        ArgumentNullException.ThrowIfNull(deliveries);
        if (deliveries.Count == 0)
        {
            return EventStatus.NoSubscribers;
        }

        if (deliveries.Any(s => !DeliveryStates.IsTerminal(s)))
        {
            return EventStatus.InProgress;
        }

        var succeeded = deliveries.Count(s => s == DeliveryState.Succeeded);
        var failed = deliveries.Count(s => s is DeliveryState.Failed or DeliveryState.DeadLettered);
        return (succeeded, failed) switch
        {
            (0, 0) => EventStatus.Cancelled,
            (_, 0) => EventStatus.Delivered,
            (0, _) => EventStatus.Failed,
            _ => EventStatus.PartiallyFailed,
        };
    }

    public static string ToName(EventStatus status) => status switch
    {
        EventStatus.NoSubscribers => "no_subscribers",
        EventStatus.InProgress => "in_progress",
        EventStatus.Delivered => "delivered",
        EventStatus.PartiallyFailed => "partially_failed",
        EventStatus.Failed => "failed",
        EventStatus.Cancelled => "cancelled",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, null),
    };
}
