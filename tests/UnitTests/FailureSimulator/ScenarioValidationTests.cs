using System.Text.Json;
using RelayGrid.FailureSimulator.Api;
using RelayGrid.FailureSimulator.Domain;
using RelayGrid.Outbound;

namespace RelayGrid.UnitTests.FailureSimulator;

public sealed class ScenarioValidationTests
{
    private const string Secret = "whsec_MfKQ9r8GKYqrTwjUPD8ILPZIo2LaLaSw";

    [Fact]
    public void A_complete_request_is_valid()
    {
        var errors = Validate(new CreateScenarioRequest("Billing outage", "fail_first_n", Json("""{ "n": 3, "status": 503 }"""), true, Secret),
            out var parameters, out var mode, out var verify, out var secret);

        Assert.Empty(errors);
        Assert.Equal(ScenarioMode.FailFirstN, mode);
        Assert.Equal(new ScenarioParameters { N = 3, Status = 503 }, parameters);
        Assert.True(verify);
        Assert.Equal(Secret, secret);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void A_name_is_required(string? name) =>
        Assert.Contains("name", Validate(new CreateScenarioRequest(name, "always_ok", null, null, null), out _, out _, out _, out _).Keys);

    [Fact]
    public void Names_over_100_characters_are_refused() =>
        Assert.Contains("name", Validate(new CreateScenarioRequest(new string('n', 101), "always_ok", null, null, null), out _, out _, out _, out _).Keys);

    [Theory]
    [InlineData(null)]
    [InlineData("ALWAYS_OK")]
    [InlineData("always-ok")]
    [InlineData("chaos")]
    public void The_mode_must_be_one_of_the_known_names(string? mode) =>
        Assert.Contains("mode", Validate(new CreateScenarioRequest("x", mode, null, null, null), out _, out _, out _, out _).Keys);

    [Fact]
    public void Verifying_without_a_secret_generates_one()
    {
        var errors = Validate(new CreateScenarioRequest("x", "always_ok", null, true, null), out _, out _, out var verify, out var secret);

        Assert.Empty(errors);
        Assert.True(verify);
        Assert.True(StandardWebhooks.IsValidSecret(secret));
    }

    [Fact]
    public void Giving_a_secret_turns_verification_on_by_default()
    {
        var errors = Validate(new CreateScenarioRequest("x", "always_ok", null, null, Secret), out _, out _, out var verify, out var secret);

        Assert.Empty(errors);
        Assert.True(verify);
        Assert.Equal(Secret, secret);
    }

    [Fact]
    public void No_verification_by_default()
    {
        Assert.Empty(Validate(new CreateScenarioRequest("x", "always_ok", null, null, null), out _, out _, out var verify, out var secret));
        Assert.False(verify);
        Assert.Null(secret);
    }

    [Fact]
    public void A_secret_without_verification_is_contradictory() =>
        Assert.Contains("signingSecret", Validate(new CreateScenarioRequest("x", "always_ok", null, false, Secret), out _, out _, out _, out _).Keys);

    [Theory]
    [InlineData("hunter2")]
    [InlineData("whsec_short")]
    public void A_malformed_secret_is_refused(string secret) =>
        Assert.Contains("signingSecret", Validate(new CreateScenarioRequest("x", "always_ok", null, true, secret), out _, out _, out _, out _).Keys);

    [Fact]
    public void Parameter_errors_are_reported_with_the_other_fields()
    {
        var errors = Validate(new CreateScenarioRequest("", "slow", Json("""{ "delayMs": 60000 }"""), null, null), out var parameters, out _, out _, out _);

        Assert.Null(parameters);
        Assert.Equal(["name", "params.delayMs"], errors.Keys.Order(StringComparer.Ordinal));
    }

    private static Dictionary<string, string[]> Validate(
        CreateScenarioRequest request, out ScenarioParameters? parameters, out ScenarioMode mode, out bool verify, out string? secret)
    {
        var errors = new Dictionary<string, string[]>();
        parameters = ScenariosApi.Validate(request, errors, out mode, out verify, out secret);
        return errors;
    }

    private static JsonElement Json(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}
