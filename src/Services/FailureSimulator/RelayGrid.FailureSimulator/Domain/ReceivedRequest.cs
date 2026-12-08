namespace RelayGrid.FailureSimulator.Domain;

/// <summary>
/// Metadata about one request to <c>/hooks/{scenarioId}</c>. The body is never stored, only its size and whether its
/// signature verified (SERVICE_CATALOG.md: "record received requests, metadata only").
/// </summary>
public sealed class ReceivedRequest
{
    public const int MaxWebhookIdLength = 255;

    private ReceivedRequest()
    {
    }

    public Guid Id { get; private set; }

    public Guid ScenarioId { get; private set; }

    public Guid TenantId { get; private set; }

    /// <summary>The <c>webhook-id</c> header as sent (truncated to 255 characters), if any.</summary>
    public string? WebhookId { get; private set; }

    public DateTimeOffset ReceivedAt { get; private set; }

    /// <summary>true/false when the scenario verifies signatures; null when it doesn't.</summary>
    public bool? SignatureValid { get; private set; }

    /// <summary>1-based position among the scenario's counted requests; null for a request rejected with 401.</summary>
    public int? Sequence { get; private set; }

    /// <summary>The status sent, or null if the client disconnected first (or the request is still being held).</summary>
    public int? RespondedStatus { get; private set; }

    /// <summary>Time from arrival to the response (or to the client disconnecting); null while the request is held.</summary>
    public int? RespondedAfterMs { get; private set; }

    public int BodyBytes { get; private set; }

    /// <summary>A request turned away with 401 before the mode decision. It does not get a sequence number.</summary>
    public static ReceivedRequest Rejected(Scenario scenario, string? webhookId, int bodyBytes, DateTimeOffset receivedAt, int respondedAfterMs)
    {
        var request = New(scenario, webhookId, bodyBytes, receivedAt);
        request.SignatureValid = false;
        request.RespondedStatus = StatusCodes.Status401Unauthorized;
        request.RespondedAfterMs = respondedAfterMs;
        return request;
    }

    /// <summary>
    /// A counted request. Immediate answers are recorded complete; delayed ones are recorded as pending
    /// (<see cref="RespondedAfterMs"/> null) and finished with <see cref="Complete"/> or <see cref="Abandon"/>.
    /// </summary>
    public static ReceivedRequest Counted(Scenario scenario, string? webhookId, int bodyBytes, DateTimeOffset receivedAt, bool? signatureValid, int sequence, ResponsePlan plan, int elapsedMs)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(sequence, 1);
        var request = New(scenario, webhookId, bodyBytes, receivedAt);
        request.SignatureValid = signatureValid;
        request.Sequence = sequence;
        request.RespondedStatus = plan.Status;
        request.RespondedAfterMs = plan.Delay > TimeSpan.Zero ? null : elapsedMs;
        return request;
    }

    public bool IsPending => RespondedStatus is not null && RespondedAfterMs is null;

    public void Complete(int status, int elapsedMs)
    {
        RespondedStatus = status;
        RespondedAfterMs = elapsedMs;
    }

    /// <summary>The client went away before an answer was sent.</summary>
    public void Abandon(int elapsedMs)
    {
        RespondedStatus = null;
        RespondedAfterMs = elapsedMs;
    }

    private static ReceivedRequest New(Scenario scenario, string? webhookId, int bodyBytes, DateTimeOffset receivedAt)
    {
        ArgumentNullException.ThrowIfNull(scenario);
        receivedAt = DbTime.Truncate(receivedAt);
        return new ReceivedRequest
        {
            Id = Guid.CreateVersion7(receivedAt),
            ScenarioId = scenario.Id,
            TenantId = scenario.TenantId,
            WebhookId = webhookId is { Length: > MaxWebhookIdLength } ? webhookId[..MaxWebhookIdLength] : webhookId,
            ReceivedAt = receivedAt,
            BodyBytes = bodyBytes,
        };
    }
}
