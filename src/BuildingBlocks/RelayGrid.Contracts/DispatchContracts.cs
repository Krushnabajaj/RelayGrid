namespace RelayGrid.Contracts;

/// <summary>
/// Internal HTTP contract: what the Job Service needs to perform one delivery attempt, fetched fresh from the
/// Webhook Service right before sending (so a disabled endpoint or a rotated secret takes effect immediately).
/// Served at <c>GET /internal/v1/deliveries/{deliveryId}/dispatch?generation={n}</c>; never exposed publicly.
/// </summary>
public sealed record DeliveryDispatchSpecV1(
    Guid DeliveryId,
    Guid TenantId,
    int ReplayGeneration,
    Guid EventId,
    string EventType,
    DateTimeOffset OccurredAt,
    string Payload,
    Guid EndpointId,
    string Url,
    bool EndpointActive,
    int TimeoutMs,
    IReadOnlyList<string> SigningSecrets)
{
    public const string InternalTokenHeader = "X-RelayGrid-Internal-Token";

    public static string Path(Guid deliveryId, int generation) => $"/internal/v1/deliveries/{deliveryId}/dispatch?generation={generation}";
}

/// <summary>Why the Webhook Service declined to hand out a dispatch spec (HTTP 409 body).</summary>
public sealed record DispatchRefusedV1(string Reason, string? State);
