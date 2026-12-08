using System.Globalization;
using Microsoft.EntityFrameworkCore;
using RelayGrid.FailureSimulator.Domain;
using RelayGrid.FailureSimulator.Infrastructure;
using RelayGrid.FailureSimulator.Security;
using RelayGrid.Outbound;

namespace RelayGrid.FailureSimulator.Api;

/// <summary>
/// <c>POST /hooks/{scenarioId}</c>: the receiver the Job Service delivers to. It takes no tenant header: the scenario id
/// (a random UUIDv7) selects the scenario, and signature verification, when enabled, proves the sender knows its secret.
/// Order of work: look up → verify signature → take a sequence number atomically → record → respond per the mode.
/// The body is read (to verify it and count its bytes) but never stored or logged. The simulator never calls out.
/// </summary>
internal static class HooksApi
{
    public const string PathPrefix = "/hooks";
    public const long MaxBodyBytes = 512 * 1024;

    public static string HookUrl(string baseUrl, Guid scenarioId) =>
        $"{baseUrl.TrimEnd('/')}{PathPrefix}/{PrefixedId.Format(PrefixedId.Scenario, scenarioId)}";

    public static IEndpointRouteBuilder MapHooksApi(this IEndpointRouteBuilder app)
    {
        app.MapPost($"{PathPrefix}/{{scenarioId}}", Receive)
            .WithTags("Hooks")
            .WithSummary("Receive a webhook for a scenario")
            .WithDescription("Responds as the scenario's mode dictates. Verifies Standard Webhooks signatures when the scenario asks for it (401 if invalid, missing or more than 5 minutes off). Unknown or expired scenario: 404.");
        return app;
    }

    private static async Task<IResult> Receive(
        string scenarioId,
        HttpContext http,
        SimulatorDbContext db,
        TimeProvider clock,
        IHostApplicationLifetime lifetime,
        ILoggerFactory loggers,
        CancellationToken ct)
    {
        var started = clock.GetTimestamp();
        var now = clock.GetUtcNow();
        if (!PrefixedId.TryParse(PrefixedId.Scenario, scenarioId, out var id))
        {
            return TypedResults.NotFound();
        }

        // No tenant on this path: bypass the tenant filter, but only ever by exact scenario id.
        var scenario = await db.Scenarios.IgnoreQueryFilters([SimulatorDbContext.TenantFilter]).AsNoTracking().FirstOrDefaultAsync(s => s.Id == id && s.ExpiresAt > now, ct);
        if (scenario is null)
        {
            return TypedResults.NotFound();
        }

        using var body = new MemoryStream();
        await http.Request.Body.CopyToAsync(body, ct); // RequestBodyLimit turns anything over MaxBodyBytes into 413
        var bodyBytes = (int)body.Length;
        var webhookId = http.Request.Headers[StandardWebhooks.IdHeader].ToString() is { Length: > 0 } header ? header : null;

        bool? signatureValid = null;
        if (scenario.VerifySignature)
        {
            var check = HookSignature.Check(
                scenario.SigningSecret!,
                webhookId,
                http.Request.Headers[StandardWebhooks.TimestampHeader].ToString(),
                http.Request.Headers[StandardWebhooks.SignatureHeader].ToString(),
                body.GetBuffer().AsSpan(0, bodyBytes),
                now);
            if (check != SignatureCheck.Valid)
            {
                db.ReceivedRequests.Add(ReceivedRequest.Rejected(scenario, webhookId, bodyBytes, now, ElapsedMs(clock, started)));
                await db.SaveChangesAsync(ct);
                return TypedResults.Problem(
                    statusCode: StatusCodes.Status401Unauthorized,
                    title: "Invalid webhook signature",
                    detail: Explain(check));
            }

            signatureValid = true;
        }

        var sequence = await db.TakeSequenceNumberAsync(scenario.Id, now, ct);
        if (sequence is not { } n)
        {
            return TypedResults.NotFound(); // deleted or expired while this request was being read
        }

        var plan = ScenarioBehavior.Decide(scenario.Mode, scenario.Params, n, Random.Shared);
        var record = ReceivedRequest.Counted(scenario, webhookId, bodyBytes, now, signatureValid, n, plan, ElapsedMs(clock, started));
        db.ReceivedRequests.Add(record);
        await db.SaveChangesAsync(ct);

        if (plan.Delay > TimeSpan.Zero)
        {
            // Hold the request. Stop early if the client disconnects (typical for timeout mode) or the host shuts down.
            using var hold = CancellationTokenSource.CreateLinkedTokenSource(http.RequestAborted, lifetime.ApplicationStopping);
            try
            {
                await Task.Delay(plan.Delay, clock, hold.Token);
            }
            catch (OperationCanceledException) when (hold.IsCancellationRequested)
            {
                if (http.RequestAborted.IsCancellationRequested)
                {
                    record.Abandon(ElapsedMs(clock, started));
                    await db.SaveChangesAsync(CancellationToken.None); // the request token is already cancelled
                    loggers.CreateLogger(typeof(HooksApi)).LogInformation(
                        "Scenario {ScenarioId} request #{Sequence}: client disconnected after {ElapsedMs} ms", scenarioId, n, record.RespondedAfterMs);
                    return Results.Empty;
                }

                plan = plan with { Status = StatusCodes.Status503ServiceUnavailable, RetryAfterSeconds = DatabaseUnavailableExceptionHandler.RetryAfterSeconds };
            }

            record.Complete(plan.Status, ElapsedMs(clock, started));
            await db.SaveChangesAsync(CancellationToken.None);
        }

        if (plan.RetryAfterSeconds is { } retryAfter)
        {
            http.Response.Headers.RetryAfter = retryAfter.ToString(CultureInfo.InvariantCulture);
        }

        // 204, 205 and 304 must not carry a body.
        return plan.Status is StatusCodes.Status204NoContent or StatusCodes.Status205ResetContent or StatusCodes.Status304NotModified
            ? TypedResults.StatusCode(plan.Status)
            : TypedResults.Json(new HookResponse(scenarioId, n, plan.Status), statusCode: plan.Status);
    }

    private static int ElapsedMs(TimeProvider clock, long started) =>
        (int)Math.Min(int.MaxValue, clock.GetElapsedTime(started).TotalMilliseconds);

    private static string Explain(SignatureCheck check) => check switch
    {
        SignatureCheck.MissingHeaders => $"Send the {StandardWebhooks.IdHeader}, {StandardWebhooks.TimestampHeader} and {StandardWebhooks.SignatureHeader} headers.",
        SignatureCheck.InvalidTimestamp => $"{StandardWebhooks.TimestampHeader} must be a Unix time in seconds.",
        SignatureCheck.TimestampTooOld => $"{StandardWebhooks.TimestampHeader} is more than 5 minutes in the past (replay protection).",
        SignatureCheck.TimestampTooNew => $"{StandardWebhooks.TimestampHeader} is more than 5 minutes in the future.",
        _ => "No v1 signature matches the scenario's signing secret for this id, timestamp and body.",
    };
}
