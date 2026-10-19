using System.Security.Cryptography;
using System.Text;

namespace RelayGrid.WebhookService.Domain;

/// <summary>
/// An immutable fact reported by the tenant. Nothing about an event changes after it is accepted; delivery
/// progress lives on its deliveries, and the event's status is derived from them (ARCHITECTURE.md §8.1).
/// </summary>
public sealed class WebhookEvent
{
    private WebhookEvent()
    {
    }

    public Guid Id { get; private set; }

    public Guid TenantId { get; private set; }

    public string EventType { get; private set; } = string.Empty;

    /// <summary>The payload text exactly as received (stored as PostgreSQL <c>json</c>, which preserves key order and spacing).</summary>
    public string Payload { get; private set; } = string.Empty;

    public int PayloadBytes { get; private set; }

    public byte[] PayloadSha256 { get; private set; } = [];

    public string? IdempotencyKey { get; private set; }

    /// <summary>Fingerprint of the accepted request, used to tell a retry from a different request reusing a key.</summary>
    public byte[]? RequestHash { get; private set; }

    public DateTimeOffset OccurredAt { get; private set; }

    public DateTimeOffset AcceptedAt { get; private set; }

    public bool IsSample { get; private set; }

    public static WebhookEvent Accept(
        Guid tenantId, string eventType, string payloadJson, DateTimeOffset? occurredAt, string? idempotencyKey, byte[]? requestHash, DateTimeOffset now)
    {
        if (tenantId == Guid.Empty)
        {
            throw new ArgumentException("A tenant is required.", nameof(tenantId));
        }

        if (!EventTypeName.IsValid(eventType) || eventType == EventTypeName.Wildcard)
        {
            throw new ArgumentException($"'{eventType}' is not a valid event type.", nameof(eventType));
        }

        ArgumentException.ThrowIfNullOrEmpty(payloadJson);
        now = DbTime.Truncate(now);
        var bytes = Encoding.UTF8.GetBytes(payloadJson);
        return new WebhookEvent
        {
            Id = Guid.CreateVersion7(now),
            TenantId = tenantId,
            EventType = eventType,
            Payload = payloadJson,
            PayloadBytes = bytes.Length,
            PayloadSha256 = SHA256.HashData(bytes),
            IdempotencyKey = idempotencyKey,
            RequestHash = requestHash,
            OccurredAt = occurredAt is { } o ? DbTime.Truncate(o) : now,
            AcceptedAt = now,
        };
    }
}
