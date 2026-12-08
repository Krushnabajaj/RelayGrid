using System.Net;
using Npgsql;

namespace RelayGrid.IntegrationTests.Simulator;

[Collection(SimulatorCollection.Name)]
public sealed class ReceivedRequestsTests(SimulatorFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Requests_page_newest_first_and_the_summary_covers_all_of_them()
    {
        var client = factory.CreateClientForTenant(Guid.CreateVersion7());
        var scenario = await client.CreateScenarioAsync(new { name = "paged", mode = "status_sequence", @params = new { statuses = new[] { 500, 503, 200 } } });
        var sender = factory.CreateClient();
        for (var i = 1; i <= 7; i++)
        {
            await sender.SendSignedHookAsync(scenario, $"dlv_{i}"); // not verified by this scenario, but the id is recorded
        }

        var first = await client.GetRequestsAsync(scenario, "?limit=3");
        var second = await client.GetRequestsAsync(scenario, $"?limit=3&cursor={first.NextCursor}");
        var third = await client.GetRequestsAsync(scenario, $"?limit=3&cursor={second.NextCursor}");

        var all = first.Data.Concat(second.Data).Concat(third.Data).ToList();
        Assert.Equal([7, 6, 5, 4, 3, 2, 1], all.Select(r => r.Sequence));
        Assert.Equal(["dlv_7", "dlv_6", "dlv_5", "dlv_4", "dlv_3", "dlv_2", "dlv_1"], all.Select(r => r.WebhookId));
        Assert.Equal(["200", "200", "200", "200", "200", "503", "500"], all.Select(r => r.Outcome));
        Assert.Equal(all.Select(r => r.Outcome), all.Select(r => r.ExpectedOutcome));
        Assert.All(all, r => Assert.Matches("^rcv_[0-9a-f]{32}$", r.Id));
        Assert.Null(third.NextCursor);

        // The summary is the same on every page and counts everything, not just the page.
        Assert.Equal(first.Summary.ActualOutcomes, third.Summary.ActualOutcomes);
        Assert.Equal(7, first.Summary.Received);
        Assert.Equal(new Dictionary<string, int> { ["200"] = 5, ["500"] = 1, ["503"] = 1 }, first.Summary.ActualOutcomes);
        Assert.Equal(first.Summary.ActualOutcomes, first.Summary.ExpectedOutcomes);
        Assert.Equal(0, first.Summary.Mismatched);
        Assert.Equal("Requests get 500, 503, 200 in that order, then 200 for every later request.", first.Summary.Expected);
    }

    [Fact]
    public async Task Invalid_paging_returns_400()
    {
        var client = factory.CreateClientForTenant(Guid.CreateVersion7());
        var scenario = await client.CreateScenarioAsync(new { name = "x", mode = "always_ok" });

        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync($"/v1/simulator/scenarios/{scenario.Id}/requests?limit=500", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync($"/v1/simulator/scenarios/{scenario.Id}/requests?cursor=%%%", Ct)).StatusCode);
    }

    [Fact]
    public async Task Migrations_create_tables_only_in_the_simulator_schema_owned_by_rg_simulator()
    {
        await using var admin = new NpgsqlConnection(factory.AdminConnectionString);
        await admin.OpenAsync(Ct);
        await using var cmd = new NpgsqlCommand(
            "SELECT schemaname, tablename, tableowner FROM pg_tables WHERE schemaname NOT IN ('pg_catalog', 'information_schema') ORDER BY 2", admin);
        var tables = new List<(string Schema, string Table, string Owner)>();
        await using (var reader = await cmd.ExecuteReaderAsync(Ct))
        {
            while (await reader.ReadAsync(Ct))
            {
                tables.Add((reader.GetString(0), reader.GetString(1), reader.GetString(2)));
            }
        }

        Assert.Equal(["__ef_migrations_history", "received_requests", "scenarios"], tables.Select(t => t.Table));
        Assert.All(tables, t => Assert.Equal(("simulator", "rg_simulator"), (t.Schema, t.Owner)));
    }

    [Theory]
    [InlineData("webhooks")]
    [InlineData("jobs")]
    [InlineData("policy")]
    public async Task Other_service_roles_cannot_read_simulator_tables(string service)
    {
        await using var connection = new NpgsqlConnection(factory.Database.ConnectionStringFor(service, factory.DatabaseName));
        await connection.OpenAsync(Ct);
        await using var cmd = new NpgsqlCommand("SELECT count(*) FROM simulator.scenarios", connection);

        var error = await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteScalarAsync(Ct));

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, error.SqlState);
    }
}
