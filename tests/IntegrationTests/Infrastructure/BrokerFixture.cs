using System.Text;
using RabbitMQ.Client;
using RelayGrid.Contracts;
using Testcontainers.RabbitMq;

namespace RelayGrid.IntegrationTests.Infrastructure;

/// <summary>A real RabbitMQ 4.3 broker for the test run, plus helpers to observe what services publish.</summary>
public sealed class BrokerFixture : IAsyncLifetime
{
    public const string Username = "relaygrid";
    public const string Password = "rabbit-test-password";

    private readonly RabbitMqContainer _container = new RabbitMqBuilder("rabbitmq:4.3.6-management-alpine")
        .WithUsername(Username)
        .WithPassword(Password)
        .Build();

    public string Host => _container.Hostname;

    public int Port => _container.GetMappedPublicPort(5672);

    public ValueTask InitializeAsync() => new(_container.StartAsync());

    /// <summary>A separate RabbitMQ virtual host: its exchanges and queues are invisible to every other test.</summary>
    public async Task<string> CreateVirtualHostAsync(string prefix)
    {
        var name = $"{prefix}-{Guid.NewGuid():N}";
        foreach (var command in new[]
        {
            new[] { "rabbitmqctl", "add_vhost", name },
            ["rabbitmqctl", "set_permissions", "-p", name, Username, ".*", ".*", ".*"],
        })
        {
            var result = await _container.ExecAsync(command);
            if (result.ExitCode != 0)
            {
                throw new InvalidOperationException($"{string.Join(' ', command)} failed: {result.Stderr}");
            }
        }

        return name;
    }

    public async Task<IConnection> ConnectAsync() =>
        await new ConnectionFactory { HostName = Host, Port = Port, UserName = Username, Password = Password }.CreateConnectionAsync();

    /// <summary>
    /// Binds a private, auto-deleting queue to the events exchange so a test sees copies of the messages published with
    /// <paramref name="routingKey"/>, without stealing them from the services' own consumers.
    /// </summary>
    public async Task<MessageTap> TapAsync(string routingKey)
    {
        var connection = await ConnectAsync();
        var channel = await connection.CreateChannelAsync();
        await channel.ExchangeDeclareAsync(Topology.EventsExchange, ExchangeType.Topic, durable: true, autoDelete: false);
        var queue = await channel.QueueDeclareAsync(string.Empty, durable: false, exclusive: true, autoDelete: true);
        await channel.QueueBindAsync(queue.QueueName, Topology.EventsExchange, routingKey);
        return new MessageTap(connection, channel, queue.QueueName);
    }

    public ValueTask DisposeAsync() => _container.DisposeAsync();
}

public sealed class MessageTap(IConnection connection, IChannel channel, string queue) : IAsyncDisposable
{
    /// <summary>Waits until a message whose body contains <paramref name="needle"/> arrives; returns its body and properties.</summary>
    public async Task<(string Body, IReadOnlyBasicProperties Properties)> WaitForAsync(string needle, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            var result = await channel.BasicGetAsync(queue, autoAck: true);
            if (result is null)
            {
                await Task.Delay(50);
                continue;
            }

            var body = Encoding.UTF8.GetString(result.Body.Span);
            if (body.Contains(needle, StringComparison.Ordinal))
            {
                return (body, result.BasicProperties);
            }
        }

        throw new TimeoutException($"No message containing '{needle}' arrived within {timeout}.");
    }

    public async ValueTask DisposeAsync()
    {
        await channel.DisposeAsync();
        await connection.DisposeAsync();
    }
}
