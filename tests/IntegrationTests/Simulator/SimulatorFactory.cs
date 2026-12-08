using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using RelayGrid.FailureSimulator.Api;
using RelayGrid.FailureSimulator.Infrastructure;
using RelayGrid.IntegrationTests.Infrastructure;

namespace RelayGrid.IntegrationTests.Simulator;

/// <summary>
/// Hosts the real Failure Simulator in memory, connected as rg_simulator to a private database in the shared
/// PostgreSQL container (<see cref="DatabaseFixture.CreateDatabaseAsync"/>), so its tables never show up in the
/// Webhook Service's schema tests. One instance is shared by every simulator test class (collection fixture), and its
/// pool is capped, so the simulator tests don't use up the container's connection slots the other services need.
/// </summary>
public sealed class SimulatorFactory(WebhookServiceFactory host) : WebApplicationFactory<SimulatorEntryPoint>, IAsyncLifetime
{
    public const string PublicBaseUrl = "http://simulator.test";

    private string? _connectionString;

    public string DatabaseName { get; private set; } = string.Empty;

    public DatabaseFixture Database => host.Database;

    /// <summary>Superuser connection to this factory's database, for tests that inspect or age rows directly.</summary>
    public string AdminConnectionString =>
        new NpgsqlConnectionStringBuilder(Database.AdminConnectionString) { Database = DatabaseName, Pooling = false }.ConnectionString;

    /// <summary>A client that calls as <paramref name="tenantId"/> with a Gateway-signed identity token.</summary>
    public HttpClient CreateClientForTenant(Guid tenantId) => CreateDefaultClient(new TestIdentity.Handler(tenantId, "simulator"));

    /// <summary>A client using the development-only tenant header instead of a token.</summary>
    public HttpClient CreateDevHeaderClient(Guid tenantId)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Add(TenantFilter.HeaderName, tenantId.ToString());
        return client;
    }

    public async ValueTask InitializeAsync()
    {
        DatabaseName = await Database.CreateDatabaseAsync("simulator");
        _connectionString = new NpgsqlConnectionStringBuilder(Database.ConnectionStringFor("simulator", DatabaseName)) {
            // Small and quickly pruned: other services' tests share the container's connection slots.
            MaxPoolSize = 10,
            ConnectionIdleLifetime = 2,
            ConnectionPruningInterval = 1,
        }.ConnectionString;

        // Same path as `dotnet run -- migrate`: migrations run as the service's own role.
        await using var scope = Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<SimulatorDbContext>().Database.MigrateAsync();
    }

    /// <summary>Runs one cleanup sweep now (the hosted sweep is disabled in tests).</summary>
    public Task<int> PurgeExpiredAsync() =>
        Services.GetRequiredService<ScenarioCleanup>().PurgeExpiredAsync(TestContext.Current.CancellationToken);

    public async Task<int> ExecuteAdminAsync(string sql, params NpgsqlParameter[] parameters)
    {
        await using var connection = new NpgsqlConnection(AdminConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddRange(parameters);
        return await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
    }

    public async Task<long> CountAdminAsync(string sql, params NpgsqlParameter[] parameters)
    {
        await using var connection = new NpgsqlConnection(AdminConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddRange(parameters);
        return Convert.ToInt64(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken), System.Globalization.CultureInfo.InvariantCulture);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        // UseSetting (not ConfigureAppConfiguration) so the values exist before Program reads them.
        builder.UseSetting("ConnectionStrings:Simulator", _connectionString
            ?? throw new InvalidOperationException("The test database must be created before the host is built."));
        builder.UseSetting("DevAuth:Enabled", "true");
        builder.UseSetting("InternalIdentity:PublicKey", TestIdentity.PublicKey);
        builder.UseSetting("Simulator:PublicBaseUrl", PublicBaseUrl);
        builder.UseSetting("Simulator:Cleanup:Enabled", "false");
    }
}

/// <summary>The simulator test classes share one <see cref="SimulatorFactory"/> (one host, one database, one pool).</summary>
[CollectionDefinition(Name)]
public sealed class SimulatorCollection : ICollectionFixture<SimulatorFactory>
{
    public const string Name = "Simulator";
}
