using System.Diagnostics;
using System.Runtime.ExceptionServices;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RelayGrid.Contracts;
using RelayGrid.Observability;

namespace RelayGrid.Messaging.Outbox;

public sealed class OutboxRelayOptions
{
    public const string Section = "Messaging:Outbox";

    /// <summary>
    /// How often the relay checks for rows even without a signal (rows left by a crash, or committed by another
    /// instance). Long on purpose so an idle database can suspend (ARCHITECTURE.md §9.3a).
    /// </summary>
    public TimeSpan SafetySweepInterval { get; set; } = TimeSpan.FromMinutes(1);

    public int BatchSize { get; set; } = 50;

    public TimeSpan MaxBackoff { get; set; } = TimeSpan.FromSeconds(30);
}

/// <summary>
/// Publishes outbox rows. Rows are claimed with <c>FOR UPDATE SKIP LOCKED</c>, so several instances can run without
/// blocking each other or publishing the same row concurrently. A row is marked published only after the broker
/// confirms it; a crash in between causes a re-publish (a duplicate, never a loss), which consumers absorb with
/// their inbox.
/// </summary>
public sealed class OutboxRelay<TContext>(
    IServiceScopeFactory scopes,
    OutboxSignal signal,
    IMessagePublisher publisher,
    IOptions<OutboxRelayOptions> options,
    TimeProvider clock,
    ILogger<OutboxRelay<TContext>> logger) : BackgroundService
    where TContext : DbContext
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var wait = TimeSpan.Zero; // sweep once at start-up: rows may have been left by a previous crash
        var failures = 0;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (wait > TimeSpan.Zero)
                {
                    await signal.WaitAsync(wait, stoppingToken);
                }

                var published = await PublishPendingAsync(stoppingToken);
                if (published > 0)
                {
                    logger.LogDebug("Published {Count} outbox messages", published);
                }

                failures = 0;
                wait = options.Value.SafetySweepInterval;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                failures++;
                wait = TimeSpan.FromSeconds(Math.Min(Math.Pow(2, failures), options.Value.MaxBackoff.TotalSeconds));
                logger.LogWarning(ex, "Outbox publishing failed (attempt {Failures}); retrying in {Delay}", failures, wait);
            }
        }
    }

    /// <summary>Publishes everything currently pending, batch by batch. Returns the number published.</summary>
    internal async Task<int> PublishPendingAsync(CancellationToken ct)
    {
        var total = 0;
        var batchSize = options.Value.BatchSize;
        while (true)
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<TContext>();
            var table = db.Model.FindEntityType(typeof(OutboxMessage))?.GetSchemaQualifiedTableName()
                ?? throw new InvalidOperationException($"{typeof(TContext).Name} does not map {nameof(OutboxMessage)}; call modelBuilder.AddOutbox().");

            await using var tx = await db.Database.BeginTransactionAsync(ct);
#pragma warning disable EF1002 // The table name comes from the EF model, not from user input.
            var batch = await db.Set<OutboxMessage>()
                .FromSqlRaw($"SELECT * FROM {table} WHERE published_at IS NULL ORDER BY created_at LIMIT {batchSize} FOR UPDATE SKIP LOCKED")
                .ToListAsync(ct);
#pragma warning restore EF1002

            // A producer span per message in the original request's trace; its id travels in the message's traceparent
            // header. The spans stay open until the broker confirms, and Activity.Current is restored after each start
            // so the batch's spans are siblings rather than a chain.
            var outer = Activity.Current;
            var spans = new Activity?[batch.Count];
            var outgoing = new OutgoingMessage[batch.Count];
            for (var i = 0; i < batch.Count; i++)
            {
                var message = batch[i];
                var activity = spans[i] = TraceContext.StartFrom($"publish {message.MessageType}", ActivityKind.Producer, message.TraceParent);
                activity?.SetTag("messaging.system", "rabbitmq");
                activity?.SetTag("messaging.destination.name", Topology.EventsExchange);
                activity?.SetTag("messaging.message.id", message.Id.ToString());
                Activity.Current = outer;
                outgoing[i] = message.ToOutgoing() with { TraceParent = activity?.Id ?? message.TraceParent };
            }

            IReadOnlyList<Exception?> results;
            try
            {
                results = await publisher.PublishBatchAsync(outgoing, ct);
                ct.ThrowIfCancellationRequested();
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                results = [.. batch.Select(_ => ex)];
            }
            catch
            {
                // Shutting down: nothing is marked (the transaction rolls back), so confirmed rows are re-sent later.
                foreach (var span in spans)
                {
                    span?.Dispose();
                }

                throw;
            }

            Exception? firstFailure = null;
            for (var i = 0; i < batch.Count; i++)
            {
                using var span = spans[i];
                if (i >= results.Count)
                {
                    continue; // not attempted: stays pending, no failure recorded
                }

                if (results[i] is not { } failure)
                {
                    batch[i].MarkPublished(clock.GetUtcNow());
                    RelayGridTelemetry.MessagesPublished.Add(1, new KeyValuePair<string, object?>("messaging.message.type", batch[i].MessageType));
                    total++;
                }
                else
                {
                    span?.SetStatus(ActivityStatusCode.Error, failure.Message);
                    batch[i].RecordFailure(failure.Message);
                    firstFailure ??= failure;
                }
            }

            if (firstFailure is not null)
            {
                // Keep what was published, record the failures, and let the caller back off.
                await db.SaveChangesAsync(CancellationToken.None);
                await tx.CommitAsync(CancellationToken.None);
                ExceptionDispatchInfo.Throw(firstFailure);
            }

            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            if (batch.Count < batchSize)
            {
                return total;
            }
        }
    }
}
