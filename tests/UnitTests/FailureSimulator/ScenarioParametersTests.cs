using System.Text.Json;
using RelayGrid.FailureSimulator.Domain;

namespace RelayGrid.UnitTests.FailureSimulator;

public sealed class ScenarioParametersTests
{
    [Fact]
    public void Always_ok_takes_no_parameters()
    {
        var (parameters, errors) = Parse(ScenarioMode.AlwaysOk, null);

        Assert.Empty(errors);
        Assert.Equal(new ScenarioParameters(), parameters);
        Assert.Equal("{}", JsonSerializer.Serialize(parameters));
    }

    [Fact]
    public void Defaults_are_filled_in()
    {
        Assert.Equal(500, Parse(ScenarioMode.AlwaysFail, "{}").Parameters!.Status);
        Assert.Equal(500, Parse(ScenarioMode.FailFirstN, """{ "n": 2 }""").Parameters!.Status);
        Assert.Equal(35_000, Parse(ScenarioMode.Timeout, null).Parameters!.HoldMs);
    }

    [Fact]
    public void Valid_parameters_for_every_mode_are_kept()
    {
        Assert.Equal(new ScenarioParameters { N = 20, Status = 429, RetryAfterSeconds = 3600 },
            Parse(ScenarioMode.FailFirstN, """{ "n": 20, "status": 429, "retryAfterSeconds": 3600 }""").Parameters);
        Assert.Equal(new ScenarioParameters { Percent = 0, Status = 599, Seed = -9_000_000_000 },
            Parse(ScenarioMode.FlakyPercent, """{ "percent": 0, "status": 599, "seed": -9000000000 }""").Parameters);
        Assert.Equal(new ScenarioParameters { DelayMs = 30_000 }, Parse(ScenarioMode.Slow, """{ "delayMs": 30000 }""").Parameters);
        Assert.Equal(new ScenarioParameters { HoldMs = 1 }, Parse(ScenarioMode.Timeout, """{ "holdMs": 1 }""").Parameters);
        Assert.Equal([200, 301, 599], Parse(ScenarioMode.StatusSequence, """{ "statuses": [200, 301, 599] }""").Parameters!.Statuses);
    }

    [Fact]
    public void Parameter_names_are_case_insensitive() =>
        Assert.Equal(3, Parse(ScenarioMode.FailFirstN, """{ "N": 3 }""").Parameters!.N);

    [Theory]
    [InlineData(ScenarioMode.FailFirstN, "{}", "params.n")]
    [InlineData(ScenarioMode.FailFirstN, """{ "n": 0 }""", "params.n")]
    [InlineData(ScenarioMode.FailFirstN, """{ "n": 21 }""", "params.n")]
    [InlineData(ScenarioMode.FailFirstN, """{ "n": 3.5 }""", "params.n")]
    [InlineData(ScenarioMode.FailFirstN, """{ "n": "3" }""", "params.n")]
    [InlineData(ScenarioMode.AlwaysFail, """{ "status": 399 }""", "params.status")]
    [InlineData(ScenarioMode.AlwaysFail, """{ "status": 600 }""", "params.status")]
    [InlineData(ScenarioMode.AlwaysFail, """{ "status": 200 }""", "params.status")]
    [InlineData(ScenarioMode.AlwaysFail, """{ "retryAfterSeconds": -1 }""", "params.retryAfterSeconds")]
    [InlineData(ScenarioMode.AlwaysFail, """{ "retryAfterSeconds": 3601 }""", "params.retryAfterSeconds")]
    [InlineData(ScenarioMode.FlakyPercent, "{}", "params.percent")]
    [InlineData(ScenarioMode.FlakyPercent, """{ "percent": 101 }""", "params.percent")]
    [InlineData(ScenarioMode.FlakyPercent, """{ "percent": -1 }""", "params.percent")]
    [InlineData(ScenarioMode.FlakyPercent, """{ "percent": 10, "seed": "abc" }""", "params.seed")]
    [InlineData(ScenarioMode.Slow, "{}", "params.delayMs")]
    [InlineData(ScenarioMode.Slow, """{ "delayMs": 30001 }""", "params.delayMs")]
    [InlineData(ScenarioMode.Slow, """{ "delayMs": -5 }""", "params.delayMs")]
    [InlineData(ScenarioMode.Timeout, """{ "holdMs": 35001 }""", "params.holdMs")]
    [InlineData(ScenarioMode.Timeout, """{ "holdMs": 0 }""", "params.holdMs")]
    [InlineData(ScenarioMode.StatusSequence, "{}", "params.statuses")]
    [InlineData(ScenarioMode.StatusSequence, """{ "statuses": [] }""", "params.statuses")]
    [InlineData(ScenarioMode.StatusSequence, """{ "statuses": [199] }""", "params.statuses")]
    [InlineData(ScenarioMode.StatusSequence, """{ "statuses": [500, "503"] }""", "params.statuses")]
    [InlineData(ScenarioMode.StatusSequence, """{ "statuses": 500 }""", "params.statuses")]
    [InlineData(ScenarioMode.StatusSequence, """{ "statuses": [200,200,200,200,200,200,200,200,200,200,200,200,200,200,200,200,200,200,200,200,200] }""", "params.statuses")]
    [InlineData(ScenarioMode.AlwaysOk, """{ "status": 200 }""", "params.status")]
    [InlineData(ScenarioMode.Slow, """{ "retryAfterSeconds": 5 }""", "params.retryAfterSeconds")]
    [InlineData(ScenarioMode.Timeout, """{ "delayMs": 5 }""", "params.delayMs")]
    [InlineData(ScenarioMode.AlwaysFail, """{ "colour": "red" }""", "params.colour")]
    [InlineData(ScenarioMode.AlwaysFail, "[1, 2]", "params")]
    [InlineData(ScenarioMode.AlwaysFail, "\"fail\"", "params")]
    public void Out_of_range_unknown_or_unused_parameters_are_named(ScenarioMode mode, string json, string field)
    {
        var (parameters, errors) = Parse(mode, json);

        Assert.Null(parameters);
        Assert.Contains(field, errors.Keys);
    }

    [Fact]
    public void Every_problem_is_reported_at_once()
    {
        var (_, errors) = Parse(ScenarioMode.FailFirstN, """{ "n": 99, "status": 200, "delayMs": 1 }""");

        Assert.Equal(["params.delayMs", "params.n", "params.status"], errors.Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Stored_json_round_trips()
    {
        var original = new ScenarioParameters { Statuses = [500, 200], RetryAfterSeconds = 4 };
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);

        var json = JsonSerializer.Serialize(original, options);
        var restored = JsonSerializer.Deserialize<ScenarioParameters>(json, options)!;

        Assert.Equal("""{"statuses":[500,200],"retryAfterSeconds":4}""", json);
        Assert.Equal(original.Statuses, restored.Statuses);
        Assert.Equal(original.RetryAfterSeconds, restored.RetryAfterSeconds);
    }

    private static (ScenarioParameters? Parameters, Dictionary<string, string[]> Errors) Parse(ScenarioMode mode, string? json)
    {
        var errors = new Dictionary<string, string[]>();
        if (json is null)
        {
            return (ScenarioParameters.Parse(mode, null, errors), errors);
        }

        using var document = JsonDocument.Parse(json);
        return (ScenarioParameters.Parse(mode, document.RootElement, errors), errors);
    }
}
