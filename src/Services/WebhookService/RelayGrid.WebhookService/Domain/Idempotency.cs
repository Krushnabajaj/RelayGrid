using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RelayGrid.WebhookService.Domain;

/// <summary>
/// Idempotency for <c>POST /v1/events</c> (ARCHITECTURE.md §9.4). A key is reserved for as long as the event it
/// created is retained. Retrying with the same key and the same request returns the original result; reusing the
/// key for a different request is a conflict.
/// </summary>
public static class Idempotency
{
    public const string HeaderName = "Idempotency-Key";
    public const string ReplayedHeaderName = "Idempotent-Replayed";
    public const int MaxKeyLength = 255;

    /// <summary>Keys are 1–255 visible ASCII characters (for example a UUID or "order-7731-paid").</summary>
    public static bool IsValidKey(string key) =>
        key.Length is > 0 and <= MaxKeyLength && key.All(c => c is >= '!' and <= '~');

    /// <summary>
    /// Fingerprint of what the client asked for. The payload is re-serialised compactly first, so whitespace
    /// differences don't count as a different request; key order and values do.
    /// </summary>
    public static byte[] RequestHash(string eventType, JsonElement payload, DateTimeOffset? occurredAt)
    {
        var canonical = new StringBuilder()
            .Append(eventType).Append('\n')
            .Append(JsonSerializer.Serialize(payload)).Append('\n')
            .Append(occurredAt?.UtcTicks.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "-");
        return SHA256.HashData(Encoding.UTF8.GetBytes(canonical.ToString()));
    }
}
