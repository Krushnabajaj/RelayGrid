using System.Text.Json;
using System.Text.Json.Serialization;

namespace RelayGrid.FailureSimulator.Domain;

/// <summary>
/// The bounded, validated parameters of a scenario. Only the fields its mode uses are set; defaults are filled in at
/// creation, so the stored value is exactly what the scenario does. Immutable once the scenario exists.
/// </summary>
public sealed record ScenarioParameters
{
    public const int DefaultFailureStatus = 500;
    public const int MinFailureStatus = 400;
    public const int MaxFailureStatus = 599;
    public const int MinSequenceStatus = 200;
    public const int MaxSequenceStatus = 599;
    public const int MaxFailFirstN = 20;
    public const int MaxDelayMs = 30_000;
    public const int MaxHoldMs = 35_000;
    public const int MaxStatuses = 20;
    public const int MaxRetryAfterSeconds = 3_600;

    /// <summary>Failure status for always_fail, fail_first_n and flaky_percent.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Status { get; init; }

    /// <summary>fail_first_n: how many requests fail before the scenario starts answering 200.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? N { get; init; }

    /// <summary>flaky_percent: chance (0–100) that a request fails.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Percent { get; init; }

    /// <summary>flaky_percent: makes the failures a fixed function of the request sequence number.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? Seed { get; init; }

    /// <summary>slow: how long to wait before answering 200.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? DelayMs { get; init; }

    /// <summary>timeout: how long to hold the request open (unless the client disconnects first).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? HoldMs { get; init; }

    /// <summary>status_sequence: the statuses to answer in order; the last one repeats.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<int>? Statuses { get; init; }

    /// <summary>Adds a Retry-After header (seconds) to failure responses (status 400 or higher).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? RetryAfterSeconds { get; init; }

    private static readonly string[] Known = ["status", "n", "percent", "seed", "delayMs", "holdMs", "statuses", "retryAfterSeconds"];

    private static string[] Allowed(ScenarioMode mode) => mode switch
    {
        ScenarioMode.AlwaysOk => [],
        ScenarioMode.AlwaysFail => ["status", "retryAfterSeconds"],
        ScenarioMode.FailFirstN => ["n", "status", "retryAfterSeconds"],
        ScenarioMode.FlakyPercent => ["percent", "status", "seed", "retryAfterSeconds"],
        ScenarioMode.Slow => ["delayMs"],
        ScenarioMode.Timeout => ["holdMs"],
        ScenarioMode.StatusSequence => ["statuses", "retryAfterSeconds"],
        _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null),
    };

    /// <summary>
    /// Validates <paramref name="json"/> for <paramref name="mode"/> and returns the normalised parameters, or null with
    /// one entry per problem in <paramref name="errors"/> (keys look like <c>params.n</c>).
    /// </summary>
    public static ScenarioParameters? Parse(ScenarioMode mode, JsonElement? json, IDictionary<string, string[]> errors)
    {
        var errorCount = errors.Count;
        var values = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        if (json is { ValueKind: not JsonValueKind.Null and not JsonValueKind.Undefined } element)
        {
            if (element.ValueKind != JsonValueKind.Object)
            {
                errors["params"] = ["Send params as a JSON object, for example { \"n\": 3, \"status\": 503 }."];
                return null;
            }

            var allowed = Allowed(mode);
            foreach (var property in element.EnumerateObject())
            {
                var name = Array.Find(Known, k => string.Equals(k, property.Name, StringComparison.OrdinalIgnoreCase));
                if (name is null)
                {
                    errors[$"params.{property.Name}"] = [$"Unknown parameter. Known parameters: {string.Join(", ", Known)}."];
                }
                else if (!allowed.Contains(name))
                {
                    errors[$"params.{name}"] = [allowed.Length == 0
                        ? $"Mode '{ScenarioModes.ToName(mode)}' takes no parameters."
                        : $"Mode '{ScenarioModes.ToName(mode)}' does not use '{name}'. It takes: {string.Join(", ", allowed)}."];
                }
                else
                {
                    values[name] = property.Value;
                }
            }
        }

        var parameters = new ScenarioParameters
        {
            RetryAfterSeconds = Int(values, "retryAfterSeconds", 0, MaxRetryAfterSeconds, required: false, errors),
        };

        switch (mode)
        {
            case ScenarioMode.AlwaysFail:
                parameters = parameters with { Status = FailureStatus(values, errors) };
                break;
            case ScenarioMode.FailFirstN:
                parameters = parameters with
                {
                    N = Int(values, "n", 1, MaxFailFirstN, required: true, errors),
                    Status = FailureStatus(values, errors),
                };
                break;
            case ScenarioMode.FlakyPercent:
                parameters = parameters with
                {
                    Percent = Int(values, "percent", 0, 100, required: true, errors),
                    Status = FailureStatus(values, errors),
                    Seed = ParseSeed(values, errors),
                };
                break;
            case ScenarioMode.Slow:
                parameters = parameters with { DelayMs = Int(values, "delayMs", 0, MaxDelayMs, required: true, errors) };
                break;
            case ScenarioMode.Timeout:
                parameters = parameters with { HoldMs = Int(values, "holdMs", 1, MaxHoldMs, required: false, errors) ?? MaxHoldMs };
                break;
            case ScenarioMode.StatusSequence:
                parameters = parameters with { Statuses = StatusList(values, errors) };
                break;
        }

        return errors.Count == errorCount ? parameters : null;
    }

    private static int FailureStatus(Dictionary<string, JsonElement> values, IDictionary<string, string[]> errors) =>
        Int(values, "status", MinFailureStatus, MaxFailureStatus, required: false, errors) ?? DefaultFailureStatus;

    private static int? Int(Dictionary<string, JsonElement> values, string name, int min, int max, bool required, IDictionary<string, string[]> errors)
    {
        if (!values.TryGetValue(name, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            if (required)
            {
                errors[$"params.{name}"] = [$"Required: a whole number from {min} to {max}."];
            }

            return null;
        }

        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) && number >= min && number <= max)
        {
            return number;
        }

        errors[$"params.{name}"] = [$"Use a whole number from {min} to {max}."];
        return null;
    }

    private static long? ParseSeed(Dictionary<string, JsonElement> values, IDictionary<string, string[]> errors)
    {
        if (!values.TryGetValue("seed", out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var seed))
        {
            return seed;
        }

        errors["params.seed"] = ["Use a whole number (64-bit). The same seed always gives the same failures."];
        return null;
    }

    private static int[]? StatusList(Dictionary<string, JsonElement> values, IDictionary<string, string[]> errors)
    {
        const string Hint = "Send 1 to 20 HTTP statuses from 200 to 599, for example [500, 503, 200].";
        if (!values.TryGetValue("statuses", out var value) || value.ValueKind != JsonValueKind.Array)
        {
            errors["params.statuses"] = [Hint];
            return null;
        }

        var statuses = new List<int>();
        foreach (var item in value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Number || !item.TryGetInt32(out var status) || status is < MinSequenceStatus or > MaxSequenceStatus)
            {
                errors["params.statuses"] = [Hint];
                return null;
            }

            statuses.Add(status);
        }

        if (statuses.Count is 0 or > MaxStatuses)
        {
            errors["params.statuses"] = [Hint];
            return null;
        }

        return [.. statuses];
    }
}
