using Npgsql;
using RelayGrid.IntegrationTests.Infrastructure;

namespace RelayGrid.IntegrationTests.WebhookService;

/// <summary>ADR-0003: the database itself enforces that only the Webhook Service can touch schema webhooks.</summary>
public sealed class SchemaOwnershipTests(WebhookServiceFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Migrations_create_tables_only_in_the_webhooks_schema_owned_by_rg_webhooks()
    {
        await using var admin = new NpgsqlConnection(factory.Database.AdminConnectionString);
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

        // Other services' tests may migrate their own schemas into this shared database (the Gateway's policy schema),
        // so check the webhooks schema exactly and every other table only for the right owner.
        Assert.Equal(
            ["__ef_migrations_history", "deliveries", "delivery_attempts", "endpoints", "events", "inbox", "outbox", "subscriptions"],
            tables.Where(t => t.Schema == "webhooks").Select(t => t.Table));
        Assert.All(tables, t => Assert.Equal($"rg_{t.Schema}", t.Owner));
        Assert.DoesNotContain(tables, t => t.Schema == "public");
    }

    [Theory]
    [InlineData("jobs")]
    [InlineData("policy")]
    [InlineData("simulator")]
    public async Task Other_service_roles_cannot_read_webhooks_tables(string service)
    {
        await using var connection = new NpgsqlConnection(factory.Database.ConnectionStringFor(service));
        await connection.OpenAsync(Ct);
        await using var cmd = new NpgsqlCommand("SELECT count(*) FROM webhooks.endpoints", connection);

        var error = await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteScalarAsync(Ct));

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, error.SqlState);
    }
}
