[assembly: AssemblyFixture(typeof(RelayGrid.IntegrationTests.Infrastructure.WebhookServiceFactory))]

namespace RelayGrid.IntegrationTests.Infrastructure;

/// <summary>
/// The shared test environment: real PostgreSQL and RabbitMQ containers (one each per test run) and the Webhook
/// Service hosted in memory against the default database and vhost, connecting as rg_webhooks. Tests that need
/// isolation (for example a running Job Service) create their own <see cref="TestEnvironment"/> on the same containers.
/// </summary>
public sealed class WebhookServiceFactory : WebhookServiceHost, IAsyncLifetime
{
    public const string SecretsKey = TestEnvironment.SecretsKey;
    public const string InternalToken = TestEnvironment.InternalToken;

    private readonly Holder _holder;

    public WebhookServiceFactory()
        : this(new Holder())
    {
    }

    private WebhookServiceFactory(Holder holder)
        : base(() => holder.Environment ?? throw new InvalidOperationException("Containers not started yet."))
    {
        _holder = holder;
    }

    public DatabaseFixture Database { get; } = new();

    public BrokerFixture Broker { get; } = new();

    public async ValueTask InitializeAsync()
    {
        await Task.WhenAll(Database.InitializeAsync().AsTask(), Broker.InitializeAsync().AsTask());
        _holder.Environment = new TestEnvironment(Database, Broker, DatabaseFixture.Database, "/");

        // Same path as `dotnet run -- migrate`: migrations run as the service's own role.
        await MigrateAsync();
    }

    async ValueTask IAsyncDisposable.DisposeAsync()
    {
        await base.DisposeAsync();
        await Database.DisposeAsync();
        await Broker.DisposeAsync();
    }

    private sealed class Holder
    {
        public TestEnvironment? Environment { get; set; }
    }
}
