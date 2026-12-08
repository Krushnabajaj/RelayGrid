using System.Globalization;
using System.Text;

namespace RelayGrid.Gateway.RateLimiting;

/// <summary>
/// <c>RateLimit-Policy</c> and <c>RateLimit</c> response headers as defined by
/// <b>draft-ietf-httpapi-ratelimit-headers-11</b> (2026-05-23): structured-field lists of named policies,
/// e.g. <c>RateLimit-Policy: "tenant";q=100;w=2</c> and <c>RateLimit: "tenant";r=42;t=1</c>.
/// Token-bucket mapping: <c>q</c> = burst (bucket capacity), <c>w</c> = seconds to refill an empty bucket,
/// <c>r</c> = whole tokens left, <c>t</c> = seconds until the bucket is full again. On 429, <c>Retry-After</c>
/// (which the draft says takes precedence) gives the wait for the next token.
/// </summary>
public static class RateLimitHeaders
{
    public const string Policy = "RateLimit-Policy";
    public const string Current = "RateLimit";

    public static void Apply(HttpResponse response, RateLimitDecision? buckets, QuotaDecision? quota, string quotaName = "daily-events")
    {
        var policy = new StringBuilder();
        var current = new StringBuilder();
        if (buckets is not null)
        {
            foreach (var o in buckets.Outcomes)
            {
                Append(policy, $"\"{o.Spec.Name}\";q={o.Spec.Burst};w={o.Spec.WindowSeconds}");
                var reset = (long)Math.Ceiling(o.FullAfterMicros / (double)TokenBucket.MicrosPerSecond);
                Append(current, $"\"{o.Spec.Name}\";r={(long)Math.Floor(o.Remaining)};t={reset}");
            }
        }

        if (quota is not null)
        {
            Append(policy, $"\"{quotaName}\";q={quota.Limit};w=86400");
            Append(current, $"\"{quotaName}\";r={quota.Remaining};t={quota.SecondsUntilReset}");
        }

        if (policy.Length > 0)
        {
            response.Headers[Policy] = policy.ToString();
            response.Headers[Current] = current.ToString();
        }
    }

    public static void ApplyRetryAfter(HttpResponse response, int seconds) =>
        response.Headers.RetryAfter = Math.Max(1, seconds).ToString(CultureInfo.InvariantCulture);

    private static void Append(StringBuilder sb, string item)
    {
        if (sb.Length > 0)
        {
            sb.Append(", ");
        }

        sb.Append(item);
    }
}
