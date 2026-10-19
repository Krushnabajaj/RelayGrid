using System.Collections.Concurrent;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RelayGrid.Contracts;
using RelayGrid.IntegrationTests.Infrastructure;
using RelayGrid.Messaging;
using RelayGrid.Messaging.Outbox;
using RelayGrid.WebhookService.Infrastructure;

namespace RelayGrid.IntegrationTests.Messaging;

/// <summary>
/// The outbox relay against real PostgreSQL, each test in its own database so the service's live relay can't
/// interfere. The broker is replaced by a recording publisher so failures can be injected precisely.
/// </summary>
public sealed class OutboxRelayTests(WebhookServiceFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Publishes_every_pending_message_in_order_across_batches_and_marks_them()
    {
        await using var env = await RelayEnvironment.CreateAsync(factory, batchSize: 10);
        var ids = await env.InsertAsync(25);
        var publisher = new RecordingPublisher();

        var published = await env.Relay(publisher).PublishPendingAsync(Ct);

        Assert.Equal(25, published);
        Assert.Equal(ids, publisher.Published);
        Assert.Equal(0, await env.UnpublishedCountAsync());
    }

    [Fact]
    public async Task A_failed_publish_leaves_the_message_pending_records_the_error_and_succeeds_later()
    {
        await using var env = await RelayEnvironment.CreateAsync(factory);
        var ids = await env.InsertAsync(5);
        var failOnce = new RecordingPublisher { FailBeforeSend = id => id == ids[2] };

        await Assert.ThrowsAsync<InvalidOperationException>(() => env.Relay(failOnce).PublishPendingAsync(Ct));

        Assert.Equal(ids[..2], failOnce.Published);
        var failed = await env.FindAsync(ids[2]);
        Assert.Null(failed.PublishedAt);
        Assert.Equal(1, failed.PublishAttempts);
        Assert.Contains("broker said no", failed.LastError, StringComparison.Ordinal);

        var healthy = new RecordingPublisher();
        await env.Relay(healthy).PublishPendingAsync(Ct);
        Assert.Equal(ids[2..], healthy.Published);
        Assert.Equal(0, await env.UnpublishedCountAsync());
    }

    [Fact]
    public async Task A_crash_after_sending_but_before_marking_causes_a_duplicate_never_a_loss()
    {
        await using var env = await RelayEnvironment.CreateAsync(factory);
        var ids = await env.InsertAsync(1);
        // The broker received the message, but the confirmation was lost (connection dropped).
        var lostAck = new RecordingPublisher { FailAfterSend = _ => true };

        await Assert.ThrowsAsync<InvalidOperationException>(() => env.Relay(lostAck).PublishPendingAsync(Ct));
        var retry = new RecordingPublisher();
        await env.Relay(retry).PublishPendingAsync(Ct);

        Assert.Equal([ids[0]], lostAck.Published);
        Assert.Equal([ids[0]], retry.Published); // sent twice in total: at-least-once
        Assert.Equal(0, await env.UnpublishedCountAsync());
    }

    [Fact]
    public async Task Two_relays_running_concurrently_publish_each_message_once_without_blocking_each_other()
    {
        await using var env = await RelayEnvironment.CreateAsync(factory, batchSize: 10);
        var ids = await env.InsertAsync(200);
        var shared = new RecordingPublisher { Delay = TimeSpan.FromMilliseconds(2) };
        var relayA = env.Relay(shared.Tagged("A"));
        var relayB = env.Relay(shared.Tagged("B"));

        var counts = await Task.WhenAll(relayA.PublishPendingAsync(Ct), relayB.PublishPendingAsync(Ct));

        Assert.Equal(200, counts.Sum());
        Assert.Equal(ids.Order(), shared.Published.Order());       // every message exactly once
        Assert.True(shared.ByTag("A") > 0 && shared.ByTag("B") > 0, "both relays should have done work");
        Assert.Equal(0, await env.UnpublishedCountAsync());
    }

    [Fact]
    public async Task An_idle_relay_does_not_query_the_database_until_signalled()
    {
        await using var env = await RelayEnvironment.CreateAsync(factory, safetySweep: TimeSpan.FromHours(1));
        var publisher = new RecordingPublisher();
        var relay = env.Relay(publisher);

        await relay.StartAsync(Ct);
        await WaitUntil(() => env.Commands.Count > 0);          // the start-up sweep
        await Task.Delay(300, Ct);
        var afterStartup = env.Commands.Count;
        await Task.Delay(1500, Ct);
        Assert.Equal(afterStartup, env.Commands.Count);         // idle: no queries at all

        var ids = await env.InsertAsync(3);                     // the interceptor signals after commit
        await WaitUntil(() => publisher.Published.Count == 3);
        Assert.Equal(ids, publisher.Published);
        await relay.StopAsync(Ct);
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "condition not met within 10 s");
            await Task.Delay(25, Ct);
        }
    }

    /// <summary>A private database with the Webhook Service schema, a relay wired to it, and a command counter.</summary>
    private sealed class RelayEnvironment : IAsyncDisposable
    {
        private ServiceProvider _services = null!;

        public ConcurrentQueue<string> Commands { get; } = new();

        private OutboxSignal Signal => _services.GetRequiredService<OutboxSignal>();

        private OutboxRelayOptions Options { get; init; } = new();

        public static async Task<RelayEnvironment> CreateAsync(WebhookServiceFactory factory, int batchSize = 50, TimeSpan? safetySweep = null)
        {
            var database = await factory.Database.CreateDatabaseAsync("relay");
            var env = new RelayEnvironment
            {
                Options = new OutboxRelayOptions { BatchSize = batchSize, SafetySweepInterval = safetySweep ?? TimeSpan.FromMinutes(1) },
            };
            var connectionString = factory.Database.ConnectionStringFor("webhooks", database);
            var services = new ServiceCollection();
            services.AddSingleton<OutboxSignal>();
            services.AddSingleton<OutboxCommitInterceptor>();
            services.AddScoped<ITenantContext, TenantContext>();
            services.AddDbContext<WebhooksDbContext>((sp, o) =>
            {
                WebhooksDbContext.Configure(o, connectionString);
                o.AddOutboxInterceptor(sp);
                o.AddInterceptors(new CommandCounter(env.Commands));
            });
            env._services = services.BuildServiceProvider();
            await using var scope = env._services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<WebhooksDbContext>().Database.MigrateAsync();
            env.Commands.Clear();
            return env;
        }

        public OutboxRelay<WebhooksDbContext> Relay(IMessagePublisher publisher) => new(
            _services.GetRequiredService<IServiceScopeFactory>(),
            Signal,
            publisher,
            Microsoft.Extensions.Options.Options.Create(Options),
            TimeProvider.System,
            NullLogger<OutboxRelay<WebhooksDbContext>>.Instance);

        public async Task<List<Guid>> InsertAsync(int count)
        {
            await using var scope = _services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<WebhooksDbContext>();
            var start = DateTimeOffset.UtcNow;
            var ids = new List<Guid>();
            for (var i = 0; i < count; i++)
            {
                var message = new DeliveryCancelRequestedV1(Guid.CreateVersion7(), start, Guid.CreateVersion7(), Guid.CreateVersion7(), 0);
                db.Outbox.Add(OutboxMessage.Create(message, start.AddMilliseconds(i)));
                ids.Add(message.MessageId);
            }

            await db.SaveChangesAsync();
            return ids;
        }

        public async Task<OutboxMessage> FindAsync(Guid id)
        {
            await using var scope = _services.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<WebhooksDbContext>().Outbox.AsNoTracking().SingleAsync(m => m.Id == id);
        }

        public async Task<int> UnpublishedCountAsync()
        {
            await using var scope = _services.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<WebhooksDbContext>().Outbox.CountAsync(m => m.PublishedAt == null);
        }

        public ValueTask DisposeAsync() => _services.DisposeAsync();
    }

    private sealed class CommandCounter(ConcurrentQueue<string> commands) : DbCommandInterceptor
    {
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            commands.Enqueue(command.CommandText);
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            commands.Enqueue(command.CommandText);
            return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
        }
    }

    private sealed class RecordingPublisher : IMessagePublisher
    {
        private readonly ConcurrentQueue<Guid> _published = new();
        private readonly ConcurrentDictionary<string, int> _byTag = new();

        public Func<Guid, bool>? FailBeforeSend { get; init; }

        public Func<Guid, bool>? FailAfterSend { get; init; }

        public TimeSpan Delay { get; init; }

        public List<Guid> Published => [.. _published];

        /// <summary>A view that records into this publisher but also counts which relay did the work.</summary>
        public IMessagePublisher Tagged(string tag) => new TaggedView(this, tag);

        public int ByTag(string tag) => _byTag.GetValueOrDefault(tag);

        public Task PublishAsync(OutgoingMessage message, CancellationToken ct) => PublishAsync(message, tag: null, ct);

        private async Task PublishAsync(OutgoingMessage message, string? tag, CancellationToken ct)
        {
            if (FailBeforeSend?.Invoke(message.MessageId) == true)
            {
                throw new InvalidOperationException("broker said no");
            }

            if (Delay > TimeSpan.Zero)
            {
                await Task.Delay(Delay, ct);
            }

            _published.Enqueue(message.MessageId);
            if (tag is not null)
            {
                _byTag.AddOrUpdate(tag, 1, (_, n) => n + 1);
            }

            if (FailAfterSend?.Invoke(message.MessageId) == true)
            {
                throw new InvalidOperationException("connection lost before the confirm arrived");
            }
        }

        private sealed class TaggedView(RecordingPublisher parent, string tag) : IMessagePublisher
        {
            public Task PublishAsync(OutgoingMessage message, CancellationToken ct) => parent.PublishAsync(message, tag, ct);
        }
    }
}
