using Microsoft.Extensions.Configuration;
using Npgsql;
using RelayGrid.WebhookService.Infrastructure;

namespace RelayGrid.UnitTests.WebhookService;

public sealed class DatabaseConnectionTests
{
    private static NpgsqlConnectionStringBuilder Resolve(string connectionString, string? password = null) =>
        new(DatabaseConnection.Resolve(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Webhooks"] = connectionString,
            [DatabaseConnection.PasswordVariable] = password,
        }).Build()));

    [Fact]
    public void Pool_is_bounded_by_default_so_the_services_fit_within_max_connections() =>
        Assert.Equal(DatabaseConnection.DefaultMaxPoolSize, Resolve("Host=db;Username=rg_webhooks").MaxPoolSize);

    [Theory]
    [InlineData("Host=db;Maximum Pool Size=7")]
    [InlineData("Host=db;maximum pool size=7")]
    [InlineData("Host=db;MaxPoolSize=7")]
    public void An_explicit_pool_size_is_kept(string connectionString) => Assert.Equal(7, Resolve(connectionString).MaxPoolSize);

    [Fact]
    public void The_password_comes_from_the_environment_when_the_string_has_none() =>
        Assert.Equal("from-env", Resolve("Host=db;Username=rg_webhooks", "from-env").Password);
}
