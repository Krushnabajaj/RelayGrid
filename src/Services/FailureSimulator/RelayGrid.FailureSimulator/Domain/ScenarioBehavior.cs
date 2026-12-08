using System.Globalization;

namespace RelayGrid.FailureSimulator.Domain;

/// <summary>What the hook endpoint answers to one request.</summary>
/// <param name="Status">The HTTP status to answer (after any delay).</param>
/// <param name="Delay">How long to wait before answering.</param>
/// <param name="HoldForTimeout">timeout mode: the client is expected to give up during <paramref name="Delay"/>.</param>
/// <param name="RetryAfterSeconds">Value of the Retry-After header, or null for none.</param>
public readonly record struct ResponsePlan(int Status, TimeSpan Delay, bool HoldForTimeout, int? RetryAfterSeconds);

/// <summary>Outcome labels used by the expected-vs-actual summary, next to plain status codes such as "503".</summary>
public static class Outcomes
{
    /// <summary>The client disconnected (typically timed out) before the simulator answered.</summary>
    public const string NoResponse = "no_response";

    /// <summary>The request is still being held (slow or timeout mode).</summary>
    public const string Pending = "pending";

    public static string ForStatus(int status) => status.ToString(CultureInfo.InvariantCulture);
}

/// <summary>
/// The pure decision logic of every mode. <c>sequence</c> is the request's 1-based number within its scenario, taken
/// from an atomic counter in PostgreSQL, so concurrent requests each see a distinct number and fail_first_n fails
/// exactly n requests no matter how they race.
/// </summary>
public static class ScenarioBehavior
{
    public const int SuccessStatus = StatusCodes.Status200OK;

    public static ResponsePlan Decide(ScenarioMode mode, ScenarioParameters parameters, int sequence, Random random)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        ArgumentNullException.ThrowIfNull(random);
        ArgumentOutOfRangeException.ThrowIfLessThan(sequence, 1);

        var status = mode switch
        {
            ScenarioMode.AlwaysOk or ScenarioMode.Slow or ScenarioMode.Timeout => SuccessStatus,
            ScenarioMode.AlwaysFail => FailureStatus(parameters),
            ScenarioMode.FailFirstN => sequence <= parameters.N!.Value ? FailureStatus(parameters) : SuccessStatus,
            ScenarioMode.FlakyPercent => FlakyFails(parameters, sequence, random) ? FailureStatus(parameters) : SuccessStatus,
            ScenarioMode.StatusSequence => parameters.Statuses![Math.Min(sequence, parameters.Statuses.Count) - 1],
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null),
        };

        var delay = mode switch
        {
            ScenarioMode.Slow => TimeSpan.FromMilliseconds(parameters.DelayMs!.Value),
            ScenarioMode.Timeout => TimeSpan.FromMilliseconds(parameters.HoldMs!.Value),
            _ => TimeSpan.Zero,
        };

        var retryAfter = status >= StatusCodes.Status400BadRequest ? parameters.RetryAfterSeconds : null;
        return new ResponsePlan(status, delay, mode == ScenarioMode.Timeout, retryAfter);
    }

    /// <summary>
    /// The outcome request number <paramref name="sequence"/> should have, or null when it is random
    /// (flaky_percent without a seed). In timeout mode the expected outcome is that the client gives up.
    /// </summary>
    public static string? ExpectedOutcome(ScenarioMode mode, ScenarioParameters parameters, int sequence)
    {
        if (mode == ScenarioMode.FlakyPercent && parameters.Seed is null && parameters.Percent is not (0 or 100))
        {
            return null;
        }

        if (mode == ScenarioMode.Timeout)
        {
            return Outcomes.NoResponse;
        }

        // The Random is never consulted on this path: seeded or 0/100 % flaky scenarios are deterministic.
        return Outcomes.ForStatus(Decide(mode, parameters, sequence, Random.Shared).Status);
    }

    /// <summary>One sentence describing what the scenario does, shown with the expected-vs-actual summary.</summary>
    public static string Describe(ScenarioMode mode, ScenarioParameters parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        var text = mode switch
        {
            ScenarioMode.AlwaysOk => "Every request gets 200.",
            ScenarioMode.AlwaysFail => $"Every request gets {parameters.Status}.",
            ScenarioMode.FailFirstN => parameters.N == 1
                ? $"The first request gets {parameters.Status}, then every request gets 200."
                : $"The first {parameters.N} requests get {parameters.Status}, then every request gets 200.",
            ScenarioMode.FlakyPercent => parameters.Seed is { } seed
                ? $"About {parameters.Percent}% of requests get {parameters.Status}, the rest 200 (deterministic, seed {seed})."
                : $"About {parameters.Percent}% of requests get {parameters.Status}, the rest 200 (random).",
            ScenarioMode.Slow => $"Every request waits {parameters.DelayMs} ms, then gets 200.",
            ScenarioMode.Timeout =>
                $"Every request is held for {parameters.HoldMs} ms or until the client disconnects; the client is expected to time out. A client that waits it out gets 200.",
            ScenarioMode.StatusSequence => parameters.Statuses!.Count == 1
                ? $"Every request gets {parameters.Statuses[0]}."
                : $"Requests get {string.Join(", ", parameters.Statuses)} in that order, then {parameters.Statuses[^1]} for every later request.",
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null),
        };

        return parameters.RetryAfterSeconds is { } seconds ? $"{text} Failure responses carry Retry-After: {seconds}." : text;
    }

    private static int FailureStatus(ScenarioParameters parameters) => parameters.Status ?? ScenarioParameters.DefaultFailureStatus;

    private static bool FlakyFails(ScenarioParameters parameters, int sequence, Random random)
    {
        var percent = parameters.Percent!.Value;
        if (percent is 0 or 100)
        {
            return percent == 100; // certain either way: no roll, so the outcome is predictable even without a seed
        }

        var roll = parameters.Seed is { } seed ? SeededRoll(seed, sequence) : random.Next(100);
        return roll < percent;
    }

    /// <summary>
    /// A number from 0 to 99 that depends only on (seed, sequence): SplitMix64 over the pair. Stable across processes and
    /// .NET versions (unlike <see cref="Random"/>'s seeded sequence, which is not a documented contract), so tests and
    /// demos can rely on it.
    /// </summary>
    internal static int SeededRoll(long seed, int sequence)
    {
        unchecked
        {
            var z = (ulong)seed + ((ulong)sequence * 0x9E3779B97F4A7C15UL);
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            z ^= z >> 31;
            return (int)(z % 100);
        }
    }
}
