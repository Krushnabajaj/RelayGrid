namespace RelayGrid.WebhookService.Domain;

/// <summary>The job of getting one event to one endpoint. State changes only through <see cref="TransitionTo"/>.</summary>
public sealed class Delivery
{
    private Delivery()
    {
    }

    public Guid Id { get; private set; }

    public Guid TenantId { get; private set; }

    public Guid EventId { get; private set; }

    public Guid EndpointId { get; private set; }

    public DeliveryState State { get; private set; }

    public int AttemptCount { get; private set; }

    /// <summary>Highest attempt number whose result has changed state; older, out-of-order results are history only.</summary>
    public int LastAppliedAttempt { get; private set; }

    /// <summary>Incremented on every replay so the Job Service treats the replay as a new job.</summary>
    public int ReplayGeneration { get; private set; }

    public DateTimeOffset? NextAttemptAt { get; private set; }

    public int? LastStatusCode { get; private set; }

    public string? LastError { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public DateTimeOffset? CompletedAt { get; private set; }

    public static Delivery Create(WebhookEvent evt, Guid endpointId, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(evt);
        now = DbTime.Truncate(now);
        return new Delivery
        {
            Id = Guid.CreateVersion7(now),
            TenantId = evt.TenantId,
            EventId = evt.Id,
            EndpointId = endpointId,
            State = DeliveryState.Pending,
            CreatedAt = now,
            UpdatedAt = now,
        };
    }

    /// <summary>
    /// Applies a reported attempt result if it is current: same replay generation, newer than anything applied so
    /// far, not superseded, and a legal transition (a cancelled delivery stays cancelled). Returns whether state changed;
    /// the caller records the attempt as history either way.
    /// </summary>
    public bool ApplyAttemptResult(
        int replayGeneration, int attemptNumber, bool superseded, DeliveryState resultingState, int? statusCode, string? error, DateTimeOffset? nextAttemptAt, DateTimeOffset now)
    {
        if (superseded || replayGeneration != ReplayGeneration || attemptNumber <= LastAppliedAttempt || !DeliveryStates.CanTransition(State, resultingState))
        {
            return false;
        }

        TransitionTo(resultingState, now);
        LastAppliedAttempt = attemptNumber;
        AttemptCount = Math.Max(AttemptCount, attemptNumber);
        LastStatusCode = statusCode;
        LastError = error is { Length: > 1000 } ? error[..1000] : error;
        NextAttemptAt = resultingState == DeliveryState.Retrying ? nextAttemptAt : null;
        return true;
    }

    /// <summary>Records that the stuck-delivery sweep re-requested this delivery (state is unchanged).</summary>
    public void MarkSwept(DateTimeOffset now)
    {
        if (State != DeliveryState.Pending)
        {
            throw new InvalidOperationException("Only pending deliveries are swept.");
        }

        UpdatedAt = DbTime.Truncate(now);
    }

    public void TransitionTo(DeliveryState next, DateTimeOffset now)
    {
        if (!DeliveryStates.CanTransition(State, next))
        {
            throw new InvalidDeliveryTransitionException(State, next);
        }

        now = DbTime.Truncate(now);
        if (next == DeliveryState.Pending)
        {
            // Replay: a fresh generation, attempts start again.
            ReplayGeneration++;
            AttemptCount = 0;
            LastAppliedAttempt = 0;
            NextAttemptAt = null;
            CompletedAt = null;
        }
        else if (DeliveryStates.IsTerminal(next))
        {
            CompletedAt = now;
            NextAttemptAt = null;
        }

        State = next;
        UpdatedAt = now;
    }
}
