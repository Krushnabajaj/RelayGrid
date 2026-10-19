using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using RelayGrid.IntegrationTests.Infrastructure;
using RelayGrid.WebhookService.Api;
using RelayGrid.WebhookService.Infrastructure;

namespace RelayGrid.IntegrationTests.WebhookService;

/// <summary>The lost-message safety net: stuck pending deliveries get their request re-emitted (isolated environment).</summary>
public sealed class PendingSweepTests(WebhookServiceFactory shared)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Stuck_pending_deliveries_are_re_requested_once_per_stuck_window_and_others_are_left_alone()
    {
        var environment = await TestEnvironment.CreateIsolatedAsync(shared.Database, shared.Broker, "sweep");
        await using var host = new WebhookServiceHost(() => environment);
        await host.MigrateAsync();
        var client = host.CreateClientForTenant(Guid.CreateVersion7());
        var endpoint = await (await client.PostAsJsonAsync("/v1/endpoints", new { url = "https://hooks.example.com/sweep" }, Ct)).Content.ReadFromJsonAsync<EndpointResponse>(Ct);
        await client.PostAsJsonAsync($"/v1/endpoints/{endpoint!.Id}/subscriptions", new { eventType = "*" }, Ct);
        var accepted = await (await client.PostAsJsonAsync("/v1/events", new { eventType = "a.b", payload = new { } }, Ct)).Content.ReadFromJsonAsync<EventAcceptedResponse>(Ct);
        var deliveryId = Guid.ParseExact(accepted!.Deliveries.Single().Id[4..], "N");
        var before = await RequestsFor(environment, deliveryId);

        var eager = Sweeper(host, stuckAfter: TimeSpan.Zero);
        Assert.Equal(1, await eager.SweepOnceAsync(Ct));
        Assert.Equal(before + 1, await RequestsFor(environment, deliveryId));

        var patient = Sweeper(host, stuckAfter: TimeSpan.FromMinutes(5));
        Assert.Equal(0, await patient.SweepOnceAsync(Ct)); // just swept: not stuck again yet
    }

    private static PendingDeliverySweeper Sweeper(WebhookServiceHost host, TimeSpan stuckAfter) => new(
        host.Services.GetRequiredService<IServiceScopeFactory>(),
        Options.Create(new PendingSweepOptions { StuckAfter = stuckAfter }),
        TimeProvider.System,
        NullLogger<PendingDeliverySweeper>.Instance);

    private static async Task<long> RequestsFor(TestEnvironment environment, Guid deliveryId)
    {
        await using var connection = new NpgsqlConnection(environment.Database.ConnectionStringFor("webhooks", environment.DatabaseName));
        await connection.OpenAsync(Ct);
        await using var cmd = new NpgsqlCommand(
            "SELECT count(*) FROM webhooks.outbox WHERE message_type = 'delivery.requested' AND (payload->>'deliveryId')::uuid = $1", connection);
        cmd.Parameters.AddWithValue(deliveryId);
        return (long)(await cmd.ExecuteScalarAsync(Ct))!;
    }
}
