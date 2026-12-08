using Microsoft.Extensions.Options;
using RelayGrid.Gateway.Edge;

namespace RelayGrid.Gateway.RateLimiting;

/// <summary>
/// Charges each authenticated request to the tenant's bucket and, for writes, to the API key's own bucket (ADR-0007),
/// in one atomic step. <c>POST /v1/events</c> additionally reserves a unit of the tenant's daily event quota.
/// Refused requests get 429 Problem Details with <c>Retry-After</c>; every response carries the RateLimit headers.
/// </summary>
public sealed class RateLimitMiddleware(RequestDelegate next, RateLimiter limiter, DailyEventQuota quota, GatewayMetrics metrics, IOptions<GatewayOptions> options)
{
    public const string TenantPolicy = "tenant";
    public const string KeyWritePolicy = "key-write";
    public const string DailyEventsPolicy = "daily-events";

    public async Task InvokeAsync(HttpContext context)
    {
        if (context.GetCaller() is not { } caller)
        {
            await next(context);
            return;
        }

        var key = caller.Key;
        var specs = new List<BucketSpec>(2)
        {
            // Keys share a {tenant} hash tag so one script call touches a single Redis Cluster slot.
            new(TenantPolicy, $"{{{key.TenantId}}}:t", key.Policy.RateLimitPerSec, key.Policy.Burst),
        };
        if (!(HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method)))
        {
            specs.Add(new(KeyWritePolicy, $"{{{key.TenantId}}}:k:{key.KeyId:N}", options.Value.KeyWriteRatePerSec, options.Value.KeyWriteBurst));
        }

        var decision = await limiter.AcquireAsync(specs);
        if (!decision.Allowed)
        {
            var limiting = decision.Limiting!.Value.Spec.Name;
            metrics.Rejected(limiting);
            RateLimitHeaders.Apply(context.Response, decision, null);
            RateLimitHeaders.ApplyRetryAfter(context.Response, decision.RetryAfterSeconds);
            await Problems.WriteAsync(context, StatusCodes.Status429TooManyRequests, "Too many requests",
                $"The '{limiting}' rate limit was exceeded. Retry after {decision.RetryAfterSeconds} s.",
                new Dictionary<string, object?> { ["policy"] = limiting, ["retryAfterSeconds"] = decision.RetryAfterSeconds });
            return;
        }

        QuotaDecision? reserved = null;
        if (caller.Requirement.IsEventIngestion)
        {
            reserved = await quota.TryReserveAsync(key.TenantId, key.Policy.DailyEventQuota);
            if (!reserved.Allowed)
            {
                metrics.Rejected(DailyEventsPolicy);
                RateLimitHeaders.Apply(context.Response, decision, reserved);
                RateLimitHeaders.ApplyRetryAfter(context.Response, reserved.SecondsUntilReset);
                await Problems.WriteAsync(context, StatusCodes.Status429TooManyRequests, "Daily event quota exceeded",
                    $"This tenant may send {reserved.Limit} events per UTC day. The quota resets in {reserved.SecondsUntilReset} s.",
                    new Dictionary<string, object?> { ["policy"] = DailyEventsPolicy, ["retryAfterSeconds"] = reserved.SecondsUntilReset });
                return;
            }
        }

        context.Response.OnStarting(() =>
        {
            RateLimitHeaders.Apply(context.Response, decision, reserved);
            return Task.CompletedTask;
        });

        var accepted = false;
        try
        {
            await next(context);
            accepted = context.Response.StatusCode is >= 200 and < 300;
        }
        finally
        {
            if (reserved is not null && !accepted)
            {
                await quota.ReleaseAsync(key.TenantId, reserved.Degraded);
            }
        }
    }
}
