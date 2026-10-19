using System.Reflection;

namespace RelayGrid.JobProcessingService.Dispatch;

public sealed class WorkerOptions
{
    public const string Section = "Worker";

    /// <summary>Jobs executed at once by this process (each is one outbound HTTP request).</summary>
    public int Concurrency { get; set; } = 8;

    public int ClaimBatchSize { get; set; } = 8;

    /// <summary>Attempts allowed to run at once against one endpoint (per claim; see JobStore.ClaimAsync).</summary>
    public int MaxConcurrentPerEndpoint { get; set; } = 4;

    /// <summary>
    /// How long a claim is valid. Must exceed the longest attempt (dispatch lookup ≤ 5 s + endpoint timeout ≤ 30 s);
    /// a worker that hasn't finished by then is presumed dead and the job is recovered.
    /// </summary>
    public TimeSpan LeaseDuration { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>Longest the dispatcher sleeps without a signal (long, so an idle database can suspend).</summary>
    public TimeSpan SafetySweepInterval { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>On shutdown, how long in-flight attempts may finish before they are cancelled and released.</summary>
    public TimeSpan DrainTimeout { get; set; } = TimeSpan.FromSeconds(20);

    public TimeSpan HeartbeatInterval { get; set; } = TimeSpan.FromSeconds(15);

    /// <summary>Delay before retrying a job that couldn't start because the Webhook Service was unreachable.</summary>
    public TimeSpan DeferDelay { get; set; } = TimeSpan.FromSeconds(15);
}

/// <summary>Who this process is, for leases, executions and the workers list.</summary>
public sealed class WorkerIdentity
{
    public string Id { get; } = $"{Environment.MachineName}-{Environment.ProcessId}-{Guid.NewGuid().ToString("N")[..6]}".ToLowerInvariant();

    public string Host { get; } = Environment.MachineName;

    public string Version { get; } =
        typeof(WorkerIdentity).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "dev";

    public DateTimeOffset StartedAt { get; } = DateTimeOffset.UtcNow;
}

/// <summary>Wakes the dispatcher: a job was created, a slot was freed, or a job was released.</summary>
public sealed class DispatchSignal
{
    private readonly SemaphoreSlim _signal = new(0, 1);

    public void Notify()
    {
        try
        {
            _signal.Release();
        }
        catch (SemaphoreFullException)
        {
            // Already pending.
        }
    }

    public Task<bool> WaitAsync(TimeSpan timeout, CancellationToken ct) => _signal.WaitAsync(timeout, ct);
}
