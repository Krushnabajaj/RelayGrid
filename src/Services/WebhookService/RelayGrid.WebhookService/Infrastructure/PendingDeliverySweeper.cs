using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using RelayGrid.Contracts;
using RelayGrid.Messaging.Outbox;
using RelayGrid.WebhookService.Domain;

namespace RelayGrid.WebhookService.Infrastructure;

public sealed class PendingSweepOptions
{
    public const string Section = "Messaging:PendingSweep";

    /// <summary>How often to look for stuck deliveries. Long on purpose (idle databases should be able to suspend).</summary>
    public TimeSpan Interval { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>A pending delivery untouched for this long is assumed to have lost its request message.</summary>
    public TimeSpan StuckAfter { get; set; } = TimeSpan.FromMinutes(5);

    public int BatchSize { get; set; } = 100;
}

/// <summary>
/// Safety net for the one gap the outbox can't cover: a <c>delivery.requested</c> message lost after the broker
/// confirmed it (for example a broker failure before replication). Deliveries still <c>pending</c> long after
/// creation get their request re-emitted. Job creation is idempotent on the dedup key, so a re-emission for a
/// delivery that already has a job is harmless (ARCHITECTURE.md §9.5, "RabbitMQ message lost").
/// </summary>
public sealed class PendingDeliverySweeper(IServiceScopeFactory scopes, IOptions<PendingSweepOptions> options, TimeProvider clock, ILogger<PendingDeliverySweeper> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(options.Value.Interval, clock, stoppingToken);
                var count = await SweepOnceAsync(stoppingToken);
                if (count > 0)
                {
                    logger.LogWarning("Re-emitted delivery.requested for {Count} delivery(ies) stuck in pending", count);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Pending-delivery sweep failed; will retry next interval");
            }
        }
    }

    internal async Task<int> SweepOnceAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WebhooksDbContext>();
        var now = clock.GetUtcNow();
        var cutoff = now - options.Value.StuckAfter;

        // Background work spans tenants; it bypasses the tenant filter deliberately (it never serves a request).
        var stuck = await db.Deliveries.IgnoreQueryFilters()
            .Where(d => d.State == DeliveryState.Pending && d.UpdatedAt < cutoff)
            .OrderBy(d => d.UpdatedAt)
            .Take(options.Value.BatchSize)
            .ToListAsync(ct);
        if (stuck.Count == 0)
        {
            return 0;
        }

        var endpointIds = stuck.Select(d => d.EndpointId).Distinct().ToList();
        var policies = await db.Endpoints.IgnoreQueryFilters()
            .Where(e => endpointIds.Contains(e.Id))
            .ToDictionaryAsync(e => e.Id, e => e.RetryPolicy, ct);

        foreach (var delivery in stuck)
        {
            var policy = policies.TryGetValue(delivery.EndpointId, out var p) ? p : RetryPolicyName.Standard;
            db.Outbox.Add(OutboxMessage.Create(
                new DeliveryRequestedV1(Guid.CreateVersion7(now), now, delivery.TenantId, delivery.Id, delivery.EventId, delivery.EndpointId, delivery.ReplayGeneration, RetryPolicies.ToName(policy)),
                now));
            delivery.MarkSwept(now); // don't re-emit again until another full StuckAfter has passed
        }

        await db.SaveChangesAsync(ct);
        return stuck.Count;
    }
}
