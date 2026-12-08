using Testcontainers.Redis;

[assembly: AssemblyFixture(typeof(RelayGrid.IntegrationTests.Infrastructure.RedisFixture))]

namespace RelayGrid.IntegrationTests.Infrastructure;

/// <summary>A real Redis 8.2 for the Gateway tests (same image as local Compose). Tests isolate themselves by tenant.</summary>
public sealed class RedisFixture : IAsyncLifetime
{
    public const string Image = "redis:8.2.2-alpine";

    private readonly RedisContainer _container = new RedisBuilder(Image).Build();

    /// <summary>
    /// StackExchange.Redis configuration string. Uses 127.0.0.1 rather than "localhost": on Windows a refused ::1
    /// attempt costs about two seconds, longer than the Gateway's connect timeout.
    /// </summary>
    public string ConnectionString =>
        $"{(_container.Hostname == "localhost" ? "127.0.0.1" : _container.Hostname)}:{_container.GetMappedPublicPort(6379)}";

    public ValueTask InitializeAsync() => new(_container.StartAsync());

    public ValueTask DisposeAsync() => _container.DisposeAsync();
}
