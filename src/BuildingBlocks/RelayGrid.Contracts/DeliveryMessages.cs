namespace RelayGrid.Contracts;

/// <summary>Webhook Service → Job Service: create a job that delivers one delivery (generation) to its endpoint.</summary>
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

    /// <summary>Makes job creation idempotent: one job per delivery generation, however often this message arrives.</summary>
    public string DedupKey => $"delivery:{DeliveryId:N}:gen:{ReplayGeneration}";
}

/// <summary>Webhook Service → Job Service: the user cancelled a delivery; cancel its job if it hasn't finished.</summary>
public sealed record DeliveryCancelRequestedV1(
    Guid MessageId,
    DateTimeOffset OccurredAt,
    Guid TenantId,
    Guid DeliveryId,
    int ReplayGeneration) : IIntegrationMessage
{
    public const string Type = "delivery.cancel-requested";

    public string MessageType => Type;

    public int SchemaVersion => 1;
}

/// <summary>
/// Job Service → Webhook Service: the result of one delivery attempt, and the state the delivery should move to.
/// <para><see cref="Superseded"/> is true when the worker had lost its lease (fencing token mismatch): the HTTP
/// request may still have reached the receiver, so the attempt is recorded as history but must not change state.</para>
/// </summary>
public sealed record DeliveryAttemptCompletedV1(
    Guid MessageId,
    DateTimeOffset OccurredAt,
    Guid TenantId,
    Guid DeliveryId,
    Guid JobId,
    int ReplayGeneration,
    int AttemptNumber,
    string Outcome,
    int? StatusCode,
    int DurationMs,
    string? ErrorKind,
    string? ErrorMessage,
    string? ResponseSnippet,
    DateTimeOffset StartedAt,
    DateTimeOffset FinishedAt,
    string ResultingState,
    DateTimeOffset? NextAttemptAt,
    bool Superseded,
    string? TraceId) : IIntegrationMessage
{
    public const string Type = "delivery.attempt-completed";

    public string MessageType => Type;

    public int SchemaVersion => 1;
}

/// <summary>Attempt outcomes (ARCHITECTURE.md §9.1).</summary>
public static class AttemptOutcomes
{
    public const string Success = "success";
    public const string Retryable = "retryable";
    public const string NonRetryable = "non_retryable";
    public const string Unknown = "unknown";
    public const string Blocked = "blocked";
    public const string Skipped = "skipped";
}
