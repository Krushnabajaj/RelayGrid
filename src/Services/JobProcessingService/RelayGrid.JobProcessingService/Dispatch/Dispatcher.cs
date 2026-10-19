using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Extensions.Options;
using RelayGrid.JobProcessingService.Delivery;
using RelayGrid.JobProcessingService.Domain;
using RelayGrid.Messaging.Outbox;
using RelayGrid.Observability;

namespace RelayGrid.JobProcessingService.Dispatch;

/// <summary>
/// The worker loop. Claims due jobs up to the concurrency limit, runs each attempt, and otherwise sleeps until the
/// next thing it knows about (a retry's run_at or a lease expiry), a signal (new job, freed slot), or the long safety
/// sweep, whichever is first. An idle worker doesn't poll the database (ARCHITECTURE.md §9.3a).
/// <para>Shutdown: stop claiming, let in-flight attempts finish for <see cref="WorkerOptions.DrainTimeout"/>, then
/// cancel the rest; cancelled attempts are recorded with an unknown outcome and released for retry.</para>
/// </summary>
public sealed class Dispatcher(
    IServiceScopeFactory scopes,
    DispatchSignal signal,
    OutboxSignal outboxSignal,
    WorkerIdentity worker,
    IOptions<WorkerOptions> options,
    TimeProvider clock,
    ILogger<Dispatcher> logger) : BackgroundService
{
    private readonly ConcurrentDictionary<Guid, Task> _inFlight = new();
    private readonly CancellationTokenSource _attempts = new();
    private readonly Random _random = Random.Shared;

    public int InFlightCount => _inFlight.Count;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var o = options.Value;
        var failures = 0;
        logger.LogInformation("Worker {Worker} dispatching with concurrency {Concurrency}", worker.Id, o.Concurrency);
        while (!stoppingToken.IsCancellationRequested)
        {
            TimeSpan sleep;
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var store = scope.ServiceProvider.GetRequiredService<JobStore>();

                var recovered = await store.RecoverExpiredLeasesAsync(stoppingToken);
                if (recovered > 0)
                {
                    logger.LogWarning("Recovered {Count} job(s) whose lease expired", recovered);
                    outboxSignal.Notify();
                }

                var free = o.Concurrency - _inFlight.Count;
                var claimed = free > 0 ? await store.ClaimAsync(worker.Id, Math.Min(free, o.ClaimBatchSize), o.LeaseDuration, stoppingToken, o.MaxConcurrentPerEndpoint) : [];
                foreach (var job in claimed)
                {
                    _inFlight[job.Id] = RunAsync(job);
                }

                if (claimed.Count > 0 && claimed.Count == Math.Min(free, o.ClaimBatchSize))
                {
                    continue; // there may be more due right now
                }

                var nextWake = await store.NextWakeAsync(stoppingToken);
                sleep = nextWake is { } at ? Clamp(at - clock.GetUtcNow(), o.SafetySweepInterval) : o.SafetySweepInterval;
                failures = 0;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                failures++;
                sleep = TimeSpan.FromSeconds(Math.Min(Math.Pow(2, failures), 30));
                logger.LogWarning(ex, "Dispatch cycle failed (attempt {Failures}); retrying in {Delay}", failures, sleep);
            }

            try
            {
                await signal.WaitAsync(sleep, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        await DrainAsync(o.DrainTimeout);
    }

    private async Task DrainAsync(TimeSpan drainTimeout)
    {
        if (_inFlight.IsEmpty)
        {
            return;
        }

        logger.LogInformation("Draining {Count} in-flight attempt(s) for up to {Timeout}", _inFlight.Count, drainTimeout);
        var all = Task.WhenAll(_inFlight.Values);
        if (await Task.WhenAny(all, Task.Delay(drainTimeout)) != all)
        {
            logger.LogWarning("Drain timeout: cancelling {Count} attempt(s); they will be recorded as unknown and retried", _inFlight.Count);
            await _attempts.CancelAsync();
            await all.ContinueWith(_ => { }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        }
    }

    private async Task RunAsync(Job job)
    {
        await Task.Yield();
        var started = clock.GetUtcNow();
        RelayGridTelemetry.ClaimLag.Record(Math.Max(0, (started - job.RunAt).TotalSeconds));

        // The first attempt continues the event's trace; later attempts (possibly hours later) start a linked trace.
        using var activity = job.AttemptCount <= 1
            ? TraceContext.StartFrom("deliver webhook", ActivityKind.Internal, job.TraceParent)
            : TraceContext.StartLinked("deliver webhook (retry)", ActivityKind.Internal, job.TraceParent);
        activity?.SetTag("relaygrid.job_id", job.Id.ToString());
        activity?.SetTag("relaygrid.delivery_id", $"dlv_{job.DeliveryId:N}");
        activity?.SetTag("relaygrid.attempt", job.AttemptCount);
        activity?.SetTag("relaygrid.tenant_id", job.TenantId.ToString());
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var executor = scope.ServiceProvider.GetRequiredService<IDeliveryExecutor>();
            AttemptResult result;
            try
            {
                result = await executor.ExecuteAsync(job, _attempts.Token);
            }
            catch (OperationCanceledException) when (_attempts.IsCancellationRequested)
            {
                result = new AttemptResult(AttemptDisposition.Unknown, null, "worker_shutdown", "The worker shut down during the attempt; the receiver may or may not have received it.", null, clock.GetUtcNow() - started);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Job {JobId} attempt {Attempt} failed unexpectedly", job.Id, job.AttemptCount);
                result = new AttemptResult(AttemptDisposition.Unknown, null, "worker_error", ex.Message, null, clock.GetUtcNow() - started);
            }

            activity?.SetTag("relaygrid.outcome", result.Outcome);
            activity?.SetTag("http.response.status_code", result.StatusCode);
            if (result.Disposition is not (AttemptDisposition.Success or AttemptDisposition.Deferred or AttemptDisposition.Abandon))
            {
                activity?.SetStatus(ActivityStatusCode.Error, result.ErrorKind);
            }

            if (result.Disposition is not (AttemptDisposition.Deferred or AttemptDisposition.Abandon))
            {
                KeyValuePair<string, object?>[] tags = [new("outcome", result.Outcome), new("status_class", RelayGridTelemetry.StatusClass(result.StatusCode))];
                RelayGridTelemetry.DeliveryAttempts.Add(1, tags);
                RelayGridTelemetry.DeliveryDuration.Record(result.Duration.TotalMilliseconds, new KeyValuePair<string, object?>("outcome", result.Outcome));
            }

            // Recording the result must not be cut short by shutdown, or the attempt would only surface via lease recovery.
            var store = scope.ServiceProvider.GetRequiredService<JobStore>();
            var completion = await store.CompleteAsync(job, result, worker.Id, started, options.Value.DeferDelay, _random, CancellationToken.None);
            if (!completion.Applied)
            {
                logger.LogWarning("Job {JobId} attempt {Attempt}: lease lost before completion; result recorded as superseded", job.Id, job.AttemptCount);
            }
            else
            {
                logger.LogInformation(
                    "Job {JobId} delivery {DeliveryId} attempt {Attempt}: {Outcome} {Status} → {State}",
                    job.Id, job.DeliveryId, job.AttemptCount, result.Outcome, result.StatusCode, JobStates.ToName(completion.State));
            }

            outboxSignal.Notify();
        }
        catch (Exception ex)
        {
            // The lease will expire and recovery will pick the job up again.
            logger.LogError(ex, "Could not record the result of job {JobId}; lease recovery will retry it", job.Id);
        }
        finally
        {
            _inFlight.TryRemove(job.Id, out _);
            signal.Notify(); // a slot is free
        }
    }

    private static TimeSpan Clamp(TimeSpan value, TimeSpan max) =>
        value < TimeSpan.Zero ? TimeSpan.Zero : value > max ? max : value + TimeSpan.FromMilliseconds(20);

    public override void Dispose()
    {
        _attempts.Dispose();
        base.Dispose();
    }
}

/// <summary>Upserts this worker's heartbeat so the dashboard can show live workers and spot dead ones.</summary>
public sealed class HeartbeatService(
    IServiceScopeFactory scopes, WorkerIdentity worker, Dispatcher dispatcher, IOptions<WorkerOptions> options, TimeProvider clock, ILogger<HeartbeatService> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var ok = await BeatAsync("running", stoppingToken);
            try
            {
                // A failed beat (database briefly unavailable) is retried soon rather than a full interval later.
                await Task.Delay(ok ? options.Value.HeartbeatInterval : TimeSpan.FromSeconds(2), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        await BeatAsync("stopped", CancellationToken.None);
    }

    private async Task<bool> BeatAsync(string state, CancellationToken ct)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<Infrastructure.JobsDbContext>();
            var now = clock.GetUtcNow();
            await Microsoft.EntityFrameworkCore.RelationalDatabaseFacadeExtensions.ExecuteSqlAsync(db.Database, $"""
                INSERT INTO jobs.workers (id, host, version, started_at, last_heartbeat_at, active_jobs, state)
                VALUES ({worker.Id}, {worker.Host}, {worker.Version}, {worker.StartedAt}, {now}, {dispatcher.InFlightCount}, {state})
                ON CONFLICT (id) DO UPDATE SET last_heartbeat_at = EXCLUDED.last_heartbeat_at, active_jobs = EXCLUDED.active_jobs, state = EXCLUDED.state
                """, ct);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Heartbeat failed");
            return false;
        }
    }
}
