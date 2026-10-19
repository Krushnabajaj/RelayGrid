using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using RelayGrid.WebhookService.Domain;
using RelayGrid.WebhookService.Infrastructure;

namespace RelayGrid.WebhookService.Api;

public sealed record StatsOverviewResponse(
    string Window,
    DateTimeOffset Since,
    DateTimeOffset GeneratedAt,
    int EventsAccepted,
    IReadOnlyDictionary<string, int> DeliveriesByState,
    AttemptTotals Attempts,
    double? DeliverySuccessRate,
    double? FirstAttemptSuccessRate,
    LatencyPercentiles AttemptLatencyMs,
    IReadOnlyList<SeriesPoint> Series,
    IReadOnlyList<FailingEndpoint> TopFailingEndpoints);

public sealed record AttemptTotals(int Total, int Succeeded, int Retryable, int Failed);

public sealed record LatencyPercentiles(double? P50, double? P95, double? P99);

public sealed record SeriesPoint(DateTimeOffset Bucket, int Attempts, int Succeeded, int Failed, double? P95Ms);

public sealed record FailingEndpoint(string EndpointId, string Url, int FailedAttempts, int? LastStatusCode);

/// <summary>
/// Dashboard numbers computed from RelayGrid's own records (ARCHITECTURE.md §11): every figure is derived from stored
/// attempts and deliveries for the caller's tenant. Nothing here is sampled, estimated or invented.
/// </summary>
internal static class StatsApi
{
    private static readonly Dictionary<string, (TimeSpan Window, TimeSpan Bucket)> Windows = new()
    {
        ["1h"] = (TimeSpan.FromHours(1), TimeSpan.FromMinutes(5)),
        ["24h"] = (TimeSpan.FromHours(24), TimeSpan.FromHours(1)),
        ["7d"] = (TimeSpan.FromDays(7), TimeSpan.FromHours(6)),
    };

    public static RouteGroupBuilder MapStatsApi(this RouteGroupBuilder v1)
    {
        v1.MapGet("/stats/overview", GetOverview).WithTags("Stats");
        return v1;
    }

    private static async Task<Results<Ok<StatsOverviewResponse>, ValidationProblem>> GetOverview(
        string? window, WebhooksDbContext db, TenantContext tenant, TimeProvider clock, CancellationToken ct)
    {
        var key = window ?? "24h";
        if (!Windows.TryGetValue(key, out var shape))
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["window"] = ["Use 1h, 24h or 7d."] });
        }

        var now = clock.GetUtcNow();
        var since = now - shape.Window;
        var t = tenant.TenantId;

        var events = await db.Events.CountAsync(e => e.AcceptedAt >= since, ct);
        var byState = await db.Deliveries.Where(d => d.CreatedAt >= since).GroupBy(d => d.State).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct);
        var states = Enum.GetValues<DeliveryState>().ToDictionary(DeliveryStates.ToName, s => byState.FirstOrDefault(x => x.Key == s)?.Count ?? 0);

        // Superseded attempts are history from a worker that lost its lease; they would double-count, so they're excluded.
        var totals = await db.Database.SqlQuery<TotalsRow>($"""
            SELECT count(*)::int AS total,
                   count(*) FILTER (WHERE outcome = 'success')::int AS succeeded,
                   count(*) FILTER (WHERE outcome IN ('retryable', 'unknown'))::int AS retryable,
                   count(*) FILTER (WHERE outcome IN ('non_retryable', 'blocked'))::int AS failed,
                   percentile_cont(0.5) WITHIN GROUP (ORDER BY duration_ms) AS p50,
                   percentile_cont(0.95) WITHIN GROUP (ORDER BY duration_ms) AS p95,
                   percentile_cont(0.99) WITHIN GROUP (ORDER BY duration_ms) AS p99
            FROM webhooks.delivery_attempts
            WHERE tenant_id = {t} AND finished_at >= {since} AND NOT superseded
            """).SingleAsync(ct);

        var series = await db.Database.SqlQuery<SeriesRow>($"""
            SELECT date_bin({shape.Bucket}, finished_at, {since}) AS bucket,
                   count(*)::int AS attempts,
                   count(*) FILTER (WHERE outcome = 'success')::int AS succeeded,
                   count(*) FILTER (WHERE outcome <> 'success')::int AS failed,
                   percentile_cont(0.95) WITHIN GROUP (ORDER BY duration_ms) AS p95ms
            FROM webhooks.delivery_attempts
            WHERE tenant_id = {t} AND finished_at >= {since} AND NOT superseded
            GROUP BY 1
            ORDER BY 1
            """).ToListAsync(ct);

        var failing = await db.Database.SqlQuery<FailingRow>($"""
            SELECT d.endpoint_id AS endpoint_id, e.url AS url, count(*)::int AS failed_attempts,
                   (array_agg(a.status_code ORDER BY a.finished_at DESC))[1] AS last_status_code
            FROM webhooks.delivery_attempts a
            JOIN webhooks.deliveries d ON d.id = a.delivery_id
            JOIN webhooks.endpoints e ON e.id = d.endpoint_id
            WHERE a.tenant_id = {t} AND a.finished_at >= {since} AND NOT a.superseded AND a.outcome <> 'success'
            GROUP BY d.endpoint_id, e.url
            ORDER BY count(*) DESC
            LIMIT 5
            """).ToListAsync(ct);

        // Of deliveries created in the window that have finished, how many succeeded (and on the first try).
        var finished = await db.Deliveries
            .Where(d => d.CreatedAt >= since && (d.State == DeliveryState.Succeeded || d.State == DeliveryState.Failed || d.State == DeliveryState.DeadLettered))
            .Select(d => new { d.State, d.AttemptCount })
            .ToListAsync(ct);
        double? successRate = finished.Count == 0 ? null : Math.Round(finished.Count(d => d.State == DeliveryState.Succeeded) / (double)finished.Count, 4);
        double? firstAttemptRate = finished.Count == 0 ? null : Math.Round(finished.Count(d => d.State == DeliveryState.Succeeded && d.AttemptCount == 1) / (double)finished.Count, 4);

        return TypedResults.Ok(new StatsOverviewResponse(
            key,
            since,
            now,
            events,
            states,
            new AttemptTotals(totals.Total, totals.Succeeded, totals.Retryable, totals.Failed),
            successRate,
            firstAttemptRate,
            new LatencyPercentiles(Round(totals.P50), Round(totals.P95), Round(totals.P99)),
            series.ConvertAll(s => new SeriesPoint(s.Bucket, s.Attempts, s.Succeeded, s.Failed, Round(s.P95Ms))),
            failing.ConvertAll(f => new FailingEndpoint(PrefixedId.Format(PrefixedId.Endpoint, f.EndpointId), f.Url, f.FailedAttempts, f.LastStatusCode))));
    }

    // Column aliases are snake_case: EF composes SqlQuery results through the naming convention (Total → total).
    private static double? Round(double? value) => value is { } v ? Math.Round(v, 1) : null;

    private sealed record TotalsRow(int Total, int Succeeded, int Retryable, int Failed, double? P50, double? P95, double? P99);

    private sealed record SeriesRow(DateTimeOffset Bucket, int Attempts, int Succeeded, int Failed, double? P95Ms);

    private sealed record FailingRow(Guid EndpointId, string Url, int FailedAttempts, int? LastStatusCode);
}
