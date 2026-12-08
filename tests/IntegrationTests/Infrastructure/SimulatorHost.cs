using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using RelayGrid.FailureSimulator.Infrastructure;

namespace RelayGrid.IntegrationTests.Infrastructure;

/// <summary>
/// The real Failure Simulator on a real loopback socket (Kestrel), in a test environment's database, so the Job Service
/// delivers to it over HTTP exactly as it would in the running system.
/// </summary>
public sealed class SimulatorHost : WebApplicationFactory<SimulatorEntryPoint>
{
    private readonly string _connectionString;

    private SimulatorHost(TestEnvironment environment, int port)
    {
        Port = port;
        _connectionString = new NpgsqlConnectionStringBuilder(environment.Database.ConnectionStringFor("simulator", environment.DatabaseName))
        {
            MaxPoolSize = 10,
            ConnectionIdleLifetime = 2,
            ConnectionPruningInterval = 1,
        }.ConnectionString;
        UseKestrel(port);
    }

    public int Port { get; }

    public string BaseUrl => $"http://localhost:{Port}";

    public static async Task<SimulatorHost> StartAsync(TestEnvironment environment)
    {
        var host = new SimulatorHost(environment, FreePort());
        host.StartServer();
        await using var scope = host.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<SimulatorDbContext>().Database.MigrateAsync();
        return host;
    }

    public HttpClient CreateClientForTenant(Guid tenantId) => CreateDefaultClient(new TestIdentity.Handler(tenantId, "simulator"));

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:Simulator", _connectionString);
        builder.UseSetting("DevAuth:Enabled", "false");
        builder.UseSetting("InternalIdentity:PublicKey", TestIdentity.PublicKey);
        builder.UseSetting("Simulator:PublicBaseUrl", BaseUrl);
        builder.UseSetting("Simulator:Cleanup:Enabled", "false");
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}
