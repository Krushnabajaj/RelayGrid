using Npgsql;
using Testcontainers.PostgreSql;

namespace RelayGrid.IntegrationTests.Infrastructure;

/// <summary>
/// One real PostgreSQL 18 container per test run, initialised with scripts/database/bootstrap.sql exactly as
/// local Compose and production are. Tests isolate themselves by using a fresh tenant id, not by resetting data;
/// tests that need a private database (for example to run their own outbox relay) call <see cref="CreateDatabaseAsync"/>.
/// </summary>
public sealed class DatabaseFixture : IAsyncLifetime
{
    public const string Image = "postgres:18.6-alpine";
    public const string Database = "relaygrid";
    private const string AdminUser = "relaygrid_admin";
    private const string AdminPassword = "admin-test-password";

    private static readonly Dictionary<string, string> RolePasswords = new()
    {
        ["policy"] = "policy-test-password",
        ["webhooks"] = "webhooks-test-password",
        ["jobs"] = "jobs-test-password",
        ["simulator"] = "simulator-test-password",
    };

    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder(Image)
        .WithDatabase(Database)
        .WithUsername(AdminUser)
        .WithPassword(AdminPassword)
        // Every isolated test database gets its own connection pool; the default 100 connections is too few for the suite.
        .WithCommand("-c", "max_connections=500")
        .Build();

    private byte[]? _bootstrap;

    // bootstrap.sql updates cluster-wide roles; concurrent runs collide in the catalog ("tuple concurrently updated").
    private readonly SemaphoreSlim _bootstrapGate = new(1, 1);

    public string AdminConnectionString => _container.GetConnectionString();

    public string ConnectionStringFor(string service, string database = Database) =>
        new NpgsqlConnectionStringBuilder(AdminConnectionString)
        {
            Username = $"rg_{service}",
            Password = RolePasswords[service],
            Database = database,
            // Short-lived test databases: let idle pooled connections close soon after a test finishes.
            ConnectionIdleLifetime = 15,
            ConnectionPruningInterval = 5,
        }.ConnectionString;

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();
        _bootstrap = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "bootstrap.sql"));
        await _container.CopyAsync(_bootstrap, "/tmp/bootstrap.sql");
        await RunBootstrapAsync(Database);
    }

    /// <summary>Creates a fresh database with the same schemas and roles, for tests that need isolation.</summary>
    public async Task<string> CreateDatabaseAsync(string prefix)
    {
        var name = $"{prefix}_{Guid.NewGuid():N}";
        await using (var admin = new NpgsqlConnection(AdminConnectionString))
        {
            await admin.OpenAsync();
            await using var cmd = new NpgsqlCommand($"CREATE DATABASE \"{name}\"", admin);
            await cmd.ExecuteNonQueryAsync();
        }

        await RunBootstrapAsync(name);
        return name;
    }

    private async Task RunBootstrapAsync(string database)
    {
        await _bootstrapGate.WaitAsync();
        try
        {
            await RunBootstrapCoreAsync(database);
        }
        finally
        {
            _bootstrapGate.Release();
        }
    }

    private async Task RunBootstrapCoreAsync(string database)
    {
        string[] command =
        [
            "psql", "-v", "ON_ERROR_STOP=1", "-U", AdminUser, "-d", database,
            "-v", $"db={database}",
            "-v", $"policy_pw={RolePasswords["policy"]}",
            "-v", $"webhooks_pw={RolePasswords["webhooks"]}",
            "-v", $"jobs_pw={RolePasswords["jobs"]}",
            "-v", $"simulator_pw={RolePasswords["simulator"]}",
            "-f", "/tmp/bootstrap.sql",
        ];
        var result = await _container.ExecAsync(command);
        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException($"bootstrap.sql failed for {database} ({result.ExitCode}): {result.Stderr}");
        }
    }

    public ValueTask DisposeAsync() => _container.DisposeAsync();
}
