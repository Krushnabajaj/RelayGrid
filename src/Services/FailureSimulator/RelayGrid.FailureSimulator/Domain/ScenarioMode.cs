namespace RelayGrid.FailureSimulator.Domain;

/// <summary>How a scenario answers the webhooks it receives (DATA_MODEL.md, schema simulator).</summary>
public enum ScenarioMode
{
    AlwaysOk,
    AlwaysFail,
    FailFirstN,
    FlakyPercent,
    Slow,
    Timeout,
    StatusSequence,
}

public static class ScenarioModes
{
    private static readonly Dictionary<string, ScenarioMode> ByName = new(StringComparer.Ordinal)
    {
        ["always_ok"] = ScenarioMode.AlwaysOk,
        ["always_fail"] = ScenarioMode.AlwaysFail,
        ["fail_first_n"] = ScenarioMode.FailFirstN,
        ["flaky_percent"] = ScenarioMode.FlakyPercent,
        ["slow"] = ScenarioMode.Slow,
        ["timeout"] = ScenarioMode.Timeout,
        ["status_sequence"] = ScenarioMode.StatusSequence,
    };

    public static IReadOnlyCollection<string> Names => ByName.Keys;

    public static string ToName(ScenarioMode mode) => mode switch
    {
        ScenarioMode.AlwaysOk => "always_ok",
        ScenarioMode.AlwaysFail => "always_fail",
        ScenarioMode.FailFirstN => "fail_first_n",
        ScenarioMode.FlakyPercent => "flaky_percent",
        ScenarioMode.Slow => "slow",
        ScenarioMode.Timeout => "timeout",
        ScenarioMode.StatusSequence => "status_sequence",
        _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null),
    };

    public static bool TryParse(string? name, out ScenarioMode mode)
    {
        mode = default;
        return name is not null && ByName.TryGetValue(name, out mode);
    }

    public static ScenarioMode Parse(string name) =>
        TryParse(name, out var mode) ? mode : throw new FormatException($"Unknown scenario mode '{name}'.");
}
