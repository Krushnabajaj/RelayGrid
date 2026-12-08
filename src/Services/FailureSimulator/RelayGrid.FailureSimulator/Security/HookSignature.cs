using System.Globalization;
using RelayGrid.Outbound;

namespace RelayGrid.FailureSimulator.Security;

/// <summary>Why a signature check failed (or <see cref="Valid"/>).</summary>
public enum SignatureCheck
{
    Valid,
    MissingHeaders,
    InvalidTimestamp,
    TimestampTooOld,
    TimestampTooNew,
    NoMatchingSignature,
}

/// <summary>
/// Receiver-side signature check for the hook endpoint (SECURITY.md §4). The cryptography is the shared
/// <see cref="StandardWebhooks"/> from RelayGrid.Outbound, the same code the Job Service signs with. This wrapper only
/// works out <em>why</em> a request fails, so the 401 can say "stale timestamp" rather than just "invalid".
/// </summary>
public static class HookSignature
{
    public static SignatureCheck Check(string secret, string? webhookId, string? timestamp, string? signatureHeader, ReadOnlySpan<byte> body, DateTimeOffset now)
    {
        if (string.IsNullOrEmpty(webhookId) || string.IsNullOrEmpty(timestamp) || string.IsNullOrWhiteSpace(signatureHeader))
        {
            return SignatureCheck.MissingHeaders;
        }

        if (!long.TryParse(timestamp, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
            || seconds > DateTimeOffset.MaxValue.ToUnixTimeSeconds())
        {
            return SignatureCheck.InvalidTimestamp;
        }

        // StandardWebhooks.Verify applies the same tolerance; checking it here only names the reason.
        var offset = seconds - now.ToUnixTimeSeconds();
        if (offset < -StandardWebhooks.DefaultTolerance.TotalSeconds)
        {
            return SignatureCheck.TimestampTooOld;
        }

        if (offset > StandardWebhooks.DefaultTolerance.TotalSeconds)
        {
            return SignatureCheck.TimestampTooNew;
        }

        return StandardWebhooks.Verify(secret, webhookId, timestamp, signatureHeader, body, now)
            ? SignatureCheck.Valid
            : SignatureCheck.NoMatchingSignature;
    }
}
