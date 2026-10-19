using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using RelayGrid.JobProcessingService.Dispatch;
using RelayGrid.JobProcessingService.Domain;
using Microsoft.Extensions.Options;
using RelayGrid.JobProcessingService.Infrastructure;

namespace RelayGrid.JobProcessingService.Api;

public sealed record JobResponse(
    string Id,
    string DeliveryId,
    int ReplayGeneration,
    string Type,
    string State,
    string RetryPolicy,
    int AttemptCount,
    int MaxAttempts,
    DateTimeOffset RunAt,
    string? LeaseOwner,
    DateTimeOffset? LeaseExpiresAt,
    long LeaseToken,
    bool CancelRequested,
    string? LastError,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? CompletedAt)
{
    public static JobResponse From(Job j) => new(
        $"job_{j.Id:N}", $"dlv_{j.DeliveryId:N}", j.ReplayGeneration, j.JobType, JobStates.ToName(j.State), j.RetryPolicy, j.AttemptCount, j.MaxAttempts,
        j.RunAt, j.LeaseOwner, j.LeaseExpiresAt, j.LeaseToken, j.CancelRequestedAt is not null, j.LastError, j.CreatedAt, j.UpdatedAt, j.CompletedAt);
}

public sealed record JobExecutionResponse(
    int AttemptNumber, string WorkerId, long LeaseToken, string Outcome, int? StatusCode, string? ErrorKind, string? ErrorMessage,
    DateTimeOffset StartedAt, DateTimeOffset FinishedAt, bool Superseded);

public sealed record JobDetailResponse(JobResponse Job, IReadOnlyList<JobExecutionResponse> Executions);

public sealed record WorkerResponse(string Id, string Host, string Version, DateTimeOffset StartedAt, DateTimeOffset LastHeartbeatAt, int ActiveJobs, string State, bool Healthy);

public sealed record JobPage(IReadOnlyList<JobResponse> Data, string? NextCursor);

public sealed record QueueStatsResponse(
    DateTimeOffset GeneratedAt,
    int DueNow,
    int WaitingForRetry,
    int Running,
    int SucceededLast24h,
    int FailedLast24h,
    int DeadLetteredLast24h,
    double? OldestDueWaitSeconds);

/// <summary>TaskForge visibility: jobs (tenant-scoped), their execution history, and worker health.</summary>
internal static class JobsApi
{
    public static RouteGroupBuilder MapJobsApi(this RouteGroupBuilder v1)
    {
        var jobs = v1.MapGroup("/jobs").WithTags("Jobs");
        jobs.MapGet("/", ListJobs);
        jobs.MapGet("/{id}", GetJob);
        v1.MapGet("/workers", ListWorkers).WithTags("Workers");
        v1.MapGet("/stats/queue", GetQueueStats).WithTags("Stats");
        return v1;
    }

    /// <summary>Backlog for the caller's tenant: what is due now, what is waiting for a retry, what is running.</summary>
    private static async Task<Ok<QueueStatsResponse>> GetQueueStats(JobsDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var dayAgo = now - TimeSpan.FromHours(24);
        var rows = await db.Jobs.AsNoTracking()
            .Where(j => j.State == JobState.Queued || j.State == JobState.Running || (j.CompletedAt != null && j.CompletedAt >= dayAgo))
            .Select(j => new { j.State, j.RunAt })
            .ToListAsync(ct);
        var due = rows.Where(r => r.State == JobState.Queued && r.RunAt <= now).ToList();
        return TypedResults.Ok(new QueueStatsResponse(
            now,
            DueNow: due.Count,
            WaitingForRetry: rows.Count(r => r.State == JobState.Queued && r.RunAt > now),
            Running: rows.Count(r => r.State == JobState.Running),
            SucceededLast24h: rows.Count(r => r.State == JobState.Succeeded),
            FailedLast24h: rows.Count(r => r.State == JobState.Failed),
            DeadLetteredLast24h: rows.Count(r => r.State == JobState.DeadLettered),
            OldestDueWaitSeconds: due.Count == 0 ? null : Math.Round((now - due.Min(r => r.RunAt)).TotalSeconds, 1)));
    }

    private static async Task<Results<Ok<JobPage>, ValidationProblem>> ListJobs(JobsDbContext db, int? limit, string? state, string? before, CancellationToken ct)
    {
        var pageSize = limit ?? 50;
        var errors = new Dictionary<string, string[]>();
        if (pageSize is < 1 or > 100)
        {
            errors["limit"] = ["Use a limit between 1 and 100."];
        }

        JobState? filter = null;
        if (state is not null)
        {
            try
            {
                filter = JobStates.Parse(state);
            }
            catch (FormatException)
            {
                errors["state"] = ["Use queued, running, succeeded, failed, dead_lettered or cancelled."];
            }
        }

        Guid beforeId = default;
        if (before is not null && !(before.StartsWith("job_", StringComparison.Ordinal) && Guid.TryParseExact(before[4..], "N", out beforeId)))
        {
            errors["before"] = ["Use the id of the last job on the previous page."];
        }

        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        // Job ids are UUIDv7 (time-ordered), so "older than the last id seen" is a stable keyset cursor.
        var query = db.Jobs.AsNoTracking();
        if (filter is { } f)
        {
            query = query.Where(j => j.State == f);
        }

        if (before is not null)
        {
            var anchor = await db.Jobs.AsNoTracking().Where(j => j.Id == beforeId).Select(j => new { j.CreatedAt, j.Id }).FirstOrDefaultAsync(ct);
            if (anchor is not null)
            {
                query = query.Where(j => EF.Functions.LessThan(ValueTuple.Create(j.CreatedAt, j.Id), ValueTuple.Create(anchor.CreatedAt, anchor.Id)));
            }
        }

        var rows = await query.OrderByDescending(j => j.CreatedAt).ThenByDescending(j => j.Id).Take(pageSize + 1).ToListAsync(ct);
        var page = rows.Count > pageSize ? rows[..pageSize] : rows;
        return TypedResults.Ok(new JobPage(page.ConvertAll(JobResponse.From), rows.Count > pageSize ? $"job_{page[^1].Id:N}" : null));
    }

    private static async Task<Results<Ok<JobDetailResponse>, NotFound>> GetJob(string id, JobsDbContext db, CancellationToken ct)
    {
        if (!id.StartsWith("job_", StringComparison.Ordinal) || !Guid.TryParseExact(id[4..], "N", out var jobId)
            || await db.Jobs.AsNoTracking().FirstOrDefaultAsync(j => j.Id == jobId, ct) is not { } job)
        {
            return TypedResults.NotFound();
        }

        var executions = await db.Executions.AsNoTracking().Where(e => e.JobId == jobId).OrderBy(e => e.StartedAt).ToListAsync(ct);
        return TypedResults.Ok(new JobDetailResponse(
            JobResponse.From(job),
            executions.ConvertAll(e => new JobExecutionResponse(e.AttemptNumber, e.WorkerId, e.LeaseToken, e.Outcome, e.StatusCode, e.ErrorKind, e.ErrorMessage, e.StartedAt, e.FinishedAt, e.Superseded))));
    }

    /// <summary>Workers are infrastructure, not tenant data: every tenant sees the same (non-sensitive) list.</summary>
    private static async Task<Ok<IReadOnlyList<WorkerResponse>>> ListWorkers(JobsDbContext db, TimeProvider clock, IOptions<WorkerOptions> options, CancellationToken ct)
    {
        var staleAfter = options.Value.HeartbeatInterval * 2;
        var now = clock.GetUtcNow();
        var cutoff = now - TimeSpan.FromHours(24);
        var workers = await db.Workers.AsNoTracking().Where(w => w.LastHeartbeatAt > cutoff).OrderByDescending(w => w.LastHeartbeatAt).ToListAsync(ct);
        return TypedResults.Ok<IReadOnlyList<WorkerResponse>>(workers.ConvertAll(w => new WorkerResponse(
            w.Id, w.Host, w.Version, w.StartedAt, w.LastHeartbeatAt, w.ActiveJobs, w.State, Healthy: w.State == "running" && now - w.LastHeartbeatAt <= staleAfter)));
    }
}
