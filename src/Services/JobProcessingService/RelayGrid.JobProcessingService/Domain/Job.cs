namespace RelayGrid.JobProcessingService.Domain;

/// <summary>Job lifecycle (ARCHITECTURE.md §8.3). A retry is a job going back to Queued with a later run_at.</summary>
public enum JobState
{
    Queued,
    Running,
    Succeeded,
    Failed,
    DeadLettered,
    Cancelled,
}

public static class JobStates
{
    public static string ToName(JobState state) => state switch
    {
        JobState.Queued => "queued",
        JobState.Running => "running",
        JobState.Succeeded => "succeeded",
        JobState.Failed => "failed",
        JobState.DeadLettered => "dead_lettered",
        JobState.Cancelled => "cancelled",
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, null),
    };

    public static JobState Parse(string name) => name switch
    {
        "queued" => JobState.Queued,
        "running" => JobState.Running,
        "succeeded" => JobState.Succeeded,
        "failed" => JobState.Failed,
        "dead_lettered" => JobState.DeadLettered,
        "cancelled" => JobState.Cancelled,
        _ => throw new FormatException($"Unknown job state '{name}'."),
    };

    public static bool IsFinal(JobState state) => state is JobState.Succeeded or JobState.Failed or JobState.DeadLettered or JobState.Cancelled;
}

/// <summary>
/// A durable unit of work: the system of record for scheduling, retries and recovery (ADR-0004). Rows are changed with
/// set-based SQL (claim, fenced completion, lease recovery) rather than load-modify-save, so concurrent workers can't
/// overwrite each other.
/// </summary>
public sealed class Job
{
    public const string WebhookDeliverType = "webhook.deliver";

    public Guid Id { get; set; }

    public Guid TenantId { get; set; }

    public string JobType { get; set; } = WebhookDeliverType;

    /// <summary>Unique: one job per delivery generation, however often the request message arrives.</summary>
    public string DedupKey { get; set; } = string.Empty;

    public Guid DeliveryId { get; set; }

    /// <summary>The endpoint the delivery targets: used to cap concurrent attempts per endpoint.</summary>
    public Guid EndpointId { get; set; }

    public int ReplayGeneration { get; set; }

    public string RetryPolicy { get; set; } = RetryPolicies.StandardName;

    public JobState State { get; set; }

    /// <summary>Attempts started so far (incremented when a worker claims the job).</summary>
    public int AttemptCount { get; set; }

    public int MaxAttempts { get; set; }

    public DateTimeOffset RunAt { get; set; }

    public string? LeaseOwner { get; set; }

    public DateTimeOffset? LeaseExpiresAt { get; set; }

    /// <summary>Fencing token: incremented on every claim. A completion must present the token it claimed with.</summary>
    public long LeaseToken { get; set; }

    public DateTimeOffset? CancelRequestedAt { get; set; }

    /// <summary>W3C traceparent of the request that created the job: attempts continue (or link to) that trace.</summary>
    public string? TraceParent { get; set; }

    public string? LastError { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public DateTimeOffset? CompletedAt { get; set; }
}

/// <summary>Append-only history: one row per attempt a worker started (or that recovery closed).</summary>
public sealed class JobExecution
{
    public Guid Id { get; set; }

    public Guid JobId { get; set; }

    public Guid TenantId { get; set; }

    public int AttemptNumber { get; set; }

    public string WorkerId { get; set; } = string.Empty;

    public long LeaseToken { get; set; }

    public string Outcome { get; set; } = string.Empty;

    public int? StatusCode { get; set; }

    public string? ErrorKind { get; set; }

    public string? ErrorMessage { get; set; }

    public DateTimeOffset StartedAt { get; set; }

    public DateTimeOffset FinishedAt { get; set; }

    /// <summary>True when the worker had lost its lease before finishing (its result could not change the job).</summary>
    public bool Superseded { get; set; }
}

/// <summary>A running worker process, kept alive by heartbeats.</summary>
public sealed class WorkerRecord
{
    public string Id { get; set; } = string.Empty;

    public string Host { get; set; } = string.Empty;

    public string Version { get; set; } = string.Empty;

    public DateTimeOffset StartedAt { get; set; }

    public DateTimeOffset LastHeartbeatAt { get; set; }

    public int ActiveJobs { get; set; }

    public string State { get; set; } = "running";
}
