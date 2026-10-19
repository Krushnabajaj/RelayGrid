namespace RelayGrid.WebhookService.Domain;

/// <summary>
/// One try at a delivery, as reported by the Job Service. Append-only history: superseded attempts (from a worker
/// that had lost its lease) and late, out-of-order results are kept here even though they don't change state.
/// </summary>
public sealed class DeliveryAttempt
{
    public const int MaxErrorLength = 1000;
    public const int MaxSnippetLength = 2048;

    private DeliveryAttempt()
    {
    }

    public Guid Id { get; private set; }

    public Guid TenantId { get; private set; }

    public Guid DeliveryId { get; private set; }

    public Guid JobId { get; private set; }

    public int ReplayGeneration { get; private set; }

    public int AttemptNumber { get; private set; }

    public string Outcome { get; private set; } = string.Empty;

    public int? StatusCode { get; private set; }

    public int DurationMs { get; private set; }

    public string? ErrorKind { get; private set; }

    public string? ErrorMessage { get; private set; }

    public string? ResponseSnippet { get; private set; }

    public DateTimeOffset StartedAt { get; private set; }

    public DateTimeOffset FinishedAt { get; private set; }

    public bool Superseded { get; private set; }

    public string? TraceId { get; private set; }

    public static DeliveryAttempt Record(
        Delivery delivery, Guid messageId, Guid jobId, int replayGeneration, int attemptNumber, string outcome, int? statusCode, int durationMs,
        string? errorKind, string? errorMessage, string? responseSnippet, DateTimeOffset startedAt, DateTimeOffset finishedAt, bool superseded, string? traceId)
    {
        ArgumentNullException.ThrowIfNull(delivery);
        return new DeliveryAttempt
        {
            Id = messageId, // one attempt per attempt-completed message: the message id is a natural, idempotent key
            TenantId = delivery.TenantId,
            DeliveryId = delivery.Id,
            JobId = jobId,
            ReplayGeneration = replayGeneration,
            AttemptNumber = attemptNumber,
            Outcome = outcome,
            StatusCode = statusCode,
            DurationMs = Math.Max(0, durationMs),
            ErrorKind = errorKind,
            ErrorMessage = Truncate(errorMessage, MaxErrorLength),
            ResponseSnippet = Truncate(responseSnippet, MaxSnippetLength),
            StartedAt = DbTime.Truncate(startedAt),
            FinishedAt = DbTime.Truncate(finishedAt),
            Superseded = superseded,
            TraceId = traceId,
        };
    }

    private static string? Truncate(string? value, int max) => value is { Length: > 0 } v && v.Length > max ? v[..max] : value;
}
