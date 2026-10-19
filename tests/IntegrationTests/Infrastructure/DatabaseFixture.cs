using Npgsql;
using Testcontainers.PostgreSql;

namespace RelayGrid.IntegrationTests.Infrastructure;

/// <summary>
/// One real PostgreSQL 18 container per test run, initialised with scripts/database/bootstrap.sql exactly as
/// local Compose and production are. Tests isolate themselves by using a fresh tenant id, not by resetting data.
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
        .Build();

    public string AdminConnectionString => _container.GetConnectionString();

    public string ConnectionStringFor(string service) =>
        new NpgsqlConnectionStringBuilder(AdminConnectionString)
        {
            Username = $"rg_{service}",
            Password = RolePasswords[service],
        }.ConnectionString;

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();

        var script = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "bootstrap.sql"));
        await _container.CopyAsync(script, "/tmp/bootstrap.sql");

        string[] command =
        [
            "psql", "-v", "ON_ERROR_STOP=1", "-U", AdminUser, "-d", Database,
            "-v", $"db={Database}",
            "-v", $"policy_pw={RolePasswords["policy"]}",
            "-v", $"webhooks_pw={RolePasswords["webhooks"]}",
            "-v", $"jobs_pw={RolePasswords["jobs"]}",
            "-v", $"simulator_pw={RolePasswords["simulator"]}",
            "-f", "/tmp/bootstrap.sql",
        ];
        var result = await _container.ExecAsync(command);
        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException($"bootstrap.sql failed ({result.ExitCode}): {result.Stderr}");
        }
    }

    public ValueTask DisposeAsync() => _container.DisposeAsync();
}
