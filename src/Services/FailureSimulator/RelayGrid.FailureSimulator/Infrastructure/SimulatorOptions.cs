namespace RelayGrid.FailureSimulator.Infrastructure;

/// <summary>Configuration section <c>Simulator</c>.</summary>
public sealed class SimulatorOptions
{
    public const string Section = "Simulator";

    /// <summary>
    /// Base URL that senders use to reach this service, for the <c>hookUrl</c> in scenario responses (Development:
    /// http://localhost:5103). When empty, the URL of the incoming management request is used.
    /// </summary>
    public string? PublicBaseUrl { get; set; }

    public CleanupOptions Cleanup { get; set; } = new();

    public sealed class CleanupOptions
    {
        public bool Enabled { get; set; } = true;

        /// <summary>Wait before the first sweep, so start-up (and `-- migrate` ordering) never races it.</summary>
        public TimeSpan InitialDelay { get; set; } = TimeSpan.FromMinutes(1);

        /// <summary>Scenarios live 24 h, so an hourly sweep is plenty; expired ones are already invisible to every query.</summary>
        public TimeSpan Interval { get; set; } = TimeSpan.FromHours(1);
    }
}
