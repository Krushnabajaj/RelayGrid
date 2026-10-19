using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using RelayGrid.Contracts;

namespace RelayGrid.JobProcessingService.Domain;

/// <summary>What the worker should do with the job after an execution.</summary>
public enum AttemptDisposition
{
    /// <summary>Receiver answered 2xx.</summary>
    Success,

    /// <summary>Temporary failure (5xx, 408/425/429, timeout, network): retry with backoff.</summary>
    Retryable,

    /// <summary>Permanent failure (most 4xx, 3xx, disabled endpoint): stop; the user can fix and replay.</summary>
    NonRetryable,

    /// <summary>Destination blocked by the SSRF guard: stop and record a security event.</summary>
    Blocked,

    /// <summary>The worker didn't learn the outcome (shutdown or lost lease); the receiver may or may not have it.</summary>
    Unknown,

    /// <summary>We couldn't even start (Webhook Service unreachable): try again soon; doesn't count as a delivery attempt.</summary>
    Deferred,

    /// <summary>The delivery is finished or was replayed/cancelled meanwhile: drop the job quietly.</summary>
    Abandon,
}

public sealed record AttemptResult(
    AttemptDisposition Disposition,
    int? StatusCode,
    string? ErrorKind,
    string? ErrorMessage,
    string? ResponseSnippet,
    TimeSpan Duration,
    TimeSpan? RetryAfter = null)
{
    public string Outcome => Disposition switch
    {
        AttemptDisposition.Success => AttemptOutcomes.Success,
        AttemptDisposition.Retryable => AttemptOutcomes.Retryable,
        AttemptDisposition.NonRetryable => AttemptOutcomes.NonRetryable,
        AttemptDisposition.Blocked => AttemptOutcomes.Blocked,
        AttemptDisposition.Unknown => AttemptOutcomes.Unknown,
        _ => AttemptOutcomes.Skipped,
    };

    public static AttemptResult Deferred(string kind, string message) => new(AttemptDisposition.Deferred, null, kind, message, null, TimeSpan.Zero);

    public static AttemptResult Abandon(string kind) => new(AttemptDisposition.Abandon, null, kind, null, null, TimeSpan.Zero);

    /// <summary>Classifies an HTTP status the receiver returned (ARCHITECTURE.md §9.1).</summary>
    public static AttemptResult FromStatus(HttpStatusCode status, RetryConditionHeaderValue? retryAfter, DateTimeOffset now, string? snippet, TimeSpan duration)
    {
        var code = (int)status;
        if (code is >= 200 and < 300)
        {
            return new AttemptResult(AttemptDisposition.Success, code, null, null, snippet, duration);
        }

        var message = $"HTTP {code} {ReasonPhrase(status)}".TrimEnd();
        if (code is 408 or 425 or 429 or >= 500)
        {
            return new AttemptResult(AttemptDisposition.Retryable, code, "http_status", message, snippet, duration, ParseRetryAfter(retryAfter, now));
        }

        if (code is >= 300 and < 400)
        {
            return new AttemptResult(AttemptDisposition.NonRetryable, code, "redirect", $"{message}: RelayGrid does not follow redirects; register the final URL.", snippet, duration);
        }

        return new AttemptResult(AttemptDisposition.NonRetryable, code, "http_status", message, snippet, duration);
    }

    internal static TimeSpan? ParseRetryAfter(RetryConditionHeaderValue? header, DateTimeOffset now) => header switch
    {
        { Delta: { } delta } => delta,
        { Date: { } date } when date > now => date - now,
        _ => null,
    };

    private static string ReasonPhrase(HttpStatusCode status) =>
        Enum.IsDefined(status) ? string.Concat(status.ToString().Select((c, i) => i > 0 && char.IsUpper(c) ? " " + c : c.ToString(CultureInfo.InvariantCulture))) : string.Empty;
}
