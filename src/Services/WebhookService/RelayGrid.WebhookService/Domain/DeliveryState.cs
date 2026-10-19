namespace RelayGrid.WebhookService.Domain;

/// <summary>Delivery lifecycle (ARCHITECTURE.md §8.2).</summary>
public enum DeliveryState
{
    Pending,
    Retrying,
    Succeeded,
    Failed,
    DeadLettered,
    Cancelled,
}

public static class DeliveryStates
{
    // Allowed transitions. Anything not listed is rejected: there are no silent no-op transitions.
    private static readonly Dictionary<DeliveryState, DeliveryState[]> Allowed = new()
    {
        [DeliveryState.Pending] = [DeliveryState.Succeeded, DeliveryState.Retrying, DeliveryState.Failed, DeliveryState.DeadLettered, DeliveryState.Cancelled],
        [DeliveryState.Retrying] = [DeliveryState.Retrying, DeliveryState.Succeeded, DeliveryState.Failed, DeliveryState.DeadLettered, DeliveryState.Cancelled],
        [DeliveryState.Failed] = [DeliveryState.Pending],       // replay
        [DeliveryState.DeadLettered] = [DeliveryState.Pending], // replay
        [DeliveryState.Succeeded] = [],
        [DeliveryState.Cancelled] = [],
    };

    public static bool CanTransition(DeliveryState from, DeliveryState to) => Allowed[from].Contains(to);

    /// <summary>Terminal unless a user replays (Failed, DeadLettered) or forever (Succeeded, Cancelled).</summary>
    public static bool IsTerminal(DeliveryState state) => state is not (DeliveryState.Pending or DeliveryState.Retrying);

    public static string ToName(DeliveryState state) => state switch
    {
        DeliveryState.Pending => "pending",
        DeliveryState.Retrying => "retrying",
        DeliveryState.Succeeded => "succeeded",
        DeliveryState.Failed => "failed",
        DeliveryState.DeadLettered => "dead_lettered",
        DeliveryState.Cancelled => "cancelled",
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, null),
    };

    public static DeliveryState Parse(string name) => name switch
    {
        "pending" => DeliveryState.Pending,
        "retrying" => DeliveryState.Retrying,
        "succeeded" => DeliveryState.Succeeded,
        "failed" => DeliveryState.Failed,
        "dead_lettered" => DeliveryState.DeadLettered,
        "cancelled" => DeliveryState.Cancelled,
        _ => throw new FormatException($"Unknown delivery state '{name}'."),
    };
}

public sealed class InvalidDeliveryTransitionException(DeliveryState from, DeliveryState to)
    : InvalidOperationException($"A delivery cannot move from {DeliveryStates.ToName(from)} to {DeliveryStates.ToName(to)}.")
{
    public DeliveryState From { get; } = from;

    public DeliveryState To { get; } = to;
}
