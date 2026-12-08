using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace RelayGrid.FailureSimulator.Infrastructure;

/// <summary>Deletes expired scenarios; their received requests go with them (ON DELETE CASCADE).</summary>
public sealed class ScenarioCleanup(IServiceScopeFactory scopes, TimeProvider clock)
{
    public async Task<int> PurgeExpiredAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SimulatorDbContext>();
        var now = clock.GetUtcNow();
        return await db.Scenarios.IgnoreQueryFilters([SimulatorDbContext.TenantFilter]).Where(s => s.ExpiresAt <= now).ExecuteDeleteAsync(ct);
    }
}

/// <summary>
/// Runs <see cref="ScenarioCleanup"/> once after <c>InitialDelay</c> and then every <c>Interval</c> (default hourly).
/// It sleeps in between and never polls: expired scenarios are already hidden by every query, so the sweep only
/// reclaims space (ARCHITECTURE.md §9.3a: no tight polling).
/// </summary>
internal sealed class ScenarioCleanupService(ScenarioCleanup cleanup, IOptions<SimulatorOptions> options, TimeProvider clock, ILogger<ScenarioCleanupService> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value.Cleanup;
        if (!settings.Enabled)
        {
            logger.LogInformation("Scenario cleanup is disabled.");
            return;
        }

        try
        {
            await Task.Delay(settings.InitialDelay, clock, stoppingToken);
            using var timer = new PeriodicTimer(settings.Interval, clock);
            do
            {
                await SweepAsync(stoppingToken);
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    private async Task SweepAsync(CancellationToken ct)
    {
        try
        {
            var deleted = await cleanup.PurgeExpiredAsync(ct);
            logger.LogInformation("Scenario cleanup removed {Count} expired scenarios.", deleted);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The next sweep tries again; a database outage must not stop the service.
            logger.LogWarning(ex, "Scenario cleanup failed; retrying at the next sweep.");
        }
    }
}
