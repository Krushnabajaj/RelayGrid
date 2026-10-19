using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RelayGrid.Contracts;
using RelayGrid.IntegrationTests.Infrastructure;
using RelayGrid.JobProcessingService.Dispatch;
using RelayGrid.JobProcessingService.Domain;
using RelayGrid.JobProcessingService.Infrastructure;
using RelayGrid.Messaging.Outbox;

namespace RelayGrid.IntegrationTests.JobProcessingService;

/// <summary>
/// The correctness-critical job operations against real PostgreSQL (a private database per test): idempotent creation,
/// SKIP LOCKED claiming under concurrency, fenced completion, lease recovery, backoff and dead-lettering, cancellation.
/// Time is controlled with a manual clock, so lease expiry and retry scheduling are deterministic.
/// </summary>
public sealed class JobStoreTests(WebhookServiceFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly TimeSpan Lease = TimeSpan.FromSeconds(60);

    [Fact]
    public async Task Creating_the_same_delivery_job_twice_yields_one_job()
    {
        await using var env = await JobsEnvironment.CreateAsync(factory);
        var request = Request();

        Assert.True(await env.Store().CreateDeliveryJobAsync(request, Ct));
        Assert.False(await env.Store().CreateDeliveryJobAsync(request with { MessageId = Guid.CreateVersion7() }, Ct));

        Assert.Equal(1, await env.CountAsync(_ => true));
    }

    [Fact]
    public async Task Concurrent_workers_claim_every_job_exactly_once()
    {
        await using var env = await JobsEnvironment.CreateAsync(factory);
        for (var i = 0; i < 300; i++)
        {
            await env.Store().CreateDeliveryJobAsync(Request(), Ct);
        }

        var claimedBy = new ConcurrentDictionary<Guid, string>();
        var duplicates = 0;
        await Parallel.ForEachAsync(Enumerable.Range(0, 6), Ct, async (worker, ct) =>
        {
            while (true)
            {
                var batch = await env.Store().ClaimAsync($"worker-{worker}", 7, Lease, ct);
                if (batch.Count == 0)
                {
                    return;
                }

                foreach (var job in batch)
                {
                    if (!claimedBy.TryAdd(job.Id, $"worker-{worker}"))
                    {
                        Interlocked.Increment(ref duplicates);
                    }
                }
            }
        });

        Assert.Equal(0, duplicates);
        Assert.Equal(300, claimedBy.Count);
        Assert.True(claimedBy.Values.Distinct().Count() > 1, "work should be spread across workers");
        Assert.Equal(300, await env.CountAsync(j => j.State == JobState.Running && j.AttemptCount == 1 && j.LeaseToken == 1));
    }

    [Fact]
    public async Task One_endpoint_cannot_take_more_than_its_share_of_running_attempts()
    {
        await using var env = await JobsEnvironment.CreateAsync(factory);
        var busy = Guid.CreateVersion7();
        var quiet = Guid.CreateVersion7();
        for (var i = 0; i < 20; i++)
        {
            await env.Store().CreateDeliveryJobAsync(Request() with { EndpointId = busy }, Ct);
        }

        for (var i = 0; i < 3; i++)
        {
            await env.Store().CreateDeliveryJobAsync(Request() with { EndpointId = quiet }, Ct);
        }

        var first = await env.Store().ClaimAsync("w", 50, Lease, Ct, maxPerEndpoint: 4);
        Assert.Equal(4, first.Count(j => j.EndpointId == busy));   // capped, although 20 are due and 50 slots are free
        Assert.Equal(3, first.Count(j => j.EndpointId == quiet));  // the quiet endpoint isn't starved

        Assert.Empty(await env.Store().ClaimAsync("w", 50, Lease, Ct, maxPerEndpoint: 4)); // busy is at its limit

        await env.Store().CompleteAsync(first.First(j => j.EndpointId == busy), Success(), "w", env.Clock.Now, TimeSpan.Zero, new Random(1), Ct);
        var next = await env.Store().ClaimAsync("w", 50, Lease, Ct, maxPerEndpoint: 4);
        Assert.Equal(busy, Assert.Single(next).EndpointId);        // one slot freed, one more claimed
    }

    [Fact]
    public async Task Jobs_are_not_claimed_before_run_at()
    {
        await using var env = await JobsEnvironment.CreateAsync(factory);
        var store = env.Store();
        await store.CreateDeliveryJobAsync(Request(), Ct);
        var job = Assert.Single(await store.ClaimAsync("w", 10, Lease, Ct));
        await env.Store().CompleteAsync(job, Retryable(503), "w", env.Clock.Now, TimeSpan.FromSeconds(15), new Random(1), Ct); // back to queued, later run_at

        Assert.Empty(await env.Store().ClaimAsync("w", 10, Lease, Ct));
        env.Clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Single(await env.Store().ClaimAsync("w", 10, Lease, Ct));
    }

    [Fact]
    public async Task A_worker_that_lost_its_lease_cannot_overwrite_the_new_owner()
    {
        await using var env = await JobsEnvironment.CreateAsync(factory);
        await env.Store().CreateDeliveryJobAsync(Request(retryPolicy: "demo-fast"), Ct);
        var zombie = Assert.Single(await env.Store().ClaimAsync("zombie", 1, Lease, Ct));

        // The zombie stalls past its lease; recovery requeues the job and another worker claims it.
        env.Clock.Advance(Lease + TimeSpan.FromSeconds(1));
        Assert.Equal(1, await env.Store().RecoverExpiredLeasesAsync(Ct));
        var owner = Assert.Single(await env.Store().ClaimAsync("owner", 1, Lease, Ct));
        Assert.Equal(zombie.LeaseToken + 1, owner.LeaseToken);

        var late = await env.Store().CompleteAsync(zombie, Success(), "zombie", env.Clock.Now, TimeSpan.Zero, new Random(1), Ct);
        var current = await env.Store().CompleteAsync(owner, Retryable(500), "owner", env.Clock.Now, TimeSpan.Zero, new Random(1), Ct);

        Assert.False(late.Applied);
        Assert.True(current.Applied);
        Assert.Equal(JobState.Queued, (await env.JobAsync(owner.Id)).State); // the owner's result stands, not the zombie's success
        var executions = await env.ExecutionsAsync(owner.Id);
        Assert.Equal(3, executions.Count);
        Assert.Single(executions, e => e.ErrorKind == "lease_expired" && !e.Superseded);                       // recovery
        Assert.Single(executions, e => e.WorkerId == "zombie" && e.Superseded && e.Outcome == AttemptOutcomes.Success); // late zombie
        Assert.Single(executions, e => e.WorkerId == "owner" && !e.Superseded && e.ErrorKind == "http_status");
        var messages = await env.AttemptMessagesAsync();
        Assert.Contains(messages, m => m.Superseded && m.Outcome == AttemptOutcomes.Success);   // reported as history only
        Assert.Contains(messages, m => m.Outcome == AttemptOutcomes.Unknown && m.ErrorKind == "lease_expired");
    }

    [Fact]
    public async Task Retryable_failures_back_off_until_attempts_run_out_then_dead_letter()
    {
        await using var env = await JobsEnvironment.CreateAsync(factory);
        await env.Store().CreateDeliveryJobAsync(Request(retryPolicy: "demo-fast"), Ct); // 5 attempts
        var states = new List<string?>();
        for (var attempt = 1; attempt <= 5; attempt++)
        {
            env.Clock.Advance(TimeSpan.FromMinutes(1));
            var job = Assert.Single(await env.Store().ClaimAsync("w", 1, Lease, Ct));
            Assert.Equal(attempt, job.AttemptCount);
            var completion = await env.Store().CompleteAsync(job, Retryable(503), "w", env.Clock.Now, TimeSpan.Zero, new Random(attempt), Ct);
            states.Add(completion.ResultingDeliveryState);
            if (completion.NextAttemptAt is { } next)
            {
                Assert.InRange(next - env.Clock.Now, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(10));
            }
        }

        Assert.Equal(["retrying", "retrying", "retrying", "retrying", "dead_lettered"], states);
        Assert.Equal(JobState.DeadLettered, (await env.JobAsync()).State);
        Assert.Empty(await env.Store().ClaimAsync("w", 1, Lease, Ct));
    }

    [Theory]
    [InlineData(AttemptDisposition.Success, JobState.Succeeded, "succeeded")]
    [InlineData(AttemptDisposition.NonRetryable, JobState.Failed, "failed")]
    [InlineData(AttemptDisposition.Blocked, JobState.Failed, "failed")]
    [InlineData(AttemptDisposition.Abandon, JobState.Cancelled, null)]
    public async Task Final_outcomes_finish_the_job(AttemptDisposition disposition, JobState expected, string? reported)
    {
        await using var env = await JobsEnvironment.CreateAsync(factory);
        await env.Store().CreateDeliveryJobAsync(Request(), Ct);
        var job = Assert.Single(await env.Store().ClaimAsync("w", 1, Lease, Ct));

        var completion = await env.Store().CompleteAsync(job, new AttemptResult(disposition, null, "x", "y", null, TimeSpan.Zero), "w", env.Clock.Now, TimeSpan.Zero, new Random(1), Ct);

        Assert.Equal(expected, completion.State);
        Assert.Equal(reported, completion.ResultingDeliveryState);
        Assert.NotNull((await env.JobAsync()).CompletedAt);
        Assert.Equal(reported is null ? 0 : 1, (await env.AttemptMessagesAsync()).Count);
    }

    [Fact]
    public async Task Deferred_attempts_do_not_spend_an_attempt_or_report_anything()
    {
        await using var env = await JobsEnvironment.CreateAsync(factory);
        await env.Store().CreateDeliveryJobAsync(Request(), Ct);
        var job = Assert.Single(await env.Store().ClaimAsync("w", 1, Lease, Ct));

        await env.Store().CompleteAsync(job, AttemptResult.Deferred("dispatch_unavailable", "down"), "w", env.Clock.Now, TimeSpan.FromSeconds(15), new Random(1), Ct);

        var stored = await env.JobAsync();
        Assert.Equal(JobState.Queued, stored.State);
        Assert.Equal(0, stored.AttemptCount);
        Assert.Equal(env.Clock.Now + TimeSpan.FromSeconds(15), stored.RunAt);
        Assert.Empty(await env.AttemptMessagesAsync());
    }

    [Fact]
    public async Task Cancelling_a_queued_job_is_immediate_and_a_running_one_ends_as_cancelled()
    {
        await using var env = await JobsEnvironment.CreateAsync(factory);
        var queued = Request();
        var running = Request();
        await env.Store().CreateDeliveryJobAsync(queued, Ct);
        await env.Store().CreateDeliveryJobAsync(running, Ct);
        var claimed = (await env.Store().ClaimAsync("w", 10, Lease, Ct)).Single(j => j.DeliveryId == running.DeliveryId);
        // put the other one back so it is queued again
        var other = await env.JobAsync(j => j.DeliveryId == queued.DeliveryId);
        if (other.State == JobState.Running)
        {
            await env.Store().CompleteAsync(other, AttemptResult.Deferred("x", "y"), "w", env.Clock.Now, TimeSpan.Zero, new Random(1), Ct);
        }

        Assert.Equal(1, await env.Store().RequestCancelAsync(queued.DeliveryId, 0, Ct));
        Assert.Equal(1, await env.Store().RequestCancelAsync(running.DeliveryId, 0, Ct));
        Assert.Equal(JobState.Cancelled, (await env.JobAsync(j => j.DeliveryId == queued.DeliveryId)).State);
        Assert.Equal(JobState.Running, (await env.JobAsync(j => j.DeliveryId == running.DeliveryId)).State);

        var completion = await env.Store().CompleteAsync(claimed, Retryable(503), "w", env.Clock.Now, TimeSpan.Zero, new Random(1), Ct);
        Assert.Equal(JobState.Cancelled, completion.State);
    }

    [Fact]
    public async Task Next_wake_is_the_earliest_due_retry_or_lease_expiry()
    {
        await using var env = await JobsEnvironment.CreateAsync(factory);
        Assert.Null(await env.Store().NextWakeAsync(Ct));

        await env.Store().CreateDeliveryJobAsync(Request(), Ct);
        var job = Assert.Single(await env.Store().ClaimAsync("w", 1, Lease, Ct));
        Assert.Equal(env.Clock.Now + Lease, await env.Store().NextWakeAsync(Ct));

        var completion = await env.Store().CompleteAsync(job, Retryable(503), "w", env.Clock.Now, TimeSpan.Zero, new Random(3), Ct);
        Assert.Equal(completion.NextAttemptAt, await env.Store().NextWakeAsync(Ct));
    }

    private static DeliveryRequestedV1 Request(string retryPolicy = "standard") =>
        new(Guid.CreateVersion7(), DateTimeOffset.UtcNow, Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), 0, retryPolicy);

    private static AttemptResult Success() => new(AttemptDisposition.Success, 200, null, null, null, TimeSpan.FromMilliseconds(40));

    private static AttemptResult Retryable(int status) => new(AttemptDisposition.Retryable, status, "http_status", $"HTTP {status}", null, TimeSpan.FromMilliseconds(40));

    private sealed class JobsEnvironment : IAsyncDisposable
    {
        private ServiceProvider _services = null!;
        private readonly List<AsyncServiceScope> _scopes = [];

        public ManualClock Clock { get; } = new(new DateTimeOffset(2026, 10, 20, 9, 0, 0, TimeSpan.Zero));

        public static async Task<JobsEnvironment> CreateAsync(WebhookServiceFactory factory)
        {
            var database = await factory.Database.CreateDatabaseAsync("jobs");
            var env = new JobsEnvironment();
            var connectionString = factory.Database.ConnectionStringFor("jobs", database);
            var services = new ServiceCollection();
            services.AddSingleton<TimeProvider>(env.Clock);
            services.AddScoped<ITenantContext, TenantContext>();
            services.AddDbContext<JobsDbContext>(o => JobsDbContext.Configure(o, connectionString));
            services.AddScoped<JobStore>();
            env._services = services.BuildServiceProvider();
            await using var scope = env._services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<JobsDbContext>().Database.MigrateAsync();
            return env;
        }

        /// <summary>A store in a fresh scope (fresh DbContext), like each dispatcher cycle gets.</summary>
        public JobStore Store()
        {
            var scope = _services.CreateAsyncScope();
            _scopes.Add(scope);
            return scope.ServiceProvider.GetRequiredService<JobStore>();
        }

        public async Task<int> CountAsync(System.Linq.Expressions.Expression<Func<Job, bool>> predicate)
        {
            await using var scope = _services.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<JobsDbContext>().Jobs.IgnoreQueryFilters().CountAsync(predicate);
        }

        public async Task<Job> JobAsync(Guid? id = null) => await JobAsync(j => id == null || j.Id == id);

        public async Task<Job> JobAsync(System.Linq.Expressions.Expression<Func<Job, bool>> predicate)
        {
            await using var scope = _services.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<JobsDbContext>().Jobs.IgnoreQueryFilters().AsNoTracking().SingleAsync(predicate);
        }

        public async Task<List<JobExecution>> ExecutionsAsync(Guid jobId)
        {
            await using var scope = _services.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<JobsDbContext>().Executions.IgnoreQueryFilters().AsNoTracking()
                .Where(e => e.JobId == jobId).OrderBy(e => e.FinishedAt).ThenBy(e => e.Id).ToListAsync();
        }

        public async Task<List<DeliveryAttemptCompletedV1>> AttemptMessagesAsync()
        {
            await using var scope = _services.CreateAsyncScope();
            var rows = await scope.ServiceProvider.GetRequiredService<JobsDbContext>().Set<OutboxMessage>().AsNoTracking().ToListAsync();
            return rows.ConvertAll(r => JsonSerializer.Deserialize<DeliveryAttemptCompletedV1>(r.Payload, MessageJson.Options)!);
        }

        public async ValueTask DisposeAsync()
        {
            foreach (var scope in _scopes)
            {
                await scope.DisposeAsync();
            }

            await _services.DisposeAsync();
        }
    }
}

/// <summary>A clock tests move by hand.</summary>
public sealed class ManualClock(DateTimeOffset start) : TimeProvider
{
    public DateTimeOffset Now { get; private set; } = start;

    public void Advance(TimeSpan by) => Now += by;

    public override DateTimeOffset GetUtcNow() => Now;
}
