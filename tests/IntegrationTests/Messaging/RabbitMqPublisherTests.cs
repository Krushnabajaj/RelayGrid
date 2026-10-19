using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using RelayGrid.Contracts;
using RelayGrid.IntegrationTests.Infrastructure;
using RelayGrid.Messaging;

namespace RelayGrid.IntegrationTests.Messaging;

/// <summary>The batched publisher against a real broker, in a private virtual host.</summary>
public sealed class RabbitMqPublisherTests(WebhookServiceFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_batch_is_confirmed_and_arrives_in_order()
    {
        await using var broker = await PrivateBrokerAsync();
        var messages = Enumerable.Range(0, 120).Select(i => Message(DeliveryRequestedV1.Type, $"{{\"n\":{i}}}")).ToList();

        var results = new List<Exception?>();
        foreach (var chunk in messages.Chunk(50))
        {
            results.AddRange(await broker.Publisher.PublishBatchAsync(chunk, Ct));
        }

        Assert.Equal(120, results.Count);
        Assert.All(results, Assert.Null);
        Assert.Equal(messages.Select(m => m.MessageId.ToString()), await broker.DrainAsync(Topology.JobsDeliveryRequestedQueue, 120));
    }

    [Fact]
    public async Task An_unroutable_message_fails_alone_and_the_rest_of_the_batch_is_confirmed()
    {
        await using var broker = await PrivateBrokerAsync();
        var messages = new[]
        {
            Message(DeliveryRequestedV1.Type, "{}"),
            Message("nobody.listens.v1", "{}"), // mandatory publish with no matching queue: returned by the broker
            Message(DeliveryRequestedV1.Type, "{}"),
        };

        var results = await broker.Publisher.PublishBatchAsync(messages, Ct);

        Assert.Null(results[0]);
        Assert.NotNull(results[1]);
        Assert.Null(results[2]);
        Assert.Equal([messages[0].MessageId.ToString(), messages[2].MessageId.ToString()], await broker.DrainAsync(Topology.JobsDeliveryRequestedQueue, 2));

        // The channel is replaced after a failure; the next publish works.
        await broker.Publisher.PublishAsync(Message(DeliveryRequestedV1.Type, "{}"), Ct);
    }

    private static OutgoingMessage Message(string type, string payload) => new(Guid.CreateVersion7(), type, payload, DateTimeOffset.UtcNow);

    private async Task<PrivateBroker> PrivateBrokerAsync()
    {
        var options = Options.Create(new RabbitMqOptions
        {
            Host = factory.Broker.Host,
            Port = factory.Broker.Port,
            Username = BrokerFixture.Username,
            Password = BrokerFixture.Password,
            VirtualHost = await factory.Broker.CreateVirtualHostAsync("publisher"),
        });
        var connection = new RabbitMqConnection(options, NullLogger<RabbitMqConnection>.Instance);
        return new PrivateBroker(connection, new RabbitMqPublisher(connection, options), options.Value);
    }

    private sealed class PrivateBroker(RabbitMqConnection connection, RabbitMqPublisher publisher, RabbitMqOptions options) : IAsyncDisposable
    {
        public RabbitMqPublisher Publisher => publisher;

        /// <summary>Reads <paramref name="count"/> messages from <paramref name="queue"/> and returns their ids in arrival order.</summary>
        public async Task<List<string>> DrainAsync(string queue, int count)
        {
            await using var reader = await new ConnectionFactory
            {
                HostName = options.Host, Port = options.Port, UserName = options.Username, Password = options.Password, VirtualHost = options.VirtualHost,
            }.CreateConnectionAsync(Ct);
            await using var channel = await reader.CreateChannelAsync(cancellationToken: Ct);
            var ids = new List<string>();
            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (ids.Count < count && DateTime.UtcNow < deadline)
            {
                if (await channel.BasicGetAsync(queue, autoAck: true, Ct) is { } got)
                {
                    ids.Add(got.BasicProperties.MessageId!);
                    Assert.True(got.Body.Length > 0, Encoding.UTF8.GetString(got.Body.Span));
                }
                else
                {
                    await Task.Delay(20, Ct);
                }
            }

            return ids;
        }

        public async ValueTask DisposeAsync()
        {
            await publisher.DisposeAsync();
            await connection.DisposeAsync();
        }
    }
}
