using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace RelayGrid.Policy.Services;

/// <summary>
/// Purges expired sandbox tenants every <see cref="PolicyOptions.SandboxCleanupInterval"/> (default hourly). Expired
/// sandboxes are already unusable (their keys fail authentication), so the job only reclaims storage; running it on
/// several instances at once is harmless because the deletes are idempotent.
/// </summary>
internal sealed class SandboxCleanupService(
    IServiceScopeFactory scopes,
    TimeProvider clock,
    IOptions<PolicyOptions> options,
    ILogger<SandboxCleanupService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(options.Value.SandboxCleanupInterval, clock);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                await RunOnceAsync(stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutting down.
        }
    }

    internal async Task RunOnceAsync(CancellationToken ct)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var purged = await scope.ServiceProvider.GetRequiredService<TenantService>().PurgeExpiredSandboxesAsync(ct);
            if (purged > 0)
            {
                logger.LogInformation("Purged {Count} expired sandbox tenants", purged);
            }
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // Try again next tick; a database outage must not stop the Gateway.
            logger.LogWarning(e, "Sandbox cleanup failed; it will run again in {Interval}", options.Value.SandboxCleanupInterval);
        }
    }
}
