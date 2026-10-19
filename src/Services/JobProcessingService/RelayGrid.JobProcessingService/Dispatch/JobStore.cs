using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using RelayGrid.Contracts;
using RelayGrid.JobProcessingService.Domain;
using RelayGrid.JobProcessingService.Infrastructure;
using RelayGrid.Messaging.Outbox;
using RelayGrid.Observability;

namespace RelayGrid.JobProcessingService.Dispatch;

public sealed record CompletionResult(bool Applied, JobState State, string? ResultingDeliveryState, DateTimeOffset? NextAttemptAt);

/// <summary>
/// All job state changes, as set-based SQL. These are the correctness-critical operations of TaskForge (ADR-0004):
/// <list type="bullet">
/// <item><b>Claim</b>: <c>FOR UPDATE SKIP LOCKED</c>, so concurrent workers never claim the same job or block each other.</item>
/// <item><b>Complete</b>: fenced by the lease token, so a worker that lost its lease can't overwrite the new owner.</item>
/// <item><b>Recover</b>: expired leases go back to the queue (or dead-letter), with an "unknown outcome" attempt.</item>
/// </list>
/// The dispatcher works across tenants, so it bypasses the tenant query filter on purpose.
/// </summary>
public sealed class JobStore(JobsDbContext db, TimeProvider clock)
{
    private const string LeaseExpiredMessage = "Lease expired: the worker stopped responding before reporting a result.";

    public async Task<bool> CreateDeliveryJobAsync(DeliveryRequestedV1 request, CancellationToken ct)
    {
        var policy = RetryPolicies.Resolve(request.RetryPolicy);
        var now = Now();
        var inserted = await db.Database.ExecuteSqlAsync($"""
            INSERT INTO jobs.jobs (id, tenant_id, job_type, dedup_key, delivery_id, endpoint_id, replay_generation, retry_policy, state,
                                   attempt_count, max_attempts, run_at, lease_token, created_at, updated_at, trace_parent)
            VALUES ({Guid.CreateVersion7(now)}, {request.TenantId}, {Job.WebhookDeliverType}, {request.DedupKey}, {request.DeliveryId}, {request.EndpointId},
                    {request.ReplayGeneration}, {policy.Name}, 'queued', 0, {policy.MaxAttempts}, {now}, 0, {now}, {now}, {TraceContext.CurrentTraceParent()})
            ON CONFLICT (dedup_key) DO NOTHING
            """, ct);
        return inserted == 1;
    }

    /// <summary>
    /// Claims up to <paramref name="count"/> due jobs, oldest first, never letting one endpoint have more than
    /// <paramref name="maxPerEndpoint"/> attempts running. That keeps a slow or failing endpoint (and its retries)
    /// from occupying every worker slot while other endpoints wait: per-endpoint backpressure against retry storms.
    /// <para>The limit is enforced per claim; with W workers claiming at the same instant an endpoint can briefly
    /// have up to W × limit running. A strict global limit would need per-endpoint locks; this approximation is
    /// documented in KNOWN_LIMITATIONS.md.</para>
    /// </summary>
    public Task<List<Job>> ClaimAsync(string workerId, int count, TimeSpan lease, CancellationToken ct, int maxPerEndpoint = 1000)
    {
        var now = Now();
        var leaseUntil = Micro(now + lease);
        var candidates = Math.Max(count * 10, 100); // bounded look-ahead so a large backlog doesn't make claiming expensive
        // PostgreSQL forbids FOR UPDATE with window functions in one query level, so ranking happens in a CTE and the
        // row locks (SKIP LOCKED) are taken in the outer subquery.
        return db.Jobs.FromSql($"""
                WITH running AS (
                    SELECT endpoint_id, count(*) AS n FROM jobs.jobs WHERE state = 'running' GROUP BY endpoint_id
                ),
                due AS (
                    SELECT id, endpoint_id, run_at FROM jobs.jobs
                    WHERE state = 'queued' AND run_at <= {now}
                    ORDER BY run_at
                    LIMIT {candidates}
                ),
                ranked AS (
                    SELECT d.id, row_number() OVER (PARTITION BY d.endpoint_id ORDER BY d.run_at) + coalesce(r.n, 0) AS slot
                    FROM due d LEFT JOIN running r ON r.endpoint_id = d.endpoint_id
                )
                UPDATE jobs.jobs AS j
                SET state = 'running', lease_owner = {workerId}, lease_expires_at = {leaseUntil},
                    lease_token = j.lease_token + 1, attempt_count = j.attempt_count + 1, updated_at = {now}
                WHERE j.id IN (SELECT q.id FROM jobs.jobs q
                               WHERE q.id IN (SELECT id FROM ranked WHERE slot <= {maxPerEndpoint})
                                 AND q.state = 'queued'
                               ORDER BY q.run_at
                               LIMIT {count}
                               FOR UPDATE SKIP LOCKED)
                RETURNING j.*
                """)
            .IgnoreQueryFilters()
            .AsNoTracking()
            .ToListAsync(ct);
    }

    /// <summary>
    /// Records the attempt and moves the job, in one transaction with the outbox message reporting it. If the lease
    /// token no longer matches, nothing about the job changes and the attempt is reported as superseded.
    /// </summary>
    public async Task<CompletionResult> CompleteAsync(
        Job claimed, AttemptResult result, string workerId, DateTimeOffset startedAt, TimeSpan deferDelay, Random random, CancellationToken ct)
    {
        var now = Now();
        var policy = RetryPolicies.Resolve(claimed.RetryPolicy);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var cancelRequested = await db.Jobs.IgnoreQueryFilters().Where(j => j.Id == claimed.Id).Select(j => j.CancelRequestedAt).FirstOrDefaultAsync(ct) is not null;

        JobState state;
        var runAt = claimed.RunAt;
        string? deliveryState;
        DateTimeOffset? nextAttemptAt = null;
        var attemptAdjust = 0;
        switch (result.Disposition)
        {
            case AttemptDisposition.Success:
                (state, deliveryState) = (JobState.Succeeded, "succeeded");
                break;
            case AttemptDisposition.NonRetryable or AttemptDisposition.Blocked:
                (state, deliveryState) = (JobState.Failed, "failed");
                break;
            case AttemptDisposition.Deferred:
                // Never reached the receiver: put it back without spending an attempt, and report nothing.
                (state, deliveryState, runAt, attemptAdjust) = (JobState.Queued, null, Micro(now + deferDelay), -1);
                break;
            case AttemptDisposition.Abandon:
                (state, deliveryState) = (JobState.Cancelled, null);
                break;
            default: // Retryable or Unknown
                if (cancelRequested)
                {
                    (state, deliveryState) = (JobState.Cancelled, "cancelled");
                }
                else if (claimed.AttemptCount >= claimed.MaxAttempts)
                {
                    (state, deliveryState) = (JobState.DeadLettered, "dead_lettered");
                }
                else
                {
                    runAt = Micro(now + policy.NextDelay(claimed.AttemptCount, result.RetryAfter, random));
                    (state, deliveryState, nextAttemptAt) = (JobState.Queued, "retrying", runAt);
                }

                break;
        }

        var stateValue = state;
        DateTimeOffset? completedAt = JobStates.IsFinal(state) ? now : null;
        var applied = await db.Jobs.IgnoreQueryFilters()
            .Where(j => j.Id == claimed.Id && j.LeaseToken == claimed.LeaseToken && j.State == JobState.Running)
            .ExecuteUpdateAsync(s => s
                .SetProperty(j => j.State, stateValue)
                .SetProperty(j => j.RunAt, runAt)
                .SetProperty(j => j.AttemptCount, j => j.AttemptCount + attemptAdjust)
                .SetProperty(j => j.LeaseOwner, (string?)null)
                .SetProperty(j => j.LeaseExpiresAt, (DateTimeOffset?)null)
                .SetProperty(j => j.LastError, result.ErrorMessage)
                .SetProperty(j => j.CompletedAt, completedAt)
                .SetProperty(j => j.UpdatedAt, now), ct) == 1;

        db.Executions.Add(new JobExecution
        {
            Id = Guid.CreateVersion7(now),
            JobId = claimed.Id,
            TenantId = claimed.TenantId,
            AttemptNumber = claimed.AttemptCount,
            WorkerId = workerId,
            LeaseToken = claimed.LeaseToken,
            Outcome = result.Disposition is AttemptDisposition.Deferred ? "deferred" : result.Disposition is AttemptDisposition.Abandon ? "abandoned" : result.Outcome,
            StatusCode = result.StatusCode,
            ErrorKind = result.ErrorKind,
            ErrorMessage = Truncate(result.ErrorMessage, 1000),
            StartedAt = startedAt,
            FinishedAt = now,
            Superseded = !applied,
        });

        if (deliveryState is not null)
        {
            // A superseded attempt is still reported: the request may have reached the receiver, so it belongs in the
            // delivery's history, but the Webhook Service won't let it change state.
            db.Outbox.Add(OutboxMessage.Create(
                new DeliveryAttemptCompletedV1(
                    Guid.CreateVersion7(now), now, claimed.TenantId, claimed.DeliveryId, claimed.Id, claimed.ReplayGeneration, claimed.AttemptCount,
                    result.Outcome, result.StatusCode, (int)result.Duration.TotalMilliseconds, result.ErrorKind, Truncate(result.ErrorMessage, 1000),
                    result.ResponseSnippet, startedAt, now, deliveryState, nextAttemptAt, Superseded: !applied, TraceId: Activity.Current?.TraceId.ToHexString()),
                now));
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new CompletionResult(applied, state, deliveryState, nextAttemptAt);
    }

    /// <summary>Returns jobs whose worker vanished to the queue (or dead-letters them) and reports an unknown-outcome attempt.</summary>
    public async Task<int> RecoverExpiredLeasesAsync(CancellationToken ct)
    {
        var now = Now();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var recovered = await db.Jobs.FromSql($"""
                UPDATE jobs.jobs AS j
                SET state = CASE WHEN j.cancel_requested_at IS NOT NULL THEN 'cancelled'
                                 WHEN j.attempt_count >= j.max_attempts THEN 'dead_lettered'
                                 ELSE 'queued' END,
                    run_at = {now}, lease_owner = NULL, lease_expires_at = NULL, last_error = {LeaseExpiredMessage}, updated_at = {now},
                    completed_at = CASE WHEN j.cancel_requested_at IS NOT NULL OR j.attempt_count >= j.max_attempts THEN {now} ELSE NULL END
                WHERE j.id IN (SELECT id FROM jobs.jobs WHERE state = 'running' AND lease_expires_at < {now} FOR UPDATE SKIP LOCKED)
                RETURNING j.*
                """)
            .IgnoreQueryFilters()
            .AsNoTracking()
            .ToListAsync(ct);

        foreach (var job in recovered)
        {
            var deliveryState = job.State switch
            {
                JobState.DeadLettered => "dead_lettered",
                JobState.Cancelled => "cancelled",
                _ => "retrying",
            };
            db.Executions.Add(new JobExecution
            {
                Id = Guid.CreateVersion7(now),
                JobId = job.Id,
                TenantId = job.TenantId,
                AttemptNumber = job.AttemptCount,
                WorkerId = "(lease expired)",
                LeaseToken = job.LeaseToken,
                Outcome = AttemptOutcomes.Unknown,
                ErrorKind = "lease_expired",
                ErrorMessage = LeaseExpiredMessage,
                StartedAt = job.UpdatedAt,
                FinishedAt = now,
            });
            db.Outbox.Add(OutboxMessage.Create(
                new DeliveryAttemptCompletedV1(
                    Guid.CreateVersion7(now), now, job.TenantId, job.DeliveryId, job.Id, job.ReplayGeneration, job.AttemptCount, AttemptOutcomes.Unknown,
                    null, 0, "lease_expired", LeaseExpiredMessage, null, now, now, deliveryState, deliveryState == "retrying" ? now : null, Superseded: false, TraceId: null),
                now));
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return recovered.Count;
    }

    /// <summary>When the dispatcher next has something to do: the earliest due retry or lease expiry (null if idle).</summary>
    public async Task<DateTimeOffset?> NextWakeAsync(CancellationToken ct)
    {
        var nextRun = await db.Jobs.IgnoreQueryFilters().Where(j => j.State == JobState.Queued).MinAsync(j => (DateTimeOffset?)j.RunAt, ct);
        var nextLease = await db.Jobs.IgnoreQueryFilters().Where(j => j.State == JobState.Running).MinAsync(j => j.LeaseExpiresAt, ct);
        return (nextRun, nextLease) switch
        {
            (null, null) => null,
            ({ } a, null) => a,
            (null, { } b) => b,
            ({ } a, { } b) => a < b ? a : b,
        };
    }

    /// <summary>Cancels a queued job at once; a running job is flagged and cancelled when its attempt finishes.</summary>
    public Task<int> RequestCancelAsync(Guid deliveryId, int replayGeneration, CancellationToken ct)
    {
        var now = Now();
        var dedupKey = $"delivery:{deliveryId:N}:gen:{replayGeneration}";
        return db.Database.ExecuteSqlAsync($"""
            UPDATE jobs.jobs
            SET cancel_requested_at = {now}, updated_at = {now},
                state = CASE WHEN state = 'queued' THEN 'cancelled' ELSE state END,
                completed_at = CASE WHEN state = 'queued' THEN {now} ELSE completed_at END
            WHERE dedup_key = {dedupKey} AND state IN ('queued', 'running')
            """, ct);
    }

    // PostgreSQL keeps microseconds; truncating here keeps values identical after a round trip.
    private DateTimeOffset Now()
    {
        var utc = clock.GetUtcNow().ToUniversalTime();
        return utc.AddTicks(-(utc.Ticks % 10));
    }

    private static DateTimeOffset Micro(DateTimeOffset value) => value.AddTicks(-(value.Ticks % 10));

    private static string? Truncate(string? value, int max) => value is { } v && v.Length > max ? v[..max] : value;
}
